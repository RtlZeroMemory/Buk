namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Backend.Llvm
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type SharedWeakTests() =
    let source =
        "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Value: 42 }); use retained = owner.Retain(); use weak = owner.Downgrade(); let result = retained.Get().Value; return result; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

    let upgradeSource =
        "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Consume(take owner: Shared[Cell]): i32 { let result = owner.Get().Value; owner.Release(); return result; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Value: 42 }); use weak = owner.Downgrade(); let live = match weak.Upgrade() { .None => 0, .Some(upgraded) => Consume(take upgraded), }; owner.Release(); let expired = match weak.Upgrade() { .None => 0, .Some(upgraded) => Consume(take upgraded), }; return live + expired; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

    [<Fact; Trait("Category", "SharedWeak")>]
    member _.``storage destination backing survives List reserve``() =
        let context = Helpers.semanticContext ()

        let tree =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "buk.toml")
            |> fun manifest -> Loader.load manifest Helpers.target "release" "test" |> Helpers.get
            |> _.Sources
            |> Parser.parsePackage

        let verified =
            tree
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Helpers.get
            |> fun bound -> Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary (Helpers.builtins context)
            |> Helpers.get

        let functionId =
            (Hir.value verified).FunctionTemplates
            |> List.find (fun template -> template.Body.Name = "CollectIntoList")
            |> fun template -> template.Body.FunctionId

        let generic = Pipeline.lower (Helpers.builtins context) verified
        let mir = MirLowering.lower (Helpers.builtins context) verified

        let collectTemplate =
            mir.FunctionTemplates
            |> List.find (fun template -> template.Function.FunctionId = functionId)

        let failures = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork ignore (Helpers.builtins context) failures false mir

        let typeDefinitions =
            (mir.Types @ materializedTypes)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            mir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let catalog =
            MirRelationCatalog.catalogWithWork ignore (Helpers.builtins context) typeDefinitions fixedArrays

        Assert.True(
            catalog.AllocationBackedTypes.Contains collectTemplate.Function.ResultType,
            $"generic CollectIntoList result type {collectTemplate.Function.ResultType} is absent from the scheduler's allocation-backed catalog"
        )

        let conflicts =
            Pipeline.semanticGenericRejectionsWithWork Production (MirWork.unmetered ignore ignore) generic

        let contract = (Pipeline.contracts generic).Functions[functionId]
        let result = { Root = ResultRoot; Path = [] }
        let iterator = { Root = ParameterRoot 0; Path = [] }
        let storage = { Root = ParameterRoot 2; Path = [] }

        // The storage destination's backing survives Reserve. Since BP-R196 (open-element template backing, the
        // CLOSEOUT-B merge c989e1308) the template also names the iterator: an open I.Item may carry the iterator's
        // backing; a concrete application narrows it again (CRS1).
        Assert.Contains(BackedBy(result, [ iterator; storage ]), RelationDescriptor.relations contract.Relations)
        Assert.Empty conflicts
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

    [<Fact; Trait("Category", "SharedWeak")>]
    member _.``shared and weak are compiler-known MustDrop owners``() =
        let context = Helpers.semanticContext ()

        let bound = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let owners =
            bound.TypeApplications
            |> List.filter (fun application ->
                application.TemplateTypeId = (Helpers.builtins context).Shared
                || application.TemplateTypeId = (Helpers.builtins context).Weak)

        Assert.Equal(2, owners.Length)
        Assert.Equal(2, bound.Functions |> List.filter _.IsCleanup |> List.length)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``shared create retain downgrade and get run natively``() =
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``unsafe bodies discover shared cleanup before binding``(expression: bool) =
        let creation = "try Shared[Cell].Create(Cell { Value: 42 })"

        let body =
            if expression then
                "use owner = unsafe \"nested creation\" { "
                + creation
                + " }; return owner.Get().Value;"
            else
                "unsafe \"nested creation\" { use owner = "
                + creation
                + "; return owner.Get().Value; }"

        let root =
            Helpers.tempSourcePackage (
                "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { "
                + body
                + " } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            )

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("closure");
      InlineData("await-for");
      Trait("Category", "SharedWeak");
      Trait("Category", "Native")>]
    member _.``nested executable bodies discover shared cleanup``(scenario: string) =
        let acquire = "use owner = try Shared[Cell].Create(Cell { Value: 42 });"

        let body =
            if scenario = "closure" then
                "return try With(|| { " + acquire + " return owner.Get().Value; });"
            else
                "let values: [i32; 1] = [42]; await for value in values { "
                + acquire
                + " return owner.Get().Value; } return 0;"

        let root =
            Helpers.tempKernelSourcePackage (
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func With(func action(): i32 fails AllocError): i32 fails AllocError { return try action(); } func Run(in storage: Allocator): i32 fails AllocError { "
                + body
                + " } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            )

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``weak upgrade is atomic and expires after final strong release``() =
        let root = Helpers.tempKernelSourcePackage upgradeSource

        let artifact =
            Service.build (System.IO.Path.Combine(root, "buk.toml")) (System.IO.Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``an expired Weak releases its held payload loan before its control block``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func MakeWeak(payload: Span[u8], in storage: Allocator): Weak[Span[u8]] { use owner = Shared[Span[u8]].Create(payload) catch { _ => panic, }; return owner.Downgrade(); } func Unexpected(take owner: Shared[Span[u8]]): bool { owner.Release(); return false; } export func Main(in storage: Allocator): i32 { var bytes: [u8; 1] = [7]; use weak = MakeWeak(bytes.AsSpan()); bytes[0] = 42; let expired = match weak.Upgrade() { .None => true, .Some(owner) => Unexpected(take owner), }; if expired { return i32.From(bytes[0]); } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "BorrowCore")>]
    member _.``a retained claim preserves its held payload loan until its final read``() =
        let bound =
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; union Option[T] { None, Some(T) } func Widen(value: u8): i32 { return i32.From(value); } func MakeRetained(payload: Span[u8], in storage: Allocator): Shared[Span[u8]] { use owner = Shared[Span[u8]].Create(payload) catch { _ => panic, }; return owner.Retain(); } export func Main(in storage: Allocator): i32 { var bytes: [u8; 1] = [7]; use retained = MakeRetained(bytes.AsSpan()); bytes[0] = 42; let span: Span[u8] = retained.Get(); return match span.GetChecked(0) { .Some(value) => Widen(value), .None => 0, }; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match Pipeline.tryAdmitSemanticGenericUnchecked id generic with
        | Error problem -> Assert.StartsWith("MIR061", problem)
        | Ok _ -> failwith "mutation overlapped a retained payload loan"

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``a retained claim keeps Shared backing live after its sibling releases``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Value: 42 }); let value = owner.Get(); use retained = owner.Retain(); owner.Release(); return value.Value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``final strong release cleans a MustDrop payload before the final weak frees storage``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Run(in storage: Allocator): i32 fails AllocError { use resource = Resource { Value: 42 }; use owner = try Shared[Resource].Create(take resource); let result = owner.Get().Value; owner.Release(); return result; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("shared_release_payload", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("shared_release_implicit_weak", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("shared_provider_address", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("shared_context_address", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "SharedWeak")>]
    member _.``Shared exposes immutable View only``() =
        for rejected in
            [ "use owner = try Shared[Cell].Create(Cell { Value: 42 }); let mutable = owner.GetMut(); return mutable.Value;"
              "use owner = try Shared[Cell].Create(Cell { Value: 42 }); use weak = owner.Downgrade(); let value = weak.Get(); return value.Value;"
              "use owner = try Shared[Cell].Create(Cell { Value: 42 }); owner.Release(); owner.Release(); return 42;" ] do
            match
                Helpers.bind
                    $"module Main; struct Cell {{ Value: i32; }} func Run(in storage: Allocator): i32 fails AllocError {{ {rejected} }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }}"
            with
            | Error diagnostics -> Assert.NotEmpty diagnostics
            | Ok _ -> failwith "Shared/Weak ownership authority widened"

    [<Fact; Trait("Category", "SharedWeak")>]
    member _.``the final strong claim cannot release under its live View``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Value: 42 }); let value = owner.Get(); owner.Release(); return value.Value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match program |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong Shared release conflict: {problem}"
        | Ok _ -> failwith "final Shared release overlapped a live View"

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "MIR"); HostileTestId("SHARED-CONTROL-PLAN-FORGERY")>]
    member _.``MIR pairs Shared and Weak release with their exact owner``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            "module Main; struct Cell { Value: i32; } func ReleaseShared(take value: Shared[Cell]) { value.Release(); return; } func ReleaseWeak(take value: Weak[Cell]) { value.Release(); return; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge fromOperation toOperation (body: UncheckedMir) =
            let mutable changed = false

            let functions =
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
                                            | MirEvaluate({ Kind = MirUnary(operation, operand) } as value) when
                                                operation = fromOperation
                                                ->
                                                changed <- true

                                                MirEvaluate
                                                    { value with
                                                        Kind = MirUnary(toOperation, operand) }
                                            | instruction -> instruction) }) })

            Assert.True(changed)
            { body with Functions = functions }

        for fromOperation, toOperation in [ MirSharedRelease, MirWeakRelease; MirWeakRelease, MirSharedRelease ] do
            match Pipeline.tryAdmitSemanticGenericUnchecked (forge fromOperation toOperation) generic with
            | Error problem -> Assert.Contains("MIR081", problem)
            | Ok _ -> failwith "forged Shared/Weak release owner was admitted"

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Semantics"); Trait("Category", "MIR")>]
    member _.``owner release is noalloc but neither pure nor nonblocking``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            "module Main; struct Cell { Value: i32; } func Release(take value: Shared[Cell]) { value.Release(); return; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let release =
            bound.Functions |> List.find (fun function' -> function'.Name = "Release")

        Assert.True(release.NoAlloc)
        Assert.False(release.Pure)
        Assert.False(release.NonBlocking)

        let hir =
            bound |> EntryPoint.validateExecutable builtins |> Helpers.get |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = release.FunctionId then
                            { body with
                                Pure = true
                                NoAlloc = true
                                NonBlocking = true }
                        else
                            body) }

        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.Contains("HIR051", problem)
        | Ok _ -> failwith "HIR admitted false release effect ceilings"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = release.FunctionId then
                                    { function' with
                                        Pure = true
                                        NoAlloc = true
                                        NonBlocking = true }
                                else
                                    function') })
                generic
        with
        | Error problem -> Assert.Contains("MIR059", problem)
        | Ok _ -> failwith "MIR admitted false release effect ceilings"

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "MIR")>]
    member _.``refcount acquisition uses a checked Panic edge with armed cleanup``() =
        let checkedOperations ready =
            let body = Pipeline.value ready

            let cleanups =
                body.Functions |> List.filter _.IsCleanup |> List.map _.FunctionId |> Set.ofList

            body.Functions
            |> List.collect (fun function' ->
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let rec callsCleanup visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        let block = blocks[blockId]

                        (block.Instructions
                         |> List.exists (function
                             | MirEvaluate { Kind = MirCall(target, _) } -> Set.contains target cleanups
                             | MirEvaluate { Kind = MirUnary((MirSharedRelease | MirWeakRelease),
                                                             { Kind = MirTransfer(true, None, { Kind = MirLoadLocal _ }) }) } ->
                                 true
                             | _ -> false))
                        || (match block.Terminator with
                            | Some(MirGoto next) -> callsCleanup (Set.add blockId visiting) next
                            | _ -> false)

                function'.Blocks
                |> List.choose (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedRefCount(operation, _, _, _, panic)) ->
                        Assert.True(callsCleanup Set.empty panic)
                        Some operation
                    | _ -> None))

        let operations =
            checkedOperations (Helpers.codegenReadySource source)
            @ checkedOperations (Helpers.codegenReadyKernelFixture upgradeSource)

        Assert.Contains(MirSharedRetain, operations)
        Assert.Contains(MirSharedDowngrade, operations)
        Assert.Contains(MirWeakUpgrade, operations)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "LLVM")>]
    member _.``the ABI plan owns the atomic control-block layout``() =
        let unit =
            Helpers.codegenReadySource source |> Abi.plan Helpers.target |> Helpers.get

        let control = unit.Layout.SharedControlBlocks |> List.exactlyOne
        Assert.Equal(40, control.Size)
        Assert.Equal(8, control.Alignment)

        Assert.Equal<uint32 list>(
            [ 0u; 1u; 2u; 3u; 4u ],
            [ control.StrongCountIndex
              control.WeakCountIndex
              control.ProviderWordIndex
              control.ContextWordIndex
              control.PayloadIndex ]
        )

        let llvm =
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
            |> Helpers.get

        Assert.Contains("atomicrmw", llvm)

        Assert.Contains(
            "cmpxchg",
            Backend.render
                Buk.Base.WorkerBudget.shared
                1
                System.Threading.CancellationToken.None
                (Helpers.codegenReadyKernelFixture upgradeSource
                 |> Abi.plan Helpers.target
                 |> Helpers.get)
            |> Helpers.get
        )

        Assert.Contains("seq_cst", llvm)

        let forged =
            { unit with
                Layout =
                    { unit.Layout with
                        SharedControlBlocks = [ { control with PayloadIndex = 3u } ] } }

        Assert.True(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None forged
            |> Result.isError
        )

        let duplicated =
            { unit with
                Layout =
                    { unit.Layout with
                        SharedControlBlocks = [ control; control ] } }

        Assert.True(
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None duplicated
            |> Result.isError
        )

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "LLVM")>]
    member _.``the Linux control block uses the libc allocation ABI``() =
        let target: Buk.Project.TargetIdentity =
            { Triple = "x86_64-unknown-linux-gnu"
              DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
              LinkerKind = "clang" }

        let unit = Helpers.codegenReadySource source |> Abi.plan target |> Helpers.get

        let llvm =
            Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None unit
            |> Helpers.get

        Assert.Equal("malloc", unit.Layout.SystemAllocator.AllocateSymbol)
        Assert.Equal("free", unit.Layout.SystemAllocator.FreeSymbol)
        Assert.Contains("@malloc", llvm)
        Assert.Contains("@free", llvm)
        Assert.DoesNotContain("@HeapAlloc", llvm)

    // Native release order of the Shared control block: an expired Weak (the last strong
    // release precedes the Upgrade), an Upgrade whose strong owner is released last, and an
    // Upgrade whose Weak is released last. Each control block is freed exactly once, by
    // the final release, and only then (C allocation oracle).
    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``weak upgrade release orders free each control block once at the final release``() =
        RuntimeSupport.buildAndRunRuntimeWithNative
            "shared-weak-upgrade-release-order"
            """@link(test) module Main;
struct Cell { Value: i32; }
export extern unsafe func tag_next(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func frees(tag: i32): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_errors(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func duplicate_frees(): i32 [noalloc, no_panic, no_trap];
func Expired(in storage: Allocator): i32 fails AllocError {
    unsafe "tag the next control block" { tag_next(1); }
    use owner = try Shared[Cell].Create(Cell { Value: 11 });
    use weak = owner.Downgrade();
    owner.Release();
    let result = match weak.Upgrade() { .None => 11, .Some(upgraded) => Unexpected(take upgraded), };
    unsafe "observe the control block release" { if frees(1) != 0 { return 1; } }
    weak.Release();
    unsafe "observe the control block release" { if frees(1) != 1 { return 2; } }
    return result;
}
func Unexpected(take owner: Shared[Cell]): i32 { owner.Release(); return 0; }
func StrongLast(in storage: Allocator): i32 fails AllocError {
    unsafe "tag the next control block" { tag_next(2); }
    use owner = try Shared[Cell].Create(Cell { Value: 23 });
    use weak = owner.Downgrade();
    let value = match weak.Upgrade() { .None => 0, .Some(upgraded) => Read(take upgraded), };
    weak.Release();
    unsafe "observe the control block release" { if frees(2) != 0 { return 3; } }
    owner.Release();
    unsafe "observe the control block release" { if frees(2) != 1 { return 4; } }
    return value;
}
func Read(take owner: Shared[Cell]): i32 { let value = owner.Get().Value; owner.Release(); return value; }
func WeakLast(in storage: Allocator): i32 fails AllocError {
    unsafe "tag the next control block" { tag_next(3); }
    use owner = try Shared[Cell].Create(Cell { Value: 42 });
    use weak = owner.Downgrade();
    let value = match weak.Upgrade() { .None => 0, .Some(upgraded) => Read(take upgraded), };
    owner.Release();
    unsafe "observe the control block release" { if frees(3) != 0 { return 5; } }
    let expired = match weak.Upgrade() { .None => 0, .Some(upgraded) => Read(take upgraded), };
    weak.Release();
    unsafe "observe the control block release" { if frees(3) != 1 { return 6; } }
    return value + expired;
}
export func Main(in storage: Allocator): i32 {
    let a = Expired() catch { _ => 0, };
    let b = StrongLast() catch { _ => 0, };
    let c = WeakLast() catch { _ => 0, };
    if a != 11 or b != 23 or c != 42 { return 7; }
    unsafe "every control block is released exactly once" {
        if duplicate_frees() != 0 or allocation_errors() != 0 { return 8; }
    }
    return 42;
}"""
            """typedef unsigned long DWORD; typedef unsigned long long SIZE_T;
__declspec(align(16)) static unsigned char backing[65536];
struct Allocation { void* address; int tag; int releases; };
static struct Allocation allocations[64]; static SIZE_T offset; static int count, pending_tag, duplicates, unknowns;
void tag_next(int value) { pending_tag = value; }
int frees(int tag) { int result = 0; for (int i = 0; i < count; i++) if (allocations[i].tag == tag) result += allocations[i].releases; return result; }
int duplicate_frees(void) { return duplicates; }
int allocation_errors(void) {
    int errors = unknowns;
    for (int i = 0; i < count; i++) if (allocations[i].releases != 1) errors += 1;
    for (int tag = 1; tag <= 3; tag++) { int matches = 0; for (int i = 0; i < count; i++) if (allocations[i].tag == tag) matches += 1; if (matches != 1) errors += 1; }
    return errors;
}
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {
    (void)heap; (void)flags; SIZE_T size = (bytes + 15) & ~((SIZE_T)15); if (size == 0) size = 16;
    if (count == 64 || size > sizeof(backing) - offset) return (void*)0;
    void* result = backing + offset; offset += size;
    allocations[count].address = result; allocations[count].tag = pending_tag; pending_tag = 0; count += 1; return result;
}
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; }
int HeapFree(void* heap, DWORD flags, void* value) {
    (void)heap; (void)flags;
    for (int i = 0; i < count; i++) if (allocations[i].address == value) { if (allocations[i].releases != 0) duplicates += 1; allocations[i].releases += 1; return 1; }
    unknowns += 1; return 1;
}"""
            (RuntimeSupport.expectExit 42)

    // A source-free Upgrade publishes the Option.Some payload as backed by its Weak
    // parameter (BackedBy(result.Some, Parameter0)), and the projected relation is exactly
    // what the consumer's Bound, HIR and reachable MIR read. A consumer that upgrades a
    // Weak of its caller's allocator runs; one that upgrades a Weak of a scratch block's
    // allocator and returns the claim out of the block is SEM351.
    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Projection")>]
    member _.``source-free Upgrade publishes Parameter0 backing that every consumer phase reads``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = StableKey.create "shared_upgrade_source_free" |> Helpers.get
        let signer, verifier = ProjectionAuthority.createEphemeral ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-shared-upgrade-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "shared.bki")
        Directory.CreateDirectory root |> ignore

        try
            let bound =
                "module Std.Kernel; export union Option[T] { None, Some(T) } export struct Cell { Value: i32; } export func Upgrade(value: Weak[Cell]): Option[Shared[Cell]] { return value.Upgrade(); }"
                |> Helpers.parse
                |> Binding.bindPackageModule
                    "Buk.Std.Kernel"
                    None
                    None
                    (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                    context
                |> Helpers.get

            let preliminary =
                Service.projectPackageInterface package "test" builtins bound [] None None
                |> Helpers.get

            let cellKey =
                preliminary.Declarations |> List.find (_.Name >> (=) "Cell") |> _.DeclarationKey

            let optionKey =
                preliminary.Declarations
                |> List.find (_.Name >> (=) "Option")
                |> _.DeclarationKey

            // Option[Shared[Cell]] is a tag and a pointer; Shared and Weak are one pointer.
            let options =
                preliminary.TypeApplications
                |> List.filter (fun application -> application.TemplateKey = optionKey)
                |> List.map _.TypeKey
                |> Set.ofList

            let overlay =
                Projection.publicAbiTypeKeys
                    preliminary.Declarations
                    preliminary.TypeApplications
                    preliminary.FixedArrays
                |> Set.toList
                |> List.map (fun key ->
                    key,
                    if key = cellKey then { Size = 4; Alignment = 4 }
                    elif options.Contains key then { Size = 16; Alignment = 8 }
                    else { Size = 8; Alignment = 8 })
                |> Projection.targetOverlay target.Triple 64

            let projection =
                Service.projectPackageInterface package "test" builtins bound [ overlay ] None None
                |> Helpers.get

            Projection.emit signer path projection |> Helpers.get |> ignore

            let expected =
                [ BackedBy(
                      { Root = ResultRoot
                        Path = OptionSemanticRoles.payloadPath },
                      [ { Root = ParameterRoot 0; Path = [] } ]
                  ) ]

            let declaration = projection.Declarations |> List.find (_.Name >> (=) "Upgrade")

            let projected =
                declaration.Relations
                |> List.collect (fun hash ->
                    projection.Relations
                    |> List.find (fun relation -> relation.Hash = hash)
                    |> _.Descriptor
                    |> RelationDescriptor.relations)

            Assert.Equal<BoundaryRelation list>(expected, projected)

            let dependency =
                Service.loadSourceFreeDependency verifier package "test" path |> Helpers.get

            let compile (sourceFile: int) (source: string) =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create sourceFile)
                    (Encoding.UTF8.GetBytes source)
                    dependency

            let compiled =
                compile
                    98
                    "module Main; import Std.Kernel.{Cell, Option, Upgrade}; func Read(take owner: Shared[Cell]): i32 { let value = owner.Get().Value; owner.Release(); return value; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Value: 42 }); use weak = owner.Downgrade(); return match Upgrade(weak) { .None => 0, .Some(upgraded) => Read(take upgraded), }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
                |> function
                    | Ok compiled -> compiled
                    | Error failure -> failwithf "the caller-allocator Upgrade consumer failed: %A" failure

            Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)

            let imported =
                compiled.ProjectionBound.ImportedFunctions
                |> List.find (_.Name >> (=) "Upgrade")

            let hirImported =
                (Hir.value compiled.Hir).ImportedFunctions
                |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

            let mirImported =
                (Pipeline.value compiled.Mir).ImportedFunctions
                |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

            for relations in [ imported.Relations; hirImported.Relations; mirImported.Relations ] do
                Assert.Equal<BoundaryRelation list>(expected, RelationDescriptor.relations relations)

            let scratchEscape =
                "module Main; import Std.Kernel.{Cell, Option, Upgrade}; func Leak(in storage: Allocator): Option[Shared[Cell]] { scratch 256 as temp { use owner = Shared[Cell].Create(Cell { Value: 42 }, in: temp) catch { _ => panic, }; use weak = owner.Downgrade(); return Upgrade(weak); } } export func Main(): i32 { return 42; }"

            match compile 99 scratchEscape with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM351")
            | Error failure -> failwithf "unexpected failure from the scratch Upgrade consumer: %A" failure
            | Ok _ -> failwith "an Upgrade of a scratch-backed Weak escaped its scratch block"
        finally
            if Directory.Exists root then
                Directory.Delete(root, true)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Projection")>]
    member _.``source-free caller preserves Shared ownership contracts``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = StableKey.create "shared_source_free" |> Helpers.get
        let signer, verifier = ProjectionAuthority.createEphemeral ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-shared-source-free-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "shared.bki")
        Directory.CreateDirectory root |> ignore

        try
            let bound =
                "module SharedApi; export struct Cell { Value: i32; } @must_drop export struct Payload { Value: i32; @cleanup export func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Read(value: Shared[Cell]): i32 { return value.Get().Value; } export func Downgrade(value: Shared[Cell]): Weak[Cell] { return value.Downgrade(); }"
                |> Helpers.parse
                |> Binding.bindModule context
                |> Helpers.get

            let preliminary =
                Service.projectPackageInterface package "test" builtins bound [] None None
                |> Helpers.get

            let cellKey =
                preliminary.Declarations |> List.find (_.Name >> (=) "Cell") |> _.DeclarationKey

            let payloadKey =
                preliminary.Declarations
                |> List.find (_.Name >> (=) "Payload")
                |> _.DeclarationKey

            let overlay =
                Projection.publicAbiTypeKeys
                    preliminary.Declarations
                    preliminary.TypeApplications
                    preliminary.FixedArrays
                |> Set.toList
                |> List.map (fun key ->
                    key,
                    if key = cellKey || key = payloadKey then
                        { Size = 4; Alignment = 4 }
                    else
                        { Size = 8; Alignment = 8 })
                |> Projection.targetOverlay target.Triple 64

            let projection =
                Service.projectPackageInterface package "test" builtins bound [ overlay ] None None
                |> Helpers.get

            Projection.emit signer path projection |> Helpers.get |> ignore

            let expectedDowngrade =
                [ BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ]

            let declaration = projection.Declarations |> List.find (_.Name >> (=) "Downgrade")

            let projectedRelations =
                declaration.Relations
                |> List.collect (fun hash ->
                    projection.Relations
                    |> List.find (fun relation -> relation.Hash = hash)
                    |> _.Descriptor
                    |> RelationDescriptor.relations)

            Assert.Equal<BoundaryRelation list>(expectedDowngrade, projectedRelations)

            let dependency =
                Service.loadSourceFreeDependency verifier package "test" path |> Helpers.get

            let compiled =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 92)
                    (Encoding.UTF8.GetBytes
                        "module Main; import SharedApi.{Cell, Downgrade}; func ConsumeWeak(take weak: Weak[Cell]): i32 { weak.Release(); return 42; } func Run(in storage: Allocator): i32 fails AllocError { use value = try Shared[Cell].Create(Cell { Value: 42 }); return ConsumeWeak(take Downgrade(value)); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }")
                    dependency
                |> Helpers.get

            Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)

            let imported =
                compiled.ProjectionBound.ImportedFunctions
                |> List.find (_.Name >> (=) "Downgrade")

            let hirImported =
                (Hir.value compiled.Hir).ImportedFunctions
                |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

            let mirImported =
                (Pipeline.value compiled.Mir).ImportedFunctions
                |> List.find (fun function' -> function'.FunctionId = imported.FunctionId)

            for relations in [ imported.Relations; hirImported.Relations; mirImported.Relations ] do
                Assert.Equal<BoundaryRelation list>(expectedDowngrade, RelationDescriptor.relations relations)

            let compileConsumer (sourceFile: int) (source: string) =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create sourceFile)
                    (Encoding.UTF8.GetBytes source)
                    dependency

            let dischargedFailure =
                "module Main; import SharedApi.{Cell, Downgrade}; union Failure { Bad } func ConsumeWeak(take weak: Weak[Cell]): i32 fails Failure { use retained = take weak; fail Failure.Bad; } func Run(in storage: Allocator): i32 fails Failure { use value = Shared[Cell].Create(Cell { Value: 42 }, in: storage) catch { _ => panic, }; return try ConsumeWeak(take Downgrade(value)); } export func Main(): i32 { return 42; }"

            compileConsumer 96 dischargedFailure |> Helpers.get |> ignore

            let escapingFailure =
                "module Main; import SharedApi.{Cell, Downgrade}; union Failure { Bad(Weak[Cell]) } func ConsumeWeak(take weak: Weak[Cell]): i32 fails Failure { fail Failure.Bad(take weak); } func Run(in storage: Allocator): i32 fails Failure { use value = Shared[Cell].Create(Cell { Value: 42 }, in: storage) catch { _ => panic, }; return try ConsumeWeak(take Downgrade(value)); } export func Main(): i32 { return 42; }"

            match compileConsumer 97 escapingFailure with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM351")
            | Error failure -> failwithf "unexpected failure from escaping Weak consumer: %A" failure
            | Ok _ -> failwith "a Weak carried by a caller failure escaped its local Shared backing"

            Assert.Contains(
                Pipeline.value compiled.Mir |> _.Types,
                fun type' ->
                    match type'.Kind with
                    | MirShared _ -> true
                    | _ -> false
            )

            for sourceFile, source in
                [ 93,
                  "module Main; import SharedApi.{Payload}; func Drop(take value: Shared[Payload]) { value.Release(); return; } export func Main(): i32 { return 42; }"
                  94,
                  "module Main; import SharedApi.{Payload}; func Make(in storage: Allocator): Box[Payload] fails AllocError { return try Box[Payload].Create(Payload { Value: 42 }); } export func Main(in storage: Allocator): i32 { return 42; }" ] do
                let payloadConsumer =
                    Service.compileSourceFreeConsumer
                        target
                        (SourceFileId.create sourceFile)
                        (Encoding.UTF8.GetBytes source)
                        dependency
                    |> Helpers.get

                let body = Pipeline.value payloadConsumer.Mir
                let payload = body.Types |> List.find (_.Name >> (=) "Payload")

                Assert.Contains(
                    body.ImportedFunctions,
                    fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some payload.TypeId
                )

            // The source twin (corpus fail/ownership-ice/box-must-drop-payload-let-return)
            // is SEM166: the imported payload keeps its MustDrop root, so a Box of it
            // bound with `let` is rejected across the .bki boundary too.
            match
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 95)
                    (Encoding.UTF8.GetBytes
                        "module Main; import SharedApi.{Payload}; func Make(in storage: Allocator): Box[Payload] fails AllocError { let value = try Box[Payload].Create(Payload { Value: 42 }); return value; } export func Main(in storage: Allocator): i32 { return 42; }")
                    dependency
            with
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
            | Error failure -> failwithf "unexpected source-free Box let failure: %A" failure
            | Ok _ -> failwith "source-free Box of a MustDrop payload was admitted by let"
        finally
            Directory.Delete(root, true)
