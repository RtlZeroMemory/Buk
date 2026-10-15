// What this file is:
// Syntax, package and binding tests. `BlockClosureTests` is one xUnit collection in that domain.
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
type BlockClosureTests() =

    [<Theory; InlineData("Wrapped[E]", "", "SEM083"); InlineData("E", "[bool]", "SEM137"); Trait("Category", "Callable")>]
    member _.``generic callback inference preserves failure shape and concrete contracts``
        (failure: string, arguments: string, expected: string)
        =
        let source =
            $"module Main; union Wrapped[E] {{ Error(E) }} func Failing(): i32 fails i32 {{ fail 1; }} func With[E](func action(): i32 fails {failure}): i32 fails {failure} {{ return try action(); }} export func Main(): i32 {{ return With{arguments}(|| try Failing()) catch {{ _ => 42, }}; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = expected)
        | Ok _ -> failwith "generic callback changed the required failure contract"

    [<Fact; Trait("Category", "Callable")>]
    member _.``generic callback failure inference normalizes distinct failures into one set``() =
        // IT1/IT4 replaced the former one-native-type rule: the callback's
        // contract is bool | i32 and the generic E receives that set.
        let source =
            "module Main; func First(): i32 fails i32 { fail 1; } func Second(): i32 fails bool { fail true; } func With[E](func action(): i32 fails E): i32 fails E { return try action(); } export func Main(): i32 { return With(|| { let first = try First(); return try Second(); }) catch { error: i32 => 40, error: bool => 42, }; }"

        match Helpers.bind source with
        | Ok _ -> ()
        | Error diagnostics -> failwithf "expected the callback set to bind, got %A" diagnostics

    [<Theory; InlineData("try Failing()"); InlineData("{ return try Failing(); }"); Trait("Category", "Callable")>]
    member _.``outer catch cannot widen an infallible callback contract``(body: string) =
        let source =
            $"module Main; union E {{ Bad }} func Failing(): i32 fails E {{ fail .Bad; }} func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ return Apply(|| {body}) catch {{ .Bad => 42, }}; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM127")
        | Ok _ -> failwith "outer catch widened an infallible callback"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "Callable")>]
    member _.``HIR independently rejects a capture moved after source retirement``() =
        let source =
            "module Main; func Drop(take value: i32) { return; } export func Main(): i32 { var value = 42; let action: func(): i32 = [copy value] || value; Drop(take value); return action(); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let program = Hir.lower bound
        Hir.verify builtins program |> Helpers.get |> ignore
        let mutable changed = 0

        let bodies =
            program.Bodies
            |> List.map (fun body ->
                match body.Name, body.Statements with
                | "Main", [ value; action; drop; result ] ->
                    changed <- changed + 1

                    { body with
                        Statements = [ value; drop; action; result ] }
                | _ -> body)

        Assert.Equal(1, changed)

        match Hir.verify builtins { program with Bodies = bodies } with
        | Error message -> Assert.Equal("HIR027 use of retired local", message)
        | Ok _ -> failwith "retired capture escaped independent HIR verification"

    [<Theory;
      InlineData("copy ");
      InlineData("");
      InlineData("change ");
      InlineData("take ");
      Trait("Category", "Callable")>]
    member _.``available explicit captures retain ordinary admission``(mode: string) =
        let source =
            $"module Main; func Apply(func take action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var value = 42; return Apply([{mode}value] || value); }}"

        let bound = Helpers.bind source |> Helpers.get

        Hir.lower bound
        |> Hir.verify (Helpers.builtins bound.Module.Context)
        |> Helpers.get
        |> ignore

    [<Theory; InlineData("|| value", false); InlineData("|| 42", true); Trait("Category", "Callable")>]
    member _.``inferred captures observe source availability only when used``(closure: string, admitted: bool) =
        let source =
            $"module Main; func Drop(take value: i32) {{ return; }} func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let value = 42; Drop(take value); return Apply({closure}); }}"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.False(admitted)
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM117")
        | Ok bound ->
            Assert.True(admitted)

            Hir.lower bound
            |> Hir.verify (Helpers.builtins bound.Module.Context)
            |> Helpers.get
            |> ignore

    [<Theory;
      InlineData("copy ");
      InlineData("");
      InlineData("change ");
      InlineData("take ");
      Trait("Category", "Callable")>]
    member _.``explicit capture requires an available source even when unused``(mode: string) =
        let source =
            $"module Main; func Drop(take value: i32) {{ return; }} func Apply(func take action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var value = 42; Drop(take value); return Apply([{mode}value] || 42); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM117")
        | Ok _ -> failwith "retired explicit capture was admitted"

    [<Theory;
      InlineData("func Apply(func action(i32, i32): i32): i32 { return action(1, 42); }",
                 "|value, value| value",
                 "SEM011");
      InlineData("func Apply(func action(take i32, take i32): i32): i32 { return action(1, 42); }",
                 "|take value, take value| value",
                 "SEM011");
      InlineData("func Apply(func action(): i32): i32 { return action(); }", "|unused| 42", "SEM227");
      InlineData("func Apply(func action(i32): i32): i32 { return action(42); }", "|| 42", "SEM227");
      Trait("Category", "Callable")>]
    member _.``closure parameter names and source arity require admission``
        (declarations: string, closure: string, expected: string)
        =
        let source =
            $"module Main; {declarations} export func Main(): i32 {{ return Apply({closure}); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = expected)
        | Ok _ -> failwith "invalid closure parameters were admitted"

    [<Fact; Trait("Category", "Callable")>]
    member _.``typed closure parameters match an expected contract or stay inferred``() =
        for closure in [ "|value: i32| value"; "|value| value" ] do
            let source =
                $"module Main; func Apply(func action(i32): i32): i32 {{ return action(42); }} export func Main(): i32 {{ return Apply({closure}); }}"

            Helpers.bind source |> Helpers.get |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``typed closure parameter conflicts diagnose SEM331``() =
        let source =
            "module Main; func Apply(func action(i32): i32): i32 { return action(42); } export func Main(): i32 { return Apply(|value: bool| 42); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM331")
        | Ok _ -> failwith "conflicting closure parameter type was admitted"

    [<Theory; InlineData("stops"); InlineData("produces"); InlineData("forged"); Trait("Category", "HIR")>]
    member _.``stopping owned expressions retain full HIR authentication``(case: string) =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Make(value: i32): Resource { return Resource { Value: value }; } func Probe(): Resource { return Make(panic); } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let program = Hir.lower bound
        Hir.verify builtins program |> Helpers.get |> ignore
        let mutable changed = 0

        let bodies =
            program.Bodies
            |> List.map (fun body ->
                if body.Name <> "Probe" then
                    body
                else
                    let statements =
                        body.Statements
                        |> List.map (function
                            | HirReturn(_,
                                        { Kind = HirTransfer(false,
                                                             None,
                                                             ({ Kind = HirCall(target, types, failure, [ argument ]) } as value)) },
                                        origin) ->
                                changed <- changed + 1

                                let value =
                                    match case with
                                    | "produces" ->
                                        let argument =
                                            { argument with
                                                Kind = HirInt32Constant 42 }

                                        { value with
                                            Kind = HirCall(target, types, failure, [ argument ]) }
                                    | "forged" -> { value with Type = builtins.I32 }
                                    | _ -> value

                                HirExpressionStatement(value, origin)
                            | other -> other)

                    { body with Statements = statements })

        Assert.Equal(1, changed)

        match Hir.verify builtins { program with Bodies = bodies } with
        | Ok _ -> Assert.Equal("stops", case)
        | Error message ->
            Assert.NotEqual<string>("stops", case)

            if case = "produces" then
                Assert.StartsWith("HIR044", message)
            else
                Assert.Equal("HIR026 invalid call signature", message)

    [<Fact; Trait("Category", "Callable")>]
    member _.``block callbacks honor a pinned empty capture set``() =
        let source =
            "module Main; func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { let value = 42; return Apply([] || { return value; }); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM015")
        | Ok _ -> failwith "pinned empty block callback captured a free binding"

    [<Theory;
      InlineData("func Apply(func take action()) { action(); } func Probe(choose: bool, take owner: Resource) { Apply(|| { if choose { owner.Close(); } }); }",
                 "SEM169");
      InlineData("func With(take owner: Resource, func action(take Resource)) { action(take owner); } func Probe(take owner: Resource) { With(take owner, |take item| { }); }",
                 "SEM170");
      Trait("Category", "Callable")>]
    member _.``block callbacks cannot strand inferred captures or Take parameters``
        (declarations: string, expected: string)
        =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } "
            + declarations
            + " export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = expected)
        | Ok bound ->
            match Hir.verify (Helpers.builtins bound.Module.Context) (Hir.lower bound) with
            | Error message -> Assert.StartsWith(expected, message)
            | Ok _ -> failwith "block callback stranded an owned value"

    [<Theory;
      InlineData("use saved = take action; fail 21;");
      InlineData("if invoke { return try action(); } use saved = take action; fail 21;");
      Trait("Category", "Callable")>]
    member _.``block capture disposition requires invocation on the selected parameter``(dispatch: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Dispatch(invoke: bool, must_drop func take action(): i32 fails i32): i32 fails i32 {{ {dispatch} }} func Work(take owner: Resource): i32 fails i32 {{ return try Dispatch(true, || {{ owner.Close(); return 42; }}); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM174")
        | Ok _ -> failwith "unproved callback invocation supplied a capture disposition"

    [<Fact; Trait("Category", "Callable")>]
    member _.``block capture disposition cannot use another callback parameter``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Dispatch(must_drop func take kept(): i32 fails i32, must_drop func take invoked(): i32 fails i32): i32 fails i32 { use saved = take kept; return try invoked(); } func Work(take owner: Resource): i32 fails i32 { return try Dispatch(|| { owner.Close(); return 42; }, || { return 42; }); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM174")
        | Ok _ -> failwith "another parameter supplied callback invocation evidence"

    [<Theory;
      InlineData("let value = 42;", "SEM030");
      InlineData("return;", "SEM027");
      InlineData("return true;", "SEM019");
      InlineData("break;", "SEM028");
      InlineData("continue;", "SEM029");
      Trait("Category", "Callable")>]
    member _.``block callbacks own result and loop context``(body: string, diagnosticId: string) =
        let source =
            $"module Main; func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ loop {{ return Apply(|| {{ {body} }}); }} }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = diagnosticId)
        | Ok _ -> failwith "invalid callback block was admitted"

    [<Theory; InlineData(""); InlineData("[take owner]"); Trait("Category", "Callable")>]
    member _.``callback construction preserves an enclosing defer owner``(captures: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Observe(owner: Resource) {{ return; }} func Apply(func take action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ use owner = Resource {{ Value: 42 }}; defer {{ Observe(owner); }} return Apply({captures} || {{ owner.Close(); return 42; }}); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM155")
        | Ok _ -> failwith "closure retired an owner required by an enclosing defer"
