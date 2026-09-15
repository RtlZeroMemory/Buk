namespace Buk.Tests

open System.IO
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type BooleanTests() =
    [<Fact; Trait("Category", "Native")>]
    member _.``Boolean operators short circuit and preserve successful bindings``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
union Maybe { None, Some(i32) }
func Probe(change calls: i32, value: bool): bool { calls = calls + 1; return value; }
export func Main(): i32
{
    var calls = 0;
    let skippedAnd = false and Probe(change calls, true);
    let skippedOr = true or Probe(change calls, false);
    if skippedAnd or not skippedOr { return 1; }
    if calls != 0 { return 2; }
    let evaluated = true and Probe(change calls, true) and Probe(change calls, true);
    if not evaluated or calls != 2 { return 3; }
    if true or false and false { } else { return 4; }
    let value = Maybe.Some(42);
    if value is .Some(item) and item == 42 { return item; }
    return 5;
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value = Outer.Nested(Maybe.Some(42)); if value is .Nested(inner) and (inner is .Some(item) and item > 0) { return item; } return 1;")>]
    [<InlineData("let value = Maybe.Some(42); if value is .Some(item) and (item > 0 or item < -10) { return item; } return 1;")>]
    [<InlineData("var value = Maybe.Some(42); var result = 0; while value is .Some(item) and item > 0 { result = item; value = Maybe.None; } return result;")>]
    [<InlineData("let value = Maybe.Some(42); return match true { true if value is .Some(item) and item > 0 => item, _ => 1, };")>]
    [<InlineData("let value = Maybe.Some(42); let valid = value is .Some(item) and item == 42; if valid { return 42; } return 1;")>]
    [<InlineData("let skipped = false and panic; if skipped { return 1; } let skippedOr = true or panic; if skippedOr { return 42; } return 2;")>]
    [<InlineData("let skipped = false and Fail() catch { .Bad => true, }; let skippedOr = true or Fail() catch { .Bad => false, }; if not skipped and skippedOr { return 42; } return 1;")>]
    [<InlineData("let taken = true and Fail() catch { .Bad => true, }; if taken { return 42; } return 1;")>]
    member _.``Boolean success scopes and skipped exits execute natively``(body: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; union Maybe {{ None, Some(i32) }} union Outer {{ Nested(Maybe) }} enum E {{ Bad }} func Fail(): bool fails E {{ fail E.Bad; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("if value is .Some(item) or item == 42 { return 42; }")>]
    [<InlineData("if not (value is .Some(item)) { return item; }")>]
    [<InlineData("if value is .Some(item) and item > 0 { } else { return item; }")>]
    [<InlineData("if value is .Some(item) and item > 0 { } return item;")>]
    [<InlineData("if (value is .Some(item) or true) and item == 42 { return item; }")>]
    [<InlineData("let valid = value is .Some(item) and item > 0; return item;")>]
    member _.``Boolean binding proofs do not escape their success scope``(body: string) =
        match
            Helpers.bind
                $"module Main; union Maybe {{ None, Some(i32) }} export func Main(): i32 {{ let value = Maybe.Some(42); {body} return 0; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM015")
        | Ok _ -> failwith "unproven pattern binding escaped its success scope"

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``not owns unary Boolean syntax and inequality remains admitted``() =
        let rejected =
            Helpers.parse "module Main; export func Main(): i32 { if !true { return 0; } return 42; }"

        Assert.Contains(rejected.Diagnostics, fun diagnostic -> diagnostic.Id = "LEX001")

        let accepted =
            Helpers.parse "module Main; export func Main(): i32 { if not false and 1 != 2 { return 42; } return 0; }"

        Assert.Empty accepted.Diagnostics

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects a Boolean operator that loses pattern dominance``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let value = Maybe.Some(42); if value is .Some(item) and item == 42 { return item; } return 0; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirIf(({ Kind = HirBinary(left, HirAnd, right) } as condition), yes, no, origin) ->
                                        changed <- true

                                        HirIf(
                                            { condition with
                                                Kind = HirBinary(left, HirOr, right) },
                                            yes,
                                            no,
                                            origin
                                        )
                                    | statement -> statement) }) }

        match Hir.verify builtins forged with
        | Error _ -> ()
        | Ok _ -> failwith "disjunction authenticated conjunction-only pattern bindings"

        Assert.True(changed)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("false and Consume(take guard)")>]
    [<InlineData("true or Consume(take guard)")>]
    member _.``Boolean joins reject unmatched continuing resource consumption``(expression: string) =
        match
            Helpers.bind
                $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Consume(take value: Resource): bool {{ value.Close(); return true; }} export func Main(): i32 {{ use guard = Resource {{ Value: 1 }}; let ignored = {expression}; return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "conditionally consumed resource crossed a continuing join"

    [<Fact; Trait("Category", "Native")>]
    member _.``Boolean operators observe Copy views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; func Run(in storage: Allocator): i32 fails AllocError { var value = Box[bool].Create(false); let observed = value.Get(); if not observed and (observed or true) { return 42; } return 1; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Async")>]
    member _.``Boolean conditional await reaches verified async plans``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self): bool suspends always [pure, noalloc, no_panic, no_trap]; } func And(waiter: erased Waiter, flag: bool): bool { return flag and await waiter.Wait(); } func Or(waiter: erased Waiter, flag: bool): bool { return flag or await waiter.Wait(); } export func Main(): i32 { return 42; }"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("and")>]
    [<InlineData("or")>]
    member _.``Boolean joins preserve incoming failure disposition``(operation: string) =
        match
            Helpers.bind
                $"module Main; @move_only struct Token {{ Value: i32; }} enum E {{ Bad }} func Consume(take token: Token): bool {{ return true; }} func Run(take token: Token, flag: bool): bool fails E {{ let ignored = flag {operation} Consume(take token); fail E.Bad; }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "conditional Take hid an incoming failure obligation"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData(false, false)>]
    [<InlineData(true, false)>]
    [<InlineData(false, true)>]
    [<InlineData(true, true)>]
    member _.``HIR rejects conditional loss of incoming ownership``(disjunction: bool, fallible: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let declaration =
            if fallible then
                "@move_only struct Resource { Value: i32; } enum E { Bad }"
            else
                "@must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } }"

        let cleanup = if fallible then "" else "value.Close();"
        let failure = if fallible then "fails E" else ""

        let hir =
            Helpers.parse
                $"module Main; {declaration} func Consume(take value: Resource): bool {{ {cleanup} return true; }} func Pick(take value: Resource): bool {failure} {{ return Consume(take value); }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, ({ Kind = HirCall _; Type = resultType } as value), origin) when
                                        resultType = builtins.Bool
                                        ->
                                        changed <- true

                                        let left =
                                            { value with
                                                Kind = HirBooleanConstant disjunction }

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirBinary(left, (if disjunction then HirOr else HirAnd), value) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(changed)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR046", message)
        | Ok _ -> failwith "short-circuit join hid a required owner"
