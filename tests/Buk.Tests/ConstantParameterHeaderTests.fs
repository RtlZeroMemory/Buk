// What this file is:
// Semantic admission and language-behavior tests. `ConstantParameterHeaderTests` is one xUnit collection in that domain.
// What it does:
// Binds source, verifies HIR/MIR neighbors and runs selected native proofs.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type ConstantParameterHeaderTests() =

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("Tag[20 + 22]")>]
    [<InlineData("Tag[Answer]")>]
    member _.``const generic arguments share normalized nominal identity``(typeName: string) =
        Helpers.bind
            $"module Main; const Answer: usize = 42; struct Tag[const N: usize] {{ Value: i32; }} func Check(value: Tag[42]): i32 {{ return value.Value; }} export func Main(): i32 {{ return Check({typeName} {{ Value: 42 }}); }}"
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``const generic function arguments and parameter expressions bind``() =
        Helpers.bind
            "module Main; func Value[const N: usize](): usize { return N + 1; } export func Main(): i32 { if Value[40 + 1]() == 42 { return 42; } return 1; }"
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Wrong: u8 = 42; func Value[const N: usize]() {} export func Main(): i32 { Value[Wrong](); return 42; }")>]
    [<InlineData("func Value[const N: usize](value: N) {} export func Main(): i32 { return 42; }")>]
    member _.``const generic arguments reject wrong width and runtime type confusion``(source: string) =
        match Helpers.bind ("module Main; " + source) with
        | Error diagnostics ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM327" || diagnostic.Id = "SEM078")
        | Ok _ -> failwith "invalid constant argument type was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``const parameter headers retain exact usize kind and distinct identity``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let tree = Helpers.parse "module Main; struct Buffer[T, const N: usize] {}"
        Assert.Empty tree.Diagnostics
        let headers, _, diagnostics = DeclarationIndex.declareTypes builtins tree context
        Assert.Empty diagnostics
        let header = Assert.Single headers
        Assert.Equal(ConstKind builtins.USize, header.Parameters[1].Kind)
        Assert.NotEqual(header.TypeId, header.Parameters[1].TypeId)
        Assert.NotEqual(header.Parameters[0].TypeId, header.Parameters[1].TypeId)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const N: i32")>]
    [<InlineData("const N: bool")>]
    [<InlineData("const N: usize, const N: usize")>]
    [<InlineData("N, const N: usize")>]
    member _.``invalid const parameter headers reject before allocating the invalid slot``(parameters: string) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let tree = Helpers.parse $"module Main; struct Buffer[{parameters}] {{}}"
        Assert.Empty tree.Diagnostics
        let _, _, diagnostics = DeclarationIndex.declareTypes builtins tree context
        Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM081")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Read[T](): i32 { let values: [i32; T.Capacity] = [42; 2]; return values[0]; }")>]
    [<InlineData("func Count[T, const N: usize](): usize requires T: Sized { return N; } func Read[T](): usize { return Count[T,T.Capacity](); }")>]
    [<InlineData("const Hidden: usize = T.Capacity; func Read[T](): usize requires T: Sized { return Hidden; }")>]
    member _.``required associated constants need their own declaration evidence``(declaration: string) =
        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} {declaration} export func Main(): i32 {{ return 42; }}"

        let tree = Helpers.parse source
        Assert.Empty tree.Diagnostics

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "unowned constraint evidence authorized a required constant"
