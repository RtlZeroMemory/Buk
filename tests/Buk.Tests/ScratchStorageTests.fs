// What this file is:
// Native-domain executable Buk tests. `ScratchStorageTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Xunit

[<Trait("Slice", "native")>]
type ScratchStorageTests() =

    let build source =
        let root = Helpers.tempKernelSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch exact capacity allocates and reclaims through the ordinary owner``() =
        let artifact =
            build
                "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails AllocError { scratch 4 as temp { let value = try Box[i32].Create(42, in: temp); return Consume(take value); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch loop entry resets one lexical reservation``() =
        let artifact =
            build
                "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails AllocError { var total = 0; var index = 0; while index < 2 { scratch 4 as temp { let value = try Box[i32].Create(21, in: temp); total = total + Consume(take value); } index = index + 1; } return total; } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Run(capacity: usize): i32 { scratch capacity as temp { return 42; } }")>]
    [<InlineData("func Run(): Box[i32] fails AllocError { scratch 4 as temp { let value = try Box[i32].Create(42, in: temp); return value; } }")>]
    member _.``scratch rejects runtime capacity and escaping ownership``(declaration: string) =
        let result =
            Helpers.bind ("module Main; " + declaration + " export func Main(): i32 { return 42; }")

        Assert.True(Result.isError result, sprintf "%A" result)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``noalloc rejects allocation routed through scratch``() =
        let result =
            build
                "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails AllocError [noalloc] { scratch 4 as temp { let value = try Box[i32].Create(42, in: temp); return Consume(take value); } } export func Main(): i32 { return 42; }"

        Assert.True(Result.isError result, sprintf "%A" result)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch zero capacity is legal and one-over capacity enters controlled Panic``() =
        let zero =
            build "module Main; export func Main(): i32 [noalloc] { scratch 0 as temp { return 42; } }"
            |> Helpers.get

        let exhausted =
            build
                "module Main; func Run(): i32 fails AllocError { scratch 3 as temp { let value = try Box[i32].Create(42, in: temp); return 0; } } export func Main(): i32 { return Run() catch { _ => 42, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run zero.ExecutablePath)
        Assert.Equal(101, Helpers.run exhausted.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(16, 42)>]
    [<InlineData(15, 101)>]
    member _.``scratch alignment padding consumes usable capacity``(capacity: int, expected: int) =
        let source =
            $"module Main; func Byte(take value: Box[u8]): i32 {{ return 20; }} func Wide(take value: Box[i64]): i32 {{ return 22; }} func Run(): i32 fails AllocError {{ scratch {capacity} as temp {{ let first = try Box[u8].Create(1, in: temp); let left = Byte(take first); let second = try Box[i64].Create(2, in: temp); return left + Wide(take second); }} }} export func Main(): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact = build source |> Helpers.get
        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``scratch reclaim is monotonic and resize consumes a new region``() =
        let repeated =
            build
                "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Run(): i32 fails AllocError { scratch 4 as temp { let first = try Box[i32].Create(20, in: temp); let ignored = Consume(take first); let second = try Box[i32].Create(22, in: temp); return ignored + Consume(take second); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        let resized =
            build
                "module Main; func Consume(take values: List[i32]): i32 { let count = values.Count(); return 42; } func Run(): i32 fails AllocError { scratch 12 as temp { var values = try List[i32].Create(1, in: temp); values.AddReserved(42); try values.Reserve(1); return Consume(take values); } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(101, Helpers.run repeated.ExecutablePath)
        Assert.Equal(42, Helpers.run resized.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``nested and generic scratch regions retain distinct capacity``() =
        let artifact =
            build
                "module Main; func Consume(take value: Box[i32]): i32 { return value.Get(); } func Generic[const N: usize](value: i32): i32 fails AllocError { scratch N as temp { let item = try Box[i32].Create(value, in: temp); return Consume(take item); } } func Run(): i32 fails AllocError { scratch 4 as outer { let first = try Box[i32].Create(20, in: outer); let left = Consume(take first); scratch 4 as inner { let second = try Box[i32].Create(20, in: inner); let middle = Consume(take second); return left + middle + try Generic[4](2); } } } export func Main(): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Ffi"); Trait("Category", "Native")>]
    member _.``raw Offset advances in element units and permits one-past formation only``() =
        let artifact =
            build
                "module Main; export func Main(): i32 { var values: [i32; 2] = [20, 22]; let span = values.AsSpan(); unsafe \"the live span supplies the exact pointer extent\" { let pointer = span.AsPointer(); let second = pointer.Offset(1); let onePast = pointer.Offset(2); onePast.Nullable(); return second.Read(); } }"
            |> Helpers.get

        Assert.Equal(22, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Explanation")>]
    member _.``storage explanation separates semantic footprint from machine frame bytes``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { scratch 8 as temp { let value: i32 = 42; return value; } }"

        let report =
            Service.semanticExplanation "storage" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let facts = report.Explanations |> List.collect _.Truth
        let scratch = facts |> List.find (fun value -> value.Kind = "scratch-storage")

        let footprint =
            facts |> List.find (fun value -> value.Kind = "target-storage-footprint")

        Assert.Contains(("usable-capacity", "8"), scratch.Properties)
        Assert.Contains(("machine-frame-bytes", "not claimed"), footprint.Properties)
        Assert.Contains(("recursive-call-depth", "unknown and excluded"), footprint.Properties)
        Assert.Contains(("foreign-frame-contribution", "unknown and excluded"), footprint.Properties)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Projection"); Trait("Category", "Native")>]
    member _.``generic scratch capacity survives source deleted projection``() =
        let source =
            "module Main; import Scratch.{Probe}; export func Main(): i32 { return Probe[1](); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "scratch")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "scratch.buk")

        File.WriteAllText(
            librarySource,
            "module Scratch; export func Probe[const N: usize](): i32 { scratch N as temp { return 42; } }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s07-scratch\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "scratch = { path = \"scratch\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; Path.Combine(root, "src", "main.buk") ] do
            File.Delete path
            Assert.False(File.Exists path)

        let consumer =
            "module Main; import Scratch.{Probe}; export func Main(): i32 { return Probe[2](); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 907)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s07-scratch" |> Helpers.get, Path.Combine(output, "s07-scratch.bki"), true ]
            |> Helpers.get

        Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("type Work = func take(): i32; func Run(): Work fails AllocError { scratch 4 as temp { let value = try Box[i32].Create(42, in: temp); let work: Work = [take value] || value.Get(); return work; } }",
                 "SEM351")>]
    member _.``MIR rejects a take capture escaping from scratch``(declaration: string, expectedId: string) =
        let result =
            build ("module Main; " + declaration + " export func Main(): i32 { return 42; }")

        match result with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ expectedId ], diagnostics |> List.map _.Id)
        | Error problem -> failwithf "scratch escape did not produce source diagnostics: %A" problem
        | Ok _ -> failwith "a scratch-backed view or callable escaped its lexical region"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("take", false); InlineData("change", true)>]
    member _.``changed owner storage views retain their parameter authority``(mode: string, accepted: bool) =
        let result =
            build
                $"module Main; func Probe({mode} values: List[i32]): Span[i32] {{ values.AddReserved(42); return values.AsSpan(); }} export func Main(in storage: Allocator): i32 {{ var values = List[i32].Create(1) catch {{ _ => panic, }}; let observed = Probe({mode} values); if observed.Count() == 1 {{ return 42; }} return 0; }}"

        match result with
        | Ok artifact when accepted -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Helpers.Diagnosed diagnostics) when not accepted ->
            Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id)
        | result -> failwithf "unexpected storage-view authority result: %A" result

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Run(): View[i32] fails AllocError { scratch 4 as temp { var value = try Box[i32].Create(42, in: temp); return value.Get(); } }")>]
    [<InlineData("type Work = func(): i32; func Run(): Work fails AllocError { scratch 4 as temp { let value = try Box[i32].Create(42, in: temp); return [take value] || value.Get(); } }")>]
    [<InlineData("interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(waiter: erased Waiter): i32 { scratch 4 as temp { return await waiter.Wait(); } }")>]
    member _.``scratch rejects view callable and suspension escape``(declaration: string) =
        let result =
            Helpers.bind ("module Main; " + declaration + " export func Main(): i32 { return 42; }")

        Assert.True(Result.isError result, sprintf "%A" result)
