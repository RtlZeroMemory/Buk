// What this file is:
// Borrow, memory and explanation tests. `PrimitiveMemoryTests` is one xUnit collection in that domain.
// What it does:
// Checks ownership facts, explanations and relation adversaries.
// Why and how:
// Malformed IR neighbors stay independent of native execution proofs. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "borrow")>]
type PrimitiveMemoryTests() =

    let source =
        "module Main; func Widen(value: u8): usize { return usize.From(value); } func Add(left: usize, right: usize): usize { return left + right; } export func Main(): i32 { let wide = Widen(40); let total = Add(wide, 2); if total == 42 { return 42; } return 0; }"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 and usize use the normal native compiler path``() =
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("zext i8", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("llvm.uadd.with.overflow.i64", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("icmp eq i64", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 literal range fails closed``() =
        match Helpers.bind "module Main; func Bad(): u8 { return 256; } export func Main(): i32 { return 42; }" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM006")
        | Ok _ -> failwith "out-of-range u8 literal reached HIR"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``crossing requirements use structural compiler evidence``() =
        let instantiate source =
            let context = Helpers.semanticContext ()

            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get
            |> Pipeline.lower (Helpers.builtins context)
            |> MirText.instantiate

        instantiate
            "module Main; func Handoff(value: i32) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = 42; Handoff(value); return 42; }"
        |> Helpers.get
        |> ignore

        match
            instantiate
                "module Main; func Handoff(value: StringView) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = \"borrowed\"; Handoff(value); return 42; }"
        with
        | Error problem when problem.StartsWith("MIR080 crossing requirement is not proven") -> ()
        | Error problem -> failwith $"wrong crossing rejection: {problem}"
        | Ok _ -> failwith "borrowed StringView forged Send"

        for source in
            [ "module Main; @no_send struct Guard { Value: i32; } func Handoff(value: Guard) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = Guard { Value: 42 }; Handoff(value); return 42; }"
              "module Main; @no_send struct Guard { Value: i32; } struct Wrapper { Value: Guard; } func Handoff(value: Wrapper) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = Wrapper { Value: Guard { Value: 42 } }; Handoff(value); return 42; }" ] do
            match instantiate source with
            | Error problem when problem.StartsWith("MIR080 crossing requirement is not proven") -> ()
            | Error problem -> failwith $"wrong NoSend crossing rejection: {problem}"
            | Ok _ -> failwith "@no_send type forged Send"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``compiler-known view layouts are address-shaped and non-fabricable``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Shared(value: View[i32]): i32 { return 42; } func Exclusive(change value: MutView[i32]): i32 { return 42; } func Slice(value: Span[i32]): i32 { return 42; } func Mutable(change value: MutableSpan[i32]): i32 { return 42; } export func Main(): i32 { return 42; }"

        let builtins = Pipeline.builtins ready
        let unchecked = Pipeline.value ready
        let layouts = (Abi.plan Helpers.target ready |> Helpers.get).Layout.Types

        let sourcePoint = unchecked.SourcePoints.Head

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints = { sourcePoint with Index = -1 } :: unchecked.SourcePoints.Tail }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceBlocks =
                        unchecked.SourceBlocks
                        |> List.map (fun (functionId, blockId, count) ->
                            if functionId = sourcePoint.FunctionId && blockId = sourcePoint.BlockId then
                                functionId, blockId, System.Int32.MaxValue
                            else
                                functionId, blockId, count)
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        let localOrigin = unchecked.LocalOrigins.Head
        let forgedLocal = LocalId.create 999999

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceLocals = (localOrigin.FunctionId, forgedLocal) :: unchecked.SourceLocals
                    LocalOrigins =
                        { localOrigin with
                            LocalId = forgedLocal }
                        :: unchecked.LocalOrigins }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    LocalOrigins =
                        match unchecked.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                LocalId = LocalId.create 999999 }
                            :: rest
                        | [] -> failwith "memory MIR has no local origins" }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            BlockId = BlockId.create 999 }
                        :: unchecked.SourcePoints.Tail }
            |> Helpers.refusedWith "MIR064 invalid source map metadata: unauthenticated source map"
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddress builtins.I32)
            |> List.length
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddressCount builtins.I32)
            |> List.length
        )

        Assert.All(layouts, fun layout -> Assert.Equal(8, layout.Alignment))
        Assert.Equal<int list>([ 8; 8; 16; 16 ], layouts |> List.map _.Size |> List.sort)

        match
            Helpers.bind
                "module Main; func Forge(): View[i32] { return View[i32] { Value: 0 }; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM204")
        | Ok _ -> failwith "safe source fabricated View"

        for viewType in [ "View[Owner]"; "MutView[Owner]" ] do
            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Payload; }} func Steal(owner: {viewType}): Payload {{ return take owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM124")
            | Ok _ -> failwith $"{viewType} granted ownership of its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Payload; }} func Steal(owner: {viewType}): Payload {{ return owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} implicitly transferred its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Payload; }} func Steal(owner: {viewType}): Payload {{ let stolen = owner.Item; return stolen; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} stored its underlying value as an owner"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Payload; }} func Steal(owner: {viewType}): Payload {{ return match owner.Item {{ stolen => stolen, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Option[Payload]; }} func Steal(owner: {viewType}): Payload {{ if owner.Item is .Some(stolen) {{ return stolen; }} panic; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through an is-pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Option[Payload]; }} func Steal(owner: {viewType}): Payload {{ return match true {{ true if owner.Item is .Some(stolen) => stolen, true => panic, false => panic, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a guarded pattern"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ Value: i32; }} struct Owner {{ Item: Payload; }} func Forward(value: Payload): Payload {{ return value; }} func Steal(owner: {viewType}): Payload {{ return Forward(owner.Item); }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through Look"

        match
            Helpers.bind
                "module Main; func FromInteger(address: usize): View[i32] { return address; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | Ok _ -> failwith "usize fabricated a safe View address"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``matching a viewed union lends its payload``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Holder { Empty, Item(Cell) } struct Cell { Value: i32; } struct Owner { Value: Holder; } func Borrow(holder: View[Holder]): View[Cell] { return match holder { .Empty => panic, .Item(value) => value, }; } export func Main(): i32 { let owner = Owner { Value: Holder.Item(Cell { Value: 42 }) }; return Borrow(owner.Value).Value; }"

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Box views read and mutate the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { var box = try Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); let before = shared.Value; var exclusive = box.GetMut(); exclusive.Value = 41; return before + exclusive.Value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("box_view", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("view_field", (artifact.LlvmText.Value |> Helpers.get))

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let liveShared =
            "module Main; struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { var box = try Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); var exclusive = box.GetMut(); exclusive.Value = 41; return shared.Value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match liveShared |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong live View conflict: {problem}"
        | Ok _ -> failwith "MutView overlapped a live shared View"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested MutView field mutation writes the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { Value: i32; } struct Outer { Item: Inner; } func Run(in storage: Allocator): i32 fails AllocError { var box = try Box[Outer].Create(Outer { Item: Inner { Value: 1 } }); var exclusive = box.GetMut(); exclusive.Item.Value = 42; return exclusive.Item.Value; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Inner { Value: i32; } struct Outer { Item: View[Inner]; } func Write(outer: MutView[Outer]) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "MutView wrote through a nested shared View"

        let nestedViewRoot =
            Helpers.tempSourcePackage
                "module Main; struct Inner { Value: i32; } struct Outer { Item: MutView[Inner]; } func Write(outer: MutView[Outer]) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"

        let nestedViewArtifact =
            Service.build (Path.Combine(nestedViewRoot, "buk.toml")) (Path.Combine(nestedViewRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run nestedViewArtifact.ExecutablePath)
