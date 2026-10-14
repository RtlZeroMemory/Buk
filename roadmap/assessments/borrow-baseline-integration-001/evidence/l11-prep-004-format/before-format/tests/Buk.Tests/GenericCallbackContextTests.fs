// What this file is:
// Syntax, package and binding tests. `GenericCallbackContextTests` is one xUnit collection in that domain.
// What it does:
// Parses, binds and lowers source without claiming host execution.
// Why and how:
// Callable and package cases are split so focused filters match their domain. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "syntax")>]
type GenericCallbackContextTests() =

    [<Theory; Trait("Category", "Callable"); Trait("Category", "SemanticCore")>]
    [<InlineData("Use(Cell { Value: 42 }, |item| item.Value)", true)>]
    [<InlineData("Use[Cell](Cell { Value: 42 }, |item| item.Value)", true)>]
    [<InlineData("Use(value: Cell { Value: 42 }, action: |item| item.Value)", true)>]
    [<InlineData("Use(action: |item| item.Value, value: Cell { Value: 42 })", true)>]
    [<InlineData("Use[i32](Cell { Value: 42 }, |item| item)", false)>]
    [<InlineData("UsePair(Cell { Value: 42 }, true, |item| item.Value)", false)>]
    [<InlineData("InHolder(Holder[Cell] { Value: Cell { Value: 42 } }, |item| item.Value)", true)>]
    [<InlineData("Pick[Cell](Cell { Value: 21 }, 21, |item, other| item.Value + other)", true)>]
    [<InlineData("Pick[U: i32](Cell { Value: 21 }, 21, |item, other| item.Value + other)", true)>]
    member _.``generic callback context uses whole expression principal evidence``(expression: string, admitted: bool) =
        let source =
            $"module Main; struct Cell {{ Value: i32; }} struct Holder[T] {{ Value: T; }} func Use[T](value: T, func action(T): i32): i32 {{ return action(value); }} func UsePair[T](left: T, right: T, func action(T): i32): i32 {{ return action(left); }} func InHolder[T](holder: Holder[T], func action(T): i32): i32 {{ return action(holder.Value); }} func Pick[T,U](value: T, other: U, func action(T,U): i32): i32 {{ return action(value, other); }} export func Main(): i32 {{ return {expression}; }}"

        match Helpers.bind source with
        | Ok bound when admitted ->
            Hir.lower bound
            |> Hir.verify (Helpers.builtins bound.Module.Context)
            |> Helpers.get
            |> ignore
        | Error diagnostics when not admitted -> Assert.NotEmpty(diagnostics)
        | other -> failwithf "unexpected generic callback admission: %A" other

    [<Fact; Trait("Category", "Callable"); Trait("Category", "SemanticCore")>]
    member _.``generic callback context can start from the expected result``() =
        Helpers.bind
            "module Main; struct Cell { Value: i32; } func Choose[T](func action(T): i32, value: T): T requires T: Copy { action(value); return value; } func Expected(): Cell { return Choose(|item| item.Value, Cell { Value: 42 }); } export func Main(): i32 { return Expected().Value; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "SemanticCore")>]
    member _.``generic callback inference retains progress and later conflicts``(conflict: bool) =
        let parameters =
            [ 0..31 ]
            |> List.map (fun index -> $"func action{index}(T): i32")
            |> String.concat ", "

        let callbacks = List.replicate 32 "|item| item.Value" |> String.concat ", "
        let last = if conflict then "true" else "Cell { Value: 42 }"

        let source =
            $"module Main; struct Cell {{ Value: i32; }} func Many[T](value: T, {parameters}, last: T): i32 {{ return action31(value); }} export func Main(): i32 {{ return Many(Cell {{ Value: 42 }}, {callbacks}, {last}); }}"

        match Helpers.bind source with
        | Ok _ when not conflict -> ()
        | Error diagnostics when conflict -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM083")
        | other -> failwithf "unexpected repeated callback admission: %A" other
