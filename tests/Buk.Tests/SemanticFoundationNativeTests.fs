// What this file is:
// Semantic admission and language-behavior tests. `SemanticFoundationNativeTests` is one xUnit collection in that domain.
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
type SemanticFoundationNativeTests() =
    let program =
        "module Main;\n"
        + "func Compute(limit: i32): i32 {\n"
        + "  var total: i32 = 0; var i = 0;\n"
        + "  while i < limit {\n"
        + "    i = i + 1;\n"
        + "    if i == 2 { continue; }\n"
        + "    total = total + i;\n"
        + "    if total > 10 { break; }\n"
        + "  }\n"
        + "  return total;\n"
        + "}\n"
        + "export func Main(): i32 { let answer = Compute(6); return answer; }\n"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``HIR collection rejection fields reject malformed layouts``(set: bool) =
        let source =
            "module Main; enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { Value: T; Error: E; } struct Invalid { Value: i32; Other: i32; Extra: i32; } "
            + (if set then
                   "func Recover(failure: Rejected[i32,BoundsError]): i32 { return failure.Value; } "
               else
                   "func Recover(failure: Rejected[i32,CapacityError]) { return; } ")
            + "export func Main(): i32 { var items = SmallList[i32, 1].Create(); "
            + (if set then
                   "return items.Set(0, 42) catch { failure => Recover(failure), };"
               else
                   "items.Add(42) catch { failure => Recover(failure), }; return 42;")
            + " }"

        let root = Helpers.tempKernelSourcePackage source
        let output = Path.Combine(root, "out")
        Service.build (Path.Combine(root, "buk.toml")) output |> Helpers.get |> ignore

        let packages =
            [ "Buk.Std.Kernel", [ "CapacityError"; "Never"; "Option"; "Rejected"; "Result" ]
              "Buk.Std.Memory", [ "BoundsError" ] ]
            |> List.map (fun (package, names) ->
                StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let compiled =
            Service.compilePublishedSourceFree
                (Buk.Project.Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (File.ReadAllBytes(Path.Combine(root, "src", "main.buk")))
                packages
            |> Helpers.get

        let builtins = SemanticContext.builtins compiled.Bound.Context
        let hir = Hir.value compiled.Hir

        Hir.verify builtins hir |> Helpers.get |> ignore

        let rejected =
            hir.Types |> List.find (fun definition -> definition.Name = "Invalid")

        let fields = rejected.Fields

        let forge (value: HirExpression) =
            match value.Kind with
            | HirCatch(operand, _, _, _) ->
                match operand.Kind with
                | HirSmallListSet(receiver, index, payload, _, valueField, errorField, failure) ->
                    { operand with
                        Kind =
                            HirSmallListSet(receiver, index, payload, rejected.TypeId, valueField, errorField, failure) }
                | HirListAdd(small, receiver, payload, _, valueField, errorField, failure) ->
                    { operand with
                        Kind = HirListAdd(small, receiver, payload, rejected.TypeId, valueField, errorField, failure) }
                | _ -> value
            | _ -> value

        let forgeStatement =
            function
            | HirReturn(local, value, origin) -> HirReturn(local, forge value, origin)
            | HirExpressionStatement(value, origin) -> HirExpressionStatement(forge value, origin)
            | statement -> statement

        for malformed in
            [ []
              [ fields[0] ]
              fields
              List.rev fields
              [ { fields[0] with Type = builtins.Bool }; fields[1] ] ] do
            let forged =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements = body.Statements |> List.map forgeStatement })
                    Types =
                        hir.Types
                        |> List.map (fun definition ->
                            if definition.TypeId = rejected.TypeId then
                                { definition with Fields = malformed }
                            else
                                definition) }

            Assert.Equal(
                Error(
                    if set then
                        "HIR059 invalid collection Set"
                    else
                        "HIR041 invalid List.Add"
                ),
                Hir.verify builtins forged
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``structural tuples infer project fields pattern-match and execute natively``() =
        let source =
            "module Main; func First[T](take pair: (T, i32)): T { return match pair { (value, _) => value, }; } export func Main(): i32 { let pair = (40, 2); return First(take pair) + 2; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop capability is nominal obligation checked and lexically subordinate``() =
        let defaulted =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } func Through[T](take value: T, using cleanup: Cleanup[T]): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through[i32](42); }"

        let defaultedRoot = Helpers.tempSourcePackage defaulted

        let artifact =
            Service.build (Path.Combine(defaultedRoot, "buk.toml")) (Path.Combine(defaultedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let explicit =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Stateful { Value: i32; } conform Stateful to Cleanup[Resource] { func Cleanup(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); return; } } func Through(take value: Resource, using cleanup: Cleanup[Resource]): i32 { cleanup.Cleanup(take value); return 42; } func Forward(using provider: Stateful): i32 { return Through(take Resource { Value: provider.Value }); } export func Main(): i32 { let provider = Stateful { Value: 7 }; return Forward(provider: provider); }"

        let explicitRoot = Helpers.tempSourcePackage explicit

        let explicitArtifact =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run explicitArtifact.ExecutablePath)

        for rejected in
            [ "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Through(take value: Resource, using cleanup: Cleanup[Resource]): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through(take Resource { Value: 1 }); }"
              "module Main; interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } func Through(take value: i32, using cleanup: Cleanup[i32]): i32 { cleanup.Cleanup(take value); return 42; } export func Main(): i32 { return Through(1); }" ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | other -> failwithf "expected SEM144, found %A" other

        for malformed in
            [ "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T); } export func Main(): i32 { return 42; }"
              "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } conform Unit to Cleanup[i32]; export func Main(): i32 { return 42; }" ] do
            let malformedRoot = Helpers.tempSourcePackage malformed

            match Service.build (Path.Combine(malformedRoot, "buk.toml")) (Path.Combine(malformedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM315")
            | other -> failwithf "expected SEM315, found %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``default noop callable evidence is exact owned environment evidence``() =
        let prefix =
            "module Main; @default_noop interface Cleanup[T] { func Cleanup(take value: T) [noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Consume(take resource: Resource): i32 [noalloc, no_panic, no_trap] { resource.Close(); return 1; } func Invoke(take work: Work, using cleanup: Cleanup[Work]): i32 { cleanup.Cleanup(take work); return 42; } "

        let captureFreeRoot =
            Helpers.tempSourcePackage (prefix + "export func Main(): i32 { return Invoke(|| 1); }")

        let captureFree =
            Service.build (Path.Combine(captureFreeRoot, "buk.toml")) (Path.Combine(captureFreeRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run captureFree.ExecutablePath)

        let captureFreeAliasRoot =
            Helpers.tempSourcePackage (
                prefix
                + "export func Main(): i32 { let first: Work = || 1; let second: Work = first; return Invoke(take second); }"
            )

        let captureFreeAlias =
            Service.build (Path.Combine(captureFreeAliasRoot, "buk.toml")) (Path.Combine(captureFreeAliasRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run captureFreeAlias.ExecutablePath)

        let lookCapturedRoot =
            Helpers.tempSourcePackage (
                prefix
                + "func Look(take resource: Resource): i32 { let answer = Invoke([resource] || resource.Value); resource.Close(); return answer; } export func Main(): i32 { return Look(take Resource { Value: 1 }); }"
            )

        let lookCaptured =
            Service.build (Path.Combine(lookCapturedRoot, "buk.toml")) (Path.Combine(lookCapturedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run lookCaptured.ExecutablePath)

        let explicitRoot =
            Helpers.tempSourcePackage (
                prefix
                + "enum Stateful { Value } conform Stateful to Cleanup[Work] { func Cleanup(take value: Work) [noalloc, no_panic, no_trap] { let ignored = value(); return; } } func Owned(take resource: Resource, using provider: Stateful) { let ignored = Invoke([take resource] || Consume(take resource)); return; } export func Main(): i32 { let provider = Stateful.Value; Owned(take Resource { Value: 1 }, provider: provider); return 42; }"
            )

        let explicit =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run explicit.ExecutablePath)

        let freeThenOwned =
            prefix
            + "func Free(): i32 { return Invoke(|| 1); } func Owned(take resource: Resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } export func Main(): i32 { return Free(); }"

        let ownedThenFree =
            prefix
            + "func Owned(take resource: Resource): i32 { let answer = Invoke([take resource] || Consume(take resource)); return answer; } func Free(): i32 { return Invoke(|| 1); } export func Main(): i32 { return Free(); }"

        let ownedAlias =
            prefix
            + "func Owned(take resource: Resource): i32 { let first: Work = [take resource] || Consume(take resource); let second: Work = first; return Invoke(take second); } export func Main(): i32 { return Owned(take Resource { Value: 1 }); }"

        for rejected in [ freeThenOwned; ownedThenFree; ownedAlias ] do
            let rejectedRoot = Helpers.tempSourcePackage rejected

            match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM144")
            | other -> failwithf "expected capture-bearing SEM144, found %A" other

        let doubleTakeRoot =
            Helpers.tempSourcePackage (
                prefix
                + "export func Main(): i32 { use resource = Resource { Value: 1 }; let work: Work = [take resource] || Consume(take resource); resource.Close(); let ignored = work(); return 42; }"
            )

        match Service.build (Path.Combine(doubleTakeRoot, "buk.toml")) (Path.Combine(doubleTakeRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | other -> failwithf "expected use-after-capture rejection, found %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``functions locals calls and control execute natively``() =
        let root = Helpers.tempSourcePackage program

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(13, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer runs lexical actions in reverse order on scope and loop exits``() =
        let source =
            "module Main; export func Main(): i32 { var marker = false; var lifo = false; { defer { lifo = marker; } defer { marker = true; } } var continued = false; var broken = false; var i = 0; while i < 3 { i = i + 1; defer { continued = true; } if i == 1 { continue; } defer { broken = true; } break; } if lifo { if continued { if broken { return 42; } } } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``general defer thunks execute calls conditionals and LIFO natively``() =
        let source =
            "module Main; func Set(change value: i32) [noalloc, no_panic, no_trap] { value = 42; return; } export func Main(): i32 { var value = 0; { defer { if true { Set(change value); } } defer { value = 20; } } return value; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``defer preserves Return and Fail payloads before cleanup``() =
        let source =
            "module Main; union E { Bad(i32) } func R(): i32 { var value = 1; defer { value = 2; } return value; } func F(): i32 fails E { var value = 1; defer { value = 2; } fail E.Bad(value); } export func Main(): i32 { let failed = F() catch { .Bad(value) => value, }; return R() + failed + 40; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export func Main(): i32 { let value = 1; value = 2; return value; }")>]
    [<InlineData("module Main; export func Main(): i32 { return Missing(); }")>]
    [<InlineData("module Main; export func Main(): i32 { if 1 { return 1; } return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { break; return 0; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { return 1; } }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } return hidden; }")>]
    [<InlineData("module Main; export func Main(): i32 { if true { let hidden = 1; } else { return hidden; } return 0; }")>]
    member _.``invalid ordinary semantics fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``structs and safe view structs execute through native layout``() =
        let source =
            "module Main;\n"
            + "export struct Pair { Left: i32; Right: i32; }\n"
            + "view struct PairView { Left: i32; Right: i32; }\n"
            + "func Sum(value: Pair): i32 { return value.Left + value.Right; }\n"
            + "func SumView(value: PairView): i32 { return value.Left + value.Right; }\n"
            + "export func Main(): i32 {\n"
            + "  let pair = Pair { Right: 22, Left: 19 };\n"
            + "  let pairView = PairView { Left: 1, Right: 0 };\n"
            + "  return Sum(pair) + SumView(pairView);\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("field#", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; struct Pair { Left: i32; Right: i32; } export func Main(): i32 { let p = Pair { Left: 1 }; return 0; }")>]
    [<InlineData("module Main; struct Pair { Left: i32; } export func Main(): i32 { let p = Pair { Left: true }; return 0; }")>]
    [<InlineData("module Main; struct Pair { Left: i32; } export func Main(): i32 { let p = Pair { Left: 1, Other: 2 }; return 0; }")>]
    [<InlineData("module Main; struct Node { Next: Node; } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; struct Pair { Left: i32; Right: i32; } export func Main(): i32 { let p = Pair { Left: 1, Right: 2 }; return match p { Pair { Left } => Left, }; }")>]
    [<InlineData("module Main; struct Pair { Left: i32; } export func Main(): i32 { let p = Pair { Left: 1 }; return match p { Pair { Other: value, .. } => value, }; }")>]
    member _.``invalid product layouts and construction fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``closed sums patterns and guarded match execute natively``() =
        let source =
            "module Main;\n"
            + "enum Color { Red, Green, Blue }\n"
            + "union Maybe { None, Some(i32) }\n"
            + "union Nested { Missing, Present(Maybe) }\n"
            + "struct Cell { Value: Maybe; Active: bool; }\n"
            + "func ColorValue(color: Color): i32 {\n"
            + "  return match color { .Red => 1, .Green => 2, .Blue => 3, };\n"
            + "}\n"
            + "func Value(input: Maybe): i32 {\n"
            + "  return match input {\n"
            + "    .None => 0,\n"
            + "    .Some(value) if value > 40 => value,\n"
            + "    .Some(_) => 1,\n"
            + "  };\n"
            + "}\n"
            + "func Make(): Maybe { return Maybe.Some(42); }\n"
            + "func Direct(): i32 {\n"
            + "  return match Make() { .None => 0, .Some(value) => value, };\n"
            + "}\n"
            + "func NestedValue(input: Nested): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(candidate) if candidate is .Some(value) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func NestedPattern(input: Nested): i32 {\n"
            + "  return match input {\n"
            + "    .Missing => 0,\n"
            + "    .Present(.Some(value)) => value,\n"
            + "    .Present(_) => 0,\n"
            + "  };\n"
            + "}\n"
            + "func Exact(input: Maybe): i32 {\n"
            + "  let exact = input is .Some(42);\n"
            + "  if exact { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Range(input: Maybe): i32 {\n"
            + "  if input is .Some(40..=50) { return 42; }\n"
            + "  return 0;\n"
            + "}\n"
            + "func Unbox(box: Cell): i32 {\n"
            + "  return match box {\n"
            + "    Cell { Value: .Some(value), Active: true } => value,\n"
            + "    Cell { .. } => 0,\n"
            + "  };\n"
            + "}\n"
            + "func UnboxIs(box: Cell): i32 {\n"
            + "  if box is Cell { Value: .Some(value), Active: true } { return value; }\n"
            + "  return 0;\n"
            + "}\n"
            + "export func Main(): i32 {\n"
            + "  let input = Maybe.Some(Direct());\n"
            + "  let nested = Nested.Present(input);\n"
            + "  let box = Cell { Value: input, Active: true };\n"
            + "  if input is .Some(inner) {\n"
            + "    return Value(input) + inner - 42 + ColorValue(Color.Red) - 1 + NestedValue(nested) - 42 + NestedPattern(nested) - 42 + Exact(input) - 42 + Range(input) - 42 + Unbox(box) - 42 + UnboxIs(box) - 42;\n"
            + "  }\n"
            + "  return 0;\n"
            + "}\n"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains("match", Service.emitHir (Path.Combine(root, "buk.toml")) |> Helpers.get)

        let llvm = Service.emitLlvm (Path.Combine(root, "buk.toml")) |> Helpers.get
        Assert.Equal(1, llvm.Split("call %buk_type_", StringSplitOptions.None).Length - 1)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested capture try temporaries and fail expressions preserve control``() =
        let source =
            "module Main; "
            + "union E { Bad } union Result[T,E] { Ok(T), Err(E) } struct S { Flag: bool; } union U { Flag(bool) } "
            + "func Inner(): i32 fails E { fail E.Bad; } "
            + "func Outer(value: i32): i32 fails E { return value; } "
            + "func Nested(): i32 { let result = attempt Outer(Inner() catch { .Bad => 42, }); return match result { .Ok(value) => value, .Err(_) => 0, }; } "
            + "func Make(change count: i32): Result[i32,E] { count = count + 1; return Result[i32,E].Ok(42); } "
            + "func Temporary(change count: i32): i32 fails E { return try Make(change count); } "
            + "func AssignFail(): i32 fails E { var value = 0; value = fail E.Bad; return value; } "
            + "func CatchFail(): i32 { return fail E.Bad catch { .Bad => 1, }; } "
            + "func Composite(): i32 { return (Inner() + 1) catch { .Bad => 1, }; } "
            + "func CatchTry(): i32 { let stored = Result[i32,E].Err(E.Bad); return (try stored) catch { .Bad => 1, }; } "
            + "func AttemptFail(): i32 { let stored = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossCatch(): bool { return (fail E.Bad) catch { .Bad => true, }; } "
            + "func AttemptContext(): i32 { let stored: Result[bool,E] = attempt (fail E.Bad); return match stored { .Ok(_) => 0, .Err(_) => 1, }; } "
            + "func CrossAssign(): i32 fails E { var flag = false; flag = fail E.Bad; return 0; } "
            + "func CatchDiverges(): i32 fails E { return (fail E.Bad) catch { .Bad => fail E.Bad, }; } "
            + "func ProductFail(): S fails E { return S { Flag: fail E.Bad }; } "
            + "func SumFail(): U fails E { return U.Flag(fail E.Bad); } "
            + "func InferredCatch(): i32 { let flag = (fail E.Bad) catch { .Bad => true, }; if flag { return 1; } return 0; } "
            + "func AssignNestedFail(): i32 fails E { var value = 0; value = (fail E.Bad) + 1; return value; } "
            + "func ConditionFail(): i32 fails E { if (fail E.Bad) == 0 { return 0; } return 0; } "
            + "export func Main(): i32 { var count = 0; let temporary = Temporary(change count) catch { .Bad => 0, }; let assigned = attempt AssignFail(); let failure = match assigned { .Ok(_) => 0, .Err(_) => 1, }; let nestedAssigned = attempt AssignNestedFail(); let nestedFailure = match nestedAssigned { .Ok(_) => 0, .Err(_) => 1, }; let condition = attempt ConditionFail(); let conditionFailure = match condition { .Ok(_) => 0, .Err(_) => 1, }; let crossAssigned = attempt CrossAssign(); let crossFailure = match crossAssigned { .Ok(_) => 0, .Err(_) => 1, }; let diverged = attempt CatchDiverges(); let divergedFailure = match diverged { .Ok(_) => 0, .Err(_) => 1, }; let product: Result[S,E] = attempt ProductFail(); let productFailure = match product { .Ok(_) => 0, .Err(_) => 1, }; let sum: Result[U,E] = attempt SumFail(); let sumFailure = match sum { .Ok(_) => 0, .Err(_) => 1, }; var cross = 0; if CrossCatch() { cross = 1; } return Nested() + temporary + count + failure + CatchFail() + Composite() + CatchTry() + AttemptFail() + nestedFailure + conditionFailure + AttemptContext() + crossFailure + divergedFailure + productFailure + sumFailure + InferredCatch() + cross - 57; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``pattern matching does not resurrect a consumed owner``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Consume(take value: Resource) { value.Close(); } func Run(take value: Resource): i32 { Consume(take value); return match true { true => 42, false => 0, }; } export func Main(): i32 { use value = Resource { Value: 1 }; return Run(take value); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(true); return 0; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(); return 0; }")>]
    [<InlineData("module Main; enum Bad { Value(i32) } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; flags enum Access { Read, Write } export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, }; }")>]
    [<InlineData("module Main; enum Color { Red, Blue } export func Main(): i32 { return match Color.Red { .Red => 1, .Red => 2, .Blue => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match true { true => 1, true if false => 2, false => 3, }; }")>]
    [<InlineData("module Main; export func Main(): i32 { return match 1 { 2..2 => 1, _ => 0, }; }")>]
    [<InlineData("module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(1); if value is .Some(inner) { let copy = inner; } return inner; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { Value: i32; } func Keep[T](value: T): T requires T: Marker { return value; } export func Main(): i32 { let cell = Keep[Cell](Cell { Value: 42 }); return cell.Value; }")>]
    [<InlineData("module Main; interface Valued { func Value(input: Self): i32; } struct Cell { func Value(input: Cell): bool { return true; } } conform Cell to Valued; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface HasItem { type Item; } struct Cell { Value: i32; } conform Cell to HasItem; export func Main(): i32 { return 0; }")>]
    [<InlineData("module Main; interface Marker { } struct Cell { Value: i32; } conform Cell to Marker; conform Cell to Marker; export func Main(): i32 { return 0; }")>]
    member _.``invalid sum construction and matches fail closed``(source: string) =
        let root = Helpers.tempSourcePackage source

        Assert.True(
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Result.isError
        )
