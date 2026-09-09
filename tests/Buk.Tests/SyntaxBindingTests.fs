namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type BlockClosureTests() =
    [<Theory; InlineData("Wrapped[E]", "", "SEM083"); InlineData("E", "[bool]", "SEM137"); Trait("Category", "Callable")>]
    member _.``generic callback inference preserves failure shape and concrete contracts``
        (failure: string, arguments: string, expected: string)
        =
        let source =
            $"module Main; union Wrapped[E] {{ Error(E) }} func Failing(): i32 fails i32 {{ fail 1; }} func With[E](func action(): i32 fails {failure}): i32 fails {failure} {{ return action(); }} export func Main(): i32 {{ return With{arguments}(|| Failing()) catch {{ _ => 42, }}; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = expected)
        | Ok _ -> failwith "generic callback changed the required failure contract"

    [<Fact; Trait("Category", "Callable")>]
    member _.``generic callback failure inference requires one native error type``() =
        let source =
            "module Main; func First(): i32 fails i32 { fail 1; } func Second(): i32 fails bool { fail true; } func With[E](func action(): i32 fails E): i32 fails E { return action(); } export func Main(): i32 { return With(|| { First(); return Second(); }) catch { _ => 42, }; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM128")
        | Ok _ -> failwith "ambiguous native failure types were inferred"

    [<Theory; InlineData("Failing()"); InlineData("{ return Failing(); }"); Trait("Category", "Callable")>]
    member _.``outer catch cannot widen an infallible callback contract``(body: string) =
        let source =
            $"module Main; union E {{ Bad }} func Failing(): i32 fails E {{ fail .Bad; }} func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ return Apply(|| {body}) catch {{ .Bad => 42, }}; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM127")
        | Ok _ -> failwith "outer catch widened an infallible callback"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "Callable")>]
    member _.``HIR independently rejects a capture moved after source retirement``() =
        let source =
            "module Main; func Drop(take i32 value) { return; } export func Main(): i32 { var value = 42; let action: func(): i32 = [copy value] || value; Drop(take value); return action(); }"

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
            $"module Main; func Drop(take i32 value) {{ return; }} func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let value = 42; Drop(take value); return Apply({closure}); }}"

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
            $"module Main; func Drop(take i32 value) {{ return; }} func Apply(func take action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var value = 42; Drop(take value); return Apply([{mode}value] || 42); }}"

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

    [<Theory; InlineData("stops"); InlineData("produces"); InlineData("forged"); Trait("Category", "HIR")>]
    member _.``stopping owned expressions retain full HIR authentication``(case: string) =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Make(i32 value): Resource { return Resource { Value: value }; } func Probe(): Resource { return Make(panic); } export func Main(): i32 { return 42; }"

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
      InlineData("func Apply(func take action()) { action(); } func Probe(bool choose, take Resource owner) { Apply(|| { if choose { owner.Close(); } }); }",
                 "SEM169");
      InlineData("func With(take Resource owner, func action(take Resource)) { action(take owner); } func Probe(take Resource owner) { With(take owner, |take item| { }); }",
                 "HIR046");
      Trait("Category", "Callable")>]
    member _.``block callbacks cannot strand inferred captures or Take parameters``
        (declarations: string, expected: string)
        =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } "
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
      InlineData("if invoke { return action(); } use saved = take action; fail 21;");
      Trait("Category", "Callable")>]
    member _.``block capture disposition requires invocation on the selected parameter``(dispatch: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Dispatch(bool invoke, func take action(): i32 fails i32): i32 fails i32 {{ {dispatch} }} func Work(take Resource owner): i32 fails i32 {{ return Dispatch(true, || {{ owner.Close(); return 42; }}); }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM174")
        | Ok _ -> failwith "unproved callback invocation supplied a capture disposition"

    [<Fact; Trait("Category", "Callable")>]
    member _.``block capture disposition cannot use another callback parameter``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Dispatch(func take kept(): i32 fails i32, func take invoked(): i32 fails i32): i32 fails i32 { use saved = take kept; return invoked(); } func Work(take Resource owner): i32 fails i32 { return Dispatch(|| { owner.Close(); return 42; }, || { return 42; }); } export func Main(): i32 { return 42; }"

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
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Observe(Resource owner) {{ return; }} func Apply(func take action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ use owner = Resource {{ Value: 42 }}; defer {{ Observe(owner); }} return Apply({captures} || {{ owner.Close(); return 42; }}); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM155")
        | Ok _ -> failwith "closure retired an owner required by an enclosing defer"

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
            $"module Main; struct Cell {{ i32 Value; }} struct Holder[T] {{ T Value; }} func Use[T](T value, func action(T): i32): i32 {{ return action(value); }} func UsePair[T](T left, T right, func action(T): i32): i32 {{ return action(left); }} func InHolder[T](Holder[T] holder, func action(T): i32): i32 {{ return action(holder.Value); }} func Pick[T,U](T value, U other, func action(T,U): i32): i32 {{ return action(value, other); }} export func Main(): i32 {{ return {expression}; }}"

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
            "module Main; struct Cell { i32 Value; } func Choose[T](func action(T): i32, T value): T { action(value); return value; } func Expected(): Cell { return Choose(|item| item.Value, Cell { Value: 42 }); } export func Main(): i32 { return Expected().Value; }"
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
            $"module Main; struct Cell {{ i32 Value; }} func Many[T](T value, {parameters}, T last): i32 {{ return action31(value); }} export func Main(): i32 {{ return Many(Cell {{ Value: 42 }}, {callbacks}, {last}); }}"

        match Helpers.bind source with
        | Ok _ when not conflict -> ()
        | Error diagnostics when conflict -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM083")
        | other -> failwithf "unexpected repeated callback admission: %A" other

type SourceSyntaxTests() =
    [<Theory>]
    [<InlineData("Capacity");
      InlineData("Owner.Capacity");
      InlineData("(Capacity + 1) * 2");
      InlineData("Read[usize](Capacity)")>]
    member _.``type extent and token entry share the ordinary expression parser``(expression: string) =
        let prefix = "module Main; func Read([u8; "
        let tree = Helpers.parse (prefix + expression + "] values) { return; }")
        Assert.Empty tree.Diagnostics
        let _, extent = tree.Functions.Head.Parameters.Head.Type.FixedArray.Value

        let tokens =
            tree.Lexemes
            |> Array.choose (function
                | Token token when
                    token.Range.Start >= prefix.Length
                    && TextRange.finish token.Range <= prefix.Length + expression.Length
                    ->
                    Some token
                | _ -> None)
            |> Array.toList

        let parsed, actual = Parser.parseExpressionTokens tree.FileId tokens
        Assert.Empty parsed.Diagnostics
        Assert.Equal(extent.Value, actual)

    [<Theory; InlineData(""); InlineData("Capacity Capacity"); InlineData("Capacity +")>]
    member _.``expression token entry rejects missing and trailing syntax``(expression: string) =
        let lexemes, _ = Lexer.lex (Helpers.source expression)

        let tokens =
            lexemes
            |> Array.choose (function
                | Token token -> Some token
                | _ -> None)
            |> Array.toList

        let parsed, _ = Parser.parseExpressionTokens (SourceFileId.create 1) tokens
        Assert.NotEmpty parsed.Diagnostics

    [<Theory;
      InlineData("[copy view] || 42");
      InlineData("[;] || 42");
      InlineData("|view| 42");
      InlineData("|;| 42");
      InlineData("[change] || 42");
      InlineData("|take| 42");
      InlineData("|| { let = 42; return 42; }");
      Trait("Category", "SourceSyntax")>]
    member _.``malformed closure lists advance and recover the next declaration``(closure: string) =
        let tree =
            Helpers.parse ($"module Main; func Bad(): i32 {{ return {closure}; }} func Next(): i32 {{ return 42; }}")

        Assert.InRange(tree.Diagnostics.Length, 1, 12)

        Assert.Contains(
            tree.Functions,
            fun function' -> function'.Name |> Option.exists (fun name -> name.Text = "Next")
        )

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SourceSyntax")>]
    member _.``malformed closure list recovery remains cancellable``(block: bool) =
        let bad = String.replicate 128 "view "
        let badStatements = String.replicate 128 "let = 42; "

        let source =
            if block then
                Helpers.source ($"module Main; func Bad(): i32 {{ return || {{ {badStatements} return 42; }}; }}")
            else
                Helpers.source ($"module Main; func Bad(): i32 {{ return [{bad}] || 42; }}")

        let tree = Parser.parse source
        Assert.InRange(tree.Diagnostics.Length, 1, 256)
        use cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()

        Assert.Throws<OperationCanceledException>(fun () ->
            Parser.parseWithCancellation cancellation.Token source |> ignore)
        |> ignore

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``closure syntax preserves omitted and pinned authority``() =
        let parse closure =
            let tree = Helpers.parse ($"module Main; func Make(): i32 {{ return {closure}; }}")
            Assert.Empty(tree.Diagnostics)

            match tree.Functions.Head.Body.Head with
            | ReturnStatement(Some(ClosureExpression(captures, parameters, _, _)), _) -> captures, parameters
            | other -> failwithf "expected closure syntax, got %A" other

        let inferred, parameters = parse "|value| value"
        Assert.True(inferred.IsNone)
        Assert.True(parameters.Head.Mode.IsNone)
        let empty, changed = parse "[] |change value| value"
        Assert.Equal(Some [], empty)
        Assert.Equal(Some Change, changed.Head.Mode)
        let pinned, taken = parse "[item] |take value| value"
        Assert.Equal(CaptureLook, (Assert.Single pinned.Value).Mode)
        Assert.Equal(Some Take, taken.Head.Mode)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``syntax cancellation propagates without manufacturing diagnostics``() =
        use cancellation = new System.Threading.CancellationTokenSource()
        let source = Helpers.source Helpers.canonical
        let parsed = Parser.parseWithCancellation cancellation.Token source
        Assert.Equal(Parser.dump (Parser.parse source), Parser.dump parsed)
        cancellation.Cancel()

        Assert.Throws<OperationCanceledException>(fun () ->
            Lexer.lexWithCancellation cancellation.Token source |> ignore)
        |> ignore

        Assert.Throws<OperationCanceledException>(fun () ->
            Parser.parseWithCancellation cancellation.Token source |> ignore)
        |> ignore

        let queries = QueryExecutor()
        let key = QueryKey.create<SyntaxTree> "syntax-cancellation"
        use duringQuery = new System.Threading.CancellationTokenSource()

        match
            queries.Evaluate(
                key,
                duringQuery.Token,
                (fun () ->
                    duringQuery.Cancel()
                    Ok(Parser.parseWithCancellation duringQuery.Token source)),
                Parser.dump >> ContentHash.ofString
            )
        with
        | Error QueryError.Cancelled -> ()
        | other -> failwithf "expected cancelled syntax query, got %A" other

        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(1L, queries.Statistics().ExecutedQueries)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``UTF-8 identity lines and lossless trivia are deterministic``() =
        let text =
            "module Main; // hi π\n/* block */ export func Main(): i32 { return 42; }"

        let source = Helpers.source text
        let lexemes, diagnostics = Lexer.lex source
        Assert.Empty diagnostics
        Assert.Equal(text, Lexer.reconstruct lexemes)
        Assert.Equal(ContentHash.value (Text.hash source), ContentHash.value (Text.hash (Helpers.source text)))
        Assert.Equal((2, 1), Text.lineAndColumn (text.IndexOf("/*", StringComparison.Ordinal)) source)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``canonical parse is stable``() =
        let first = Helpers.parse Helpers.canonical
        let second = Helpers.parse Helpers.canonical
        Assert.Empty first.Diagnostics
        Assert.Equal(Parser.dump first, Parser.dump second)
        Assert.Equal(Helpers.canonical, Lexer.reconstruct first.Lexemes)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``grouping remains distinct from structural tuples``() =
        let grouped = Helpers.parse "module Main; export func Main(): i32 { return (42); }"

        let tupled =
            Helpers.parse "module Main; func Pair(): (i32, bool) { return (42, true); }"

        let singleton =
            Helpers.parse "module Main; export func Main(): i32 { return (42,); }"

        Assert.Empty grouped.Diagnostics
        Assert.Empty tupled.Diagnostics
        Assert.Contains(singleton.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN186")

        match grouped.Functions.Head.Body.Head, tupled.Functions.Head.Body.Head with
        | ReturnStatement(Some(IntegerExpression _), _), ReturnStatement(Some(TupleExpression(values, _)), _) ->
            Assert.Equal(2, values.Length)
        | values -> failwithf "unexpected grouped/tuple syntax: %A" values

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``fail binds before postfix-low catch``() =
        let tree =
            Helpers.parse
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad catch { .Bad => 42, }; return 0; } export func Main(): i32 { return 42; }"

        Assert.Empty tree.Diagnostics

        match tree.Functions.Head.Body.Head with
        | ExpressionStatement(CatchExpression(FailExpression _, _, _), _) -> ()
        | statement -> failwith $"unexpected fail/catch syntax: {statement}"

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("module Main export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(: i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42 }")>]
    [<InlineData("module Main; export func Main(): i32 { return 42;")>]
    [<InlineData("module Main; @")>]
    [<InlineData("module Main; struct S { , }")>]
    [<InlineData("module Main; enum E { ; }")>]
    member _.``malformed syntax diagnoses and terminates``(text: string) =
        let tree = Helpers.parse text
        Assert.NotEmpty tree.Diagnostics
        Assert.True(tree.Diagnostics.Length < 32)

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``parser diagnostics own stable identity and range``() =
        let tree = Helpers.parse "module Main export func Main(): i32 { return 42; }"
        let diagnostic = Assert.Single tree.Diagnostics
        Assert.Equal("SYN003", diagnostic.Id)
        Assert.Equal(TextRange.create 12 0, diagnostic.Range)

    [<Fact; Trait("Category", "SourceSyntax"); Trait("Category", "Architecture")>]
    member _.``parser nesting budget covers types unary patterns and blocks``() =
        let nestedType depth =
            String.replicate depth "[" + "i32" + String.replicate depth "; 1]"

        let nestedUnary depth = String.replicate depth "not " + "false"

        let binaryChain depth =
            String.concat " + " (List.replicate (depth + 1) "1")

        let postfixChain depth =
            "value" + String.replicate depth ".Value"

        let nestedPattern depth =
            [ 1..depth ] |> List.fold (fun pattern _ -> $"({pattern}, _)") "value"

        let nestedBlocks depth =
            String.replicate depth "if true { "
            + "return 42; "
            + String.replicate depth "} "

        let sources depth =
            let conjunction = String.concat " and " (List.replicate (depth + 1) "true")
            let disjunction = String.concat " or " (List.replicate (depth + 1) "false")

            [ $"module Main; struct Value {{ {nestedType depth} Item; }} export func Main(): i32 {{ return 42; }}"
              $"module Main; export func Main(): i32 {{ return {nestedUnary depth}; }}"
              $"module Main; export func Main(): i32 {{ return {binaryChain depth}; }}"
              $"module Main; export func Main(): i32 {{ return {conjunction}; }}"
              $"module Main; export func Main(): i32 {{ return {disjunction}; }}"
              $"module Main; func Probe(i32 value): i32 {{ return {postfixChain depth}; }} export func Main(): i32 {{ return 42; }}"
              $"module Main; export func Main(): i32 {{ return match (0, 0) {{ {nestedPattern depth} => 42, }}; }}"
              $"module Main; export func Main(): i32 {{ {nestedBlocks depth} return 42; }}" ]

        for source in sources 64 do
            Assert.DoesNotContain((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN188")

        for source in sources 160 do
            Assert.Contains((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN188")

type ClosureContextTests() =
    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[copy copy]", "copy", true)>]
    [<InlineData("[copy copy, copy]", "copy", false)>]
    [<InlineData("[copy copy]", "Set(change copy)", false)>]
    member _.``Copy capture pins its source choice``(captures: string, body: string, admitted: bool) =
        let source =
            $"module Main; func Set(change i32 value): i32 {{ value = 0; return value; }} export func Main(): i32 {{ var copy = 42; let action: func(): i32 = {captures} || {body}; return action(); }}"

        let result = Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ())

        Assert.Equal(admitted, Result.isOk result)

        if admitted then
            Helpers.codegenReadySource source |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``Copy capture requires generic proof``() =
        let source =
            "module Main; func Snapshot[T](T value): i32 { let action: func(): i32 = [copy value] || 42; return action(); } export func Main(): i32 { return Snapshot(42); }"

        match Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | Ok _ -> failwith "unknown generic type acquired Copy authority"

    [<Fact; Trait("Category", "Callable")>]
    member _.``copy remains an ordinary identifier outside its capture modifier``() =
        Helpers.codegenReadySource
            "module Main; export func Main(): i32 { let copy = 42; let action: func(): i32 = [copy] || copy; return action(); }"
        |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``Copy capture rejects non Copy ownership``() =
        let source =
            "module Main; @move_only struct Token { i32 Value; } export func Main(): i32 { let value = Token { Value: 42 }; let action: func(): i32 = [copy value] || value.Value; return action(); }"

        let result = Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | Ok _ -> failwith "non-Copy snapshot was admitted"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("return 42;")>]
    [<InlineData("fail E.Bad;")>]
    member _.``Change owner restoration permits controlled exits``(exit: string) =
        Helpers.codegenReadySource
            $"module Main; union E {{ Bad }} @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Identity(take Resource value): Resource {{ return take value; }} func Update(change Resource value): i32 fails E {{ value = Identity(take value); {exit} }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``borrowed aggregate observation preserves its owner``() =
        Helpers.codegenReadySource
            "module Main; @move_only struct Token { i32 Value; } union State { Empty, Ready(Token) } func Observe(State state): i32 { let first = match state { .Empty => 0, .Ready(_) => 21, }; return first + match state { .Empty => 0, .Ready(_) => 21, }; } export func Main(): i32 { let state = State.Ready(Token { Value: 21 }); return Observe(state); }"
        |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("Read(take value); return 42;", "HIR027")>]
    [<InlineData("Read(take value); fail E.Bad;", "HIR027")>]
    [<InlineData("value = Panics(take value); return 42;", "MIR032")>]
    member _.``Change owner must be restored on controlled exits``(body: string, expected: string) =
        let source =
            $"module Main; union E {{ Bad }} @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Read(take Resource value): i32 {{ value.Close(); return 42; }} func Panics(take Resource value): Resource {{ value.Close(); panic; }} func Update(change Resource value): i32 fails E {{ {body} }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify builtins)
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady

        match result with
        | Error problem -> Assert.Contains(expected + " borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "Change owner escaped without restoration"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    [<InlineData("holder.State is .Empty", true)>]
    [<InlineData("true", false)>]
    [<InlineData("holder.State is .Ready(_)", false)>]
    [<InlineData("holder.State is .Empty and Fill(change holder)", false)>]
    [<InlineData("Fill(change holder) and holder.State is .Empty", true)>]
    member _.``non Copy field replacement requires current empty case evidence``(condition: string, admitted: bool) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union State {{ Empty, Ready(Resource) }} struct Holder {{ State State; @cleanup func Close(take self) {{ Drop(take self.State); return; }} }} func Noop() {{ return; }} func Drop(take State state) {{ return match state {{ .Empty => Noop(), .Ready(value) => value.Close(), }}; }} func Fill(change Holder holder): bool {{ if holder.State is .Empty {{ holder.State = State.Ready(Resource {{ Value: 42 }}); }} return true; }} func Update(change Holder holder) {{ if {condition} {{ holder.State = State.Empty; }} return; }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        match Hir.verify builtins hir with
        | Ok _ when admitted -> Helpers.codegenReadySource source |> ignore
        | Error problem when not admitted -> Assert.Contains("HIR044 non-Copy field update", problem)
        | result -> failwithf "unexpected empty-case admission: %A" result

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``inferred Take cannot acquire a borrowed alias``(generic: bool) =
        let declaration =
            if generic then
                "func Borrow[T](T value): i32 { let alias = value; let work: func take(): i32 = || Consume(take alias); return work(); }"
            else
                "func Borrow(Token value): i32 { let alias = value; let work: func take(): i32 = || Consume(take alias); return work(); }"

        let source =
            "module Main; @move_only struct Token { i32 Value; } func Consume[T](take T value): i32 { return 42; } "
            + declaration
            + " export func Main(): i32 { let token = Token { Value: 42 }; return Borrow(token); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify builtins)
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady

        match result with
        | Error problem -> Assert.Contains("MIR032 borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "borrowed alias acquired owning capture authority"

    [<Fact; Trait("Category", "Callable")>]
    member _.``pinned Look Copy capture retires only its invocation local``() =
        let source =
            "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 21; let action: func take(): i32 = [value] || Consume(take value); return action() + value; }"

        let program = Helpers.bind source |> Helpers.get
        let main = program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        let capture =
            main.Body.Statements
            |> List.pick (function
                | BoundLocalDeclaration(_, _, { Kind = BoundClosedThunk(_, captures, _, _) }, _) ->
                    Some(snd (Assert.Single captures))
                | _ -> None)

        match capture.Kind with
        | BoundPass(_, Look, false, None, _) -> ()
        | value -> failwithf "pinned Look capture acquired ownership: %A" value

        Helpers.codegenReadySource source |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[resource]", "Consume(take resource)")>]
    [<InlineData("", "ConsumeAfter(PanicBefore(), take resource)")>]
    [<InlineData("[take resource]", "ConsumeAfter(PanicBefore(), take resource)")>]
    member _.``Take capture cannot substitute caller cleanup for body ownership``(captures: string, body: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource value): i32 {{ let result = value.Value; value.Close(); return result; }} func ConsumeAfter(i32 code, take Resource value): i32 {{ value.Close(); return code; }} func PanicBefore(): i32 {{ panic; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; let action: scoped func take(): i32 = {captures} || {body}; return action(); }}"

        let context = Helpers.semanticContext ()

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify (Helpers.builtins context))
            |> Result.map (Pipeline.lower (Helpers.builtins context))
            |> Result.bind Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady

        match result with
        | Error problem ->
            Assert.Contains(
                (if captures = "[resource]" then
                     "HIR027 borrowed non-Copy parameter"
                 else
                     "HIR046 MustDrop owner escapes a Panic edge"),
                problem
            )
        | Ok _ -> failwith "body ownership was supplied by an unrelated caller cleanup"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("var value = 21; let action: func take(): i32 = || Consume(take value); return value;")>]
    [<InlineData("var value = 21; let action: func(): i32 = || Consume(take value); return action();")>]
    [<InlineData("var value = 21; let action: func take(): i32 = [] || Consume(take value); return action();")>]
    [<InlineData("var value = 21; let action: func take(): i32 = || Set(change value) + Consume(take value); return action();")>]
    member _.``principal Take capture preserves retirement and pinned authority``(body: string) =
        let source =
            $"module Main; func Consume(take i32 value): i32 {{ return value; }} func Set(change i32 value): i32 {{ value = 42; return value; }} export func Main(): i32 {{ {body} }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "invalid Take capture authority was admitted"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[take owner]")>]
    [<InlineData("")>]
    member _.``principal Take capture follows admitted whole owner fields``(captures: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} struct Wrapper {{ Resource Value; i32 Tag; @cleanup func Close(take self) {{ self.Value.Close(); return; }} }} func Consume(take Resource value): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ use owner = Wrapper {{ Value: Resource {{ Value: 42 }}, Tag: 7 }}; let actionValue: scoped func take(): i32 = {captures} || Consume(take owner.Value); use action = take actionValue; return action(); }}"

        Helpers.codegenReadySource source |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("", true)>]
    [<InlineData("take ", false)>]
    member _.``principal Copy passing does not infer an owning capture``(mode: string, admitted: bool) =
        let source =
            $"module Main; func Consume(take i32 value): i32 {{ return value; }} export func Main(): i32 {{ let value = 21; let work: func(): i32 = || Consume({mode}value); return work() + value; }}"

        match Helpers.bind source with
        | Ok program when admitted ->
            let closure =
                program.Module.Functions
                |> List.find (fun value -> value.Name.StartsWith("closure_at_"))

            Assert.Equal(Look, (Assert.Single closure.Parameters).Mode)
        | Error diagnostics when not admitted -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM015")
        | result -> failwithf "unexpected Copy capture admission: %A" result

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("Set(change state)", "[change state]")>]
    [<InlineData("Apply(|| Set(change state))", "[change state]")>]
    [<InlineData("Set(change state) + state", "[change state]")>]
    member _.``principal Change capture preserves normalized authority``(body: string, pinned: string) =
        let normalize captures =
            let source =
                $"module Main; func Set(change i32 value): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var state = 0; return Apply({captures} || {body}); }}"

            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let program =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get

            let captureModes =
                program.Module.Functions
                |> List.filter (fun value -> value.Name.StartsWith("closure_at_"))
                |> List.map (fun value -> value.Parameters |> List.map _.Mode)

            Assert.All(captureModes, fun modes -> Assert.Equal(Change, Assert.Single modes))
            Assert.Equal((if body.StartsWith("Apply") then 2 else 1), captureModes.Length)

            if body.StartsWith("Apply") then
                let outer, innerId, innerCaptures =
                    program.Module.Functions
                    |> List.pick (fun value ->
                        if value.Name.StartsWith("closure_at_") then
                            match value.Body.Statements with
                            | [ BoundReturn(_,
                                            { Kind = BoundCall(_,
                                                               _,
                                                               _,
                                                               [ { Kind = BoundPass(_,
                                                                                    _,
                                                                                    _,
                                                                                    _,
                                                                                    { Kind = BoundClosedThunk(innerId,
                                                                                                              captures,
                                                                                                              _,
                                                                                                              _) }) } ]) },
                                            _) ] -> Some(value, innerId, captures)
                            | _ -> None
                        else
                            None)

                match snd (Assert.Single innerCaptures) with
                | { Kind = BoundPass(_, Change, false, None, { Kind = BoundLocal local }) } ->
                    Assert.Equal((Assert.Single outer.Parameters).LocalId, local)
                | value -> failwithf "unexpected nested capture: %A" value

                let inner =
                    program.Module.Functions |> List.find (fun value -> value.FunctionId = innerId)

                Assert.Equal(Change, (Assert.Single inner.Parameters).Mode)

            let hir = program |> Hir.lower |> Hir.verify builtins |> Helpers.get

            let mir =
                hir
                |> Pipeline.lower builtins
                |> Pipeline.instantiate
                |> Result.bind Pipeline.specialize
                |> Result.bind Pipeline.primitive
                |> Result.bind Pipeline.codegenReady
                |> Helpers.get

            Hir.dump hir, Pipeline.dump mir

        let explicit = normalize pinned
        let inferred = normalize ""
        // Nested explicit capture IDs are allocated before the inner body; inferred IDs follow it.
        if not (body.StartsWith("Apply")) then
            Assert.Equal<(string * string)>(explicit, inferred)

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("let", "change ", "", "Set(change state)")>]
    [<InlineData("var", "", "", "Set(change state)")>]
    [<InlineData("var", "change ", "[state]", "Set(change state)")>]
    [<InlineData("var", "change ", "[]", "Set(change state)")>]
    [<InlineData("var", "change ", "[state]", "Apply(|| Set(change state))")>]
    member _.``principal Change capture preserves authority constraints``
        (binding: string, mode: string, captures: string, body: string)
        =
        let source =
            $"module Main; func Set(change i32 value): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ {binding} state = 0; var action: func {mode}(): i32 = {captures} || {body}; return action(); }}"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun value ->
                    value.Id = "SEM119"
                    || value.Id = "SEM015"
                    || value.Id = "SEM122"
                    || value.Id = "SEM227"
            )
        | Ok _ -> failwith "invalid capture authority was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("[] || 42")>]
    [<InlineData("[left] || Apply(|| left)")>]
    [<InlineData("|| left + right")>]
    member _.``explicit and inferred closure sets preserve valid captures``(closure: string) =
        let source =
            $"module Main; func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let left = 20; let right = 22; return Apply({closure}); }}"

        let context = Helpers.semanticContext ()

        Helpers.parse source
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HirVerifier")>]
    [<InlineData("", "", "value")>]
    [<InlineData("change ", "change ", "Set(change value)")>]
    [<InlineData("take ", "take ", "Consume(take value)")>]
    member _.``contextual closure parameter preserves normalized authority``
        (mode: string, explicitMode: string, body: string)
        =
        let source parameterMode =
            $"module Main; func Set(change i32 value): i32 {{ value = 42; return value; }} func Consume(take i32 value): i32 {{ return value; }} func Apply(func action({mode}i32): i32): i32 {{ var input = 42; return action({mode}input); }} export func Main(): i32 {{ return Apply(|{parameterMode}value| {body}); }}"

        let normalized text =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let program =
                Helpers.parse text
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get

            let closure =
                program.Module.Functions
                |> List.find (fun value -> value.Name.StartsWith("closure_at_"))

            let hir = program |> Hir.lower |> Hir.verify builtins |> Helpers.get

            let expected =
                if mode = "change " then Change
                elif mode = "take " then Take
                else Look

            Assert.Equal(expected, (Assert.Single closure.Parameters).Mode)

            let mir =
                hir
                |> Pipeline.lower builtins
                |> Pipeline.instantiate
                |> Result.bind Pipeline.specialize
                |> Result.bind Pipeline.primitive
                |> Result.bind Pipeline.codegenReady
                |> Helpers.get

            Hir.dump hir, Pipeline.dump mir

        Assert.Equal<(string * string)>(normalized (source explicitMode), normalized (source ""))

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("[]", "left", "SEM015")>]
    [<InlineData("[left]", "left + right", "SEM015")>]
    [<InlineData("[left]", "Apply(|| right)", "SEM015")>]
    member _.``explicit closure capture sets reject unlisted free variables``
        (captures: string, body: string, code: string)
        =
        let source =
            $"module Main; func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let left = 20; let right = 22; return Apply({captures} || {body}); }}"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun value -> value.Id = code && value.Message.Contains("explicit capture list")
            )
        | Ok _ -> failwith "an explicit capture set admitted an unlisted free variable"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "change ")>]
    [<InlineData("change ", "take ")>]
    [<InlineData("take ", "change ")>]
    member _.``explicit closure parameter authority still constrains the context``(expected: string, actual: string) =
        let source =
            $"module Main; func Apply(func action({expected}i32): i32): i32 {{ var value = 42; return action({expected}value); }} export func Main(): i32 {{ return Apply(|{actual}value| value); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM227")
        | Ok _ -> failwith "an incompatible explicit closure parameter was admitted"

type PackageTests() =
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``loader source byte policy rejects before UTF-8 admission and preserves cancellation``() =
        let source = "module Main; // π\nexport func Main(): i32 { return 42; }"
        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let sourcePath = Path.Combine(root, "src", "main.buk")
        let size = System.Text.Encoding.UTF8.GetByteCount source

        let load maximum =
            Loader.loadWithPolicy
                System.Threading.CancellationToken.None
                { QueryLimits.defaults with
                    MaxSourceBytes = maximum }
                manifest
                Helpers.target
                "release"
                "test"

        Assert.Equal(source, (load size |> Helpers.get).EntrySource |> Text.content)

        match load (size - 1) with
        | Error [ { Kind = ProjectErrorKind.Capacity capacity } ] ->
            Assert.Equal("source-bytes", capacity.Limit)
            Assert.Equal(int64 size, capacity.Observed)
        | other -> failwithf "expected loader capacity, got %A" other

        File.WriteAllBytes(sourcePath, [| 255uy; 255uy |])

        match load 1 with
        | Error [ { Kind = ProjectErrorKind.Capacity _ } ] -> ()
        | other -> failwithf "expected capacity before UTF-8 validation, got %A" other

        match load 2 with
        | Error [ { Id = "PRJ013" } ] -> ()
        | other -> failwithf "expected invalid UTF-8, got %A" other

        use cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()

        match
            Loader.loadWithPolicy cancellation.Token QueryLimits.defaults "unused.toml" Helpers.target "release" "test"
        with
        | Error [ { Id = "PRJ031"
                    Kind = ProjectErrorKind.Cancelled } ] -> ()
        | other -> failwithf "expected loader cancellation, got %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local dependency graph is canonical and rejects cycles``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-graph-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        let executable = Path.Combine(root, "tool")

        for directory in [ library; executable ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "model.buk"),
            "module Model; export func Value(): i32 { return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"model\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(executable, "src", "main.buk"),
            "module Main; export func Main(): i32 { return 42; }"
        )

        let executableManifest = Path.Combine(executable, "buk.toml")

        File.WriteAllText(
            executableManifest,
            "[package]\nname = \"tool\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\" }\n"
        )

        let snapshot =
            Loader.load executableManifest Helpers.target "release" "test" |> Helpers.get

        let alias, dependency = Assert.Single snapshot.Dependencies
        Assert.Equal("model", alias)
        Assert.Equal("model", dependency.Manifest.Name)

        let totalBytes =
            int ((FileInfo(snapshot.EntryPath)).Length + (FileInfo(dependency.EntryPath)).Length)

        let manifestBytes = int (FileInfo(executableManifest)).Length

        let load limits =
            Loader.loadWithPolicy
                System.Threading.CancellationToken.None
                limits
                executableManifest
                Helpers.target
                "release"
                "test"

        for limits, expected in
            [ { QueryLimits.defaults with
                  MaxPackages = 1 },
              "packages"
              { QueryLimits.defaults with
                  MaxLoadDepth = 1 },
              "load-depth"
              { QueryLimits.defaults with
                  MaxTotalSourceBytes = totalBytes - 1 },
              "total-source-bytes"
              { QueryLimits.defaults with
                  MaxManifestBytes = manifestBytes - 1 },
              "manifest-bytes" ] do
            match load limits with
            | Error [ { Kind = ProjectErrorKind.Capacity capacity } ] -> Assert.Equal(expected, capacity.Limit)
            | other -> failwithf "expected %s capacity, got %A" expected other

        load
            { QueryLimits.defaults with
                MaxPackages = 2
                MaxLoadDepth = 2
                MaxTotalSourceBytes = totalBytes
                MaxManifestBytes = manifestBytes }
        |> Helpers.get
        |> ignore

        File.AppendAllText(executableManifest, "modelagain = { path = \"../model\" }\n")

        let shared =
            load
                { QueryLimits.defaults with
                    MaxPackages = 2
                    MaxTotalSourceBytes = totalBytes }
            |> Helpers.get

        Assert.Equal(2, shared.Dependencies.Length)
        Assert.Same(snd shared.Dependencies[0], snd shared.Dependencies[1])

        File.AppendAllText(Path.Combine(library, "buk.toml"), "[dependencies]\ntool = { path = \"../tool\" }\n")

        match Loader.load executableManifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ016")
        | Ok _ -> failwith "dependency cycle loaded"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``exact package versions and deterministic lock bind the resolved graph``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-lock-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "model")
        let tool = Path.Combine(root, "tool")

        for directory in [ library; tool ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "model.buk"),
            "module Model; export func Value(): i32 { return 42; }"
        )

        File.WriteAllText(Path.Combine(library, "buk.toml"), "[package]\nname = \"model\"\nversion = \"1.2.3\"\n")
        File.WriteAllText(Path.Combine(tool, "src", "main.buk"), "module Main; export func Main(): i32 { return 42; }")
        let manifest = Path.Combine(tool, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"tool\"\nversion = \"2.0.0\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\", version = \"1.2.3\" }\n"
        )

        let snapshot = Loader.load manifest Helpers.target "release" "test" |> Helpers.get
        Assert.Equal("2.0.0", snapshot.Manifest.Version)
        let first = Loader.writeLock snapshot
        let bytes = File.ReadAllBytes first
        Assert.Equal(first, Loader.writeLock snapshot)
        Assert.Equal<byte>(bytes, File.ReadAllBytes first)
        Assert.Empty(Directory.GetFiles(tool, "buk.lock.*.tmp"))
        Assert.True(Loader.verifyLock snapshot |> Result.isOk)

        File.AppendAllText(Path.Combine(library, "src", "model.buk"), "\n")
        let changed = Loader.load manifest Helpers.target "release" "test" |> Helpers.get
        Assert.True(Loader.verifyLock changed |> Result.isError)

        File.WriteAllText(
            manifest,
            "[package]\nname = \"tool\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../model\", version = \"9.0.0\" }\n"
        )

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ022")
        | Ok _ -> failwith "mismatched exact dependency version loaded"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("01.2.3")>]
    [<InlineData("1.02.3")>]
    [<InlineData("1.2.03")>]
    [<InlineData("1.2.3-01")>]
    [<InlineData("1.2")>]
    member _.``package versions reject non-SemVer forms``(version: string) =
        let root = Helpers.tempPackage 0
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"[package]\nname = \"invalid_version\"\nversion = \"{version}\"\nkind = \"executable\"\nentry = \"src/main.buk\"\n"
        )

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | Ok _ -> failwith $"invalid SemVer '{version}' loaded"

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``canonical manifest loads through package owner``() =
        let manifest =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "tests",
                "fixtures",
                "native-spine",
                "basic",
                "buk.toml"
            )

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("native-spine-basic", snapshot.Manifest.Name)
        Assert.Equal("Main", (Parser.parse snapshot.EntrySource).ModulePath |> List.exactlyOne |> _.Text)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``single-source Std Kernel library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Kernel", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        Assert.Equal(
            "Std.Kernel",
            (Parser.parse snapshot.EntrySource).ModulePath
            |> List.map _.Text
            |> String.concat "."
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``manifest selects one exact target source``() =
        let root =
            Helpers.tempManifest
                "[package]\nname = \"platform.library\"\nkind = \"library\"\nroot = \"src\"\n[source.targets.\"x86_64-pc-windows-msvc\"]\npath = \"src/windows.buk\"\n[source.targets.\"x86_64-unknown-linux-gnu\"]\npath = \"src/linux.buk\"\n"

        File.WriteAllText(Path.Combine(root, "src", "windows.buk"), "module Platform.Windows;")
        File.WriteAllText(Path.Combine(root, "src", "linux.buk"), "module Platform.Linux;")
        let manifest = Path.Combine(root, "buk.toml")

        let windowsTarget =
            { Triple = "x86_64-pc-windows-msvc"
              DataLayout = ""
              LinkerKind = "lld-link" }

        let windows = Loader.load manifest windowsTarget "release" "test" |> Helpers.get

        let linuxTarget =
            { Helpers.target with
                Triple = "x86_64-unknown-linux-gnu"
                DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                LinkerKind = "clang" }

        let linux = Loader.load manifest linuxTarget "release" "test" |> Helpers.get
        Assert.EndsWith("windows.buk", windows.EntryPath)
        Assert.EndsWith("linux.buk", linux.EntryPath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``single-source Std Memory library loads through the package owner``() =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Memory", "buk.toml")

        let snapshot =
            Loader.load manifest Helpers.target "release" "test-toolchain" |> Helpers.get

        Assert.Equal("Buk.Std.Memory", snapshot.Manifest.Name)
        Assert.Equal("library", snapshot.Manifest.Kind)
        Assert.True(snapshot.Manifest.Entry.IsNone)

        Assert.Equal(
            "Std.Memory",
            (Parser.parse snapshot.EntrySource).ModulePath
            |> List.map _.Text
            |> String.concat "."
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``library source cardinality fails closed``() =
        let root =
            Helpers.tempManifest "[package]\nname = \"test.library\"\nkind = \"library\"\nroot = \"src\"\n"

        let manifest = Path.Combine(root, "buk.toml")

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ012")
        | Ok _ -> failwith "empty library source root loaded"

        File.WriteAllText(Path.Combine(root, "src", "one.buk"), "module One;")
        File.WriteAllText(Path.Combine(root, "src", "two.buk"), "module Two;")

        match Loader.load manifest Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ015")
        | Ok _ -> failwith "multi-source library bypassed the package graph gate"

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``entry traversal is rejected``() =
        let root = Helpers.tempPackage 42

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"../outside.buk\"\n"
        )

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("path = \"../model\", path = \"../other\"")>]
    [<InlineData("path = \"../model\", version = \"1.0.0\", version = \"1.0.1\"")>]
    member _.``duplicate dependency members are rejected``(members: string) =
        let root =
            Helpers.tempManifest (
                "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { "
                + members
                + " }\n"
            )

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ004")
        | Ok _ -> failwith "duplicate dependency member loaded"

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("name = \"bad\"")>]
    [<InlineData("[package]\nname")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\nextra = \"no\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"library\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nentry = \"src/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"../outside\"\nentry = \"../outside/main.buk\"")>]
    [<InlineData("[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/missing.buk\"")>]
    [<InlineData("[package]\nname = \"../escape\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"")>]
    member _.``manifest failures are typed and bounded``(manifest: string) =
        let root = Helpers.tempManifest manifest

        Assert.True(
            Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test"
            |> Result.isError
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``manifest control characters cannot escape as path exceptions``() =
        let root =
            Helpers.tempManifest
                "[package]\nname = \"bad\"\nkind = \"executable\"\nroot = \"src\u0000\"\nentry = \"src/main.buk\""

        match Loader.load (Path.Combine(root, "buk.toml")) Helpers.target "release" "test" with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | result -> failwithf "expected one typed manifest error, got %A" result

type BindingHirTests() =
    [<Fact; Trait("Category", "Semantics")>]
    member _.``call authority distinguishes disjoint fields``() =
        let context = Helpers.semanticContext ()

        let admitted =
            "module Main; struct Pair { i32 Left; i32 Right; } func ObserveAndChange(i32 observed, change i32 changed) { return; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; ObserveAndChange(pair.Left, change pair.Right); return pair.Left + pair.Right; }"
            |> Helpers.parse
            |> Binding.bindModule context

        Assert.True(Result.isOk admitted)

        let rejected =
            "module Main; struct Pair { i32 Left; i32 Right; } func ChangeAndObserve(change i32 changed, i32 observed) { return; } export func Main(): i32 { var pair = Pair { Left: 1, Right: 41 }; ChangeAndObserve(change pair.Left, pair.Left); return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM125")
        | Ok _ -> failwith "overlapping Change and Look authority was admitted"

    [<Fact;
      Trait("Category", "Semantics");
      HostileTestId("SEM-BUILTIN-LOOKALIKE");
      PrimitiveFamilyEvidence("scalar-types", "ordinary-lookalike-denial", "SEM-BUILTIN-LOOKALIKE");
      PrimitiveFamilyEvidence("storage-types", "ordinary-lookalike-denial", "SEM-BUILTIN-LOOKALIKE")>]
    member _.``every compiler-owned type spelling is reserved``() =
        let covered =
            [ BuiltinTypeIdentity.I32
              BuiltinTypeIdentity.I64
              BuiltinTypeIdentity.U8
              BuiltinTypeIdentity.U16
              BuiltinTypeIdentity.U32
              BuiltinTypeIdentity.USize
              BuiltinTypeIdentity.Bool
              BuiltinTypeIdentity.Unit
              BuiltinTypeIdentity.StringView
              BuiltinTypeIdentity.Allocator
              BuiltinTypeIdentity.AllocError
              BuiltinTypeIdentity.Box
              BuiltinTypeIdentity.View
              BuiltinTypeIdentity.MutView
              BuiltinTypeIdentity.Span
              BuiltinTypeIdentity.MutableSpan
              BuiltinTypeIdentity.List
              BuiltinTypeIdentity.SmallList
              BuiltinTypeIdentity.SmallListIterator
              BuiltinTypeIdentity.OwnedArray
              BuiltinTypeIdentity.Shared
              BuiltinTypeIdentity.Weak
              BuiltinTypeIdentity.Atomic ]

        for identity in covered do
            let name = BuiltinTypeIdentity.name identity

            let result =
                $"module Main; struct {name} {{ i32 Value; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.parse
                |> Binding.bindModule (Helpers.semanticContext ())

            match result with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM041")
            | Ok _ -> failwithf "compiler-owned type '%s' was hijacked by a local declaration" name

    [<Fact; Trait("Category", "Semantics")>]
    member _.``exported body effects are inferred without source annotations``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Main; export func Answer(): i32 { return 42; } export func Main(): i32 { return Answer(); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let answer =
            module'.Functions |> List.find (fun function' -> function'.Name = "Answer")

        Assert.True(answer.Pure)
        Assert.True(answer.NoAlloc)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``mutual recursion publishes effects discovered after the recursive edge``() =
        let module' =
            "module Main; func First(in: Allocator storage): i32 fails AllocError { let value = Second(); let items = List[i32].Create(1); return value; } func Second(in: Allocator storage): i32 fails AllocError { return First(); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        for name in [ "First"; "Second" ] do
            let function' =
                module'.Functions |> List.find (fun candidate -> candidate.Name = name)

            Assert.False(function'.Pure)
            Assert.False(function'.NoAlloc)

    [<Fact; Trait("Category", "Semantics")>]
    member _.``atomic arguments participate in effect summary propagation``() =
        let module' =
            "module Main; func Allocate(in: Allocator storage): i32 fails AllocError { let values = List[i32].Create(1); return 1; } func Wrap(in: Allocator storage): i32 fails AllocError { let value = Atomic[i32].Create(Allocate()); return 0; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let wrapper = module'.Functions |> List.find (_.Name >> (=) "Wrap")
        Assert.False(wrapper.Pure)
        Assert.False(wrapper.NoAlloc)

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``summary propagation handles deep duplicated call graphs without recursive DFS``() =
        let source = System.Text.StringBuilder("module Main; ")
        let depth = 500
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        for index = 0 to depth - 1 do
            source.Append($"func F{index}(): i32 {{ return F{index + 1}() + F{index + 1}(); }} ")
            |> ignore

        source.Append($"func F{depth}(): i32 {{ return 1; }} export func Main(): i32 {{ return F0(); }}")
        |> ignore

        let module' =
            source.ToString() |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let first = module'.Functions |> List.find (_.Name >> (=) "F0")
        Assert.True(first.Pure)
        Assert.True(first.NoAlloc)

        module'
        |> EntryPoint.validateExecutable builtins
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``atomic operands preserve execution access and nested generic facts``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let module' =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pick[T](T ignored, i32 value): i32 { return value; } func Wrap[T](T value): T { let atomic = Atomic[i32].Create(Pick[T](value, 1)); return value; } func Suspend(erased Waiter waiter): i32 { let atomic = Atomic[i32].Create(await waiter.Wait()); return 0; } export func Main(): i32 { return Wrap[i32](42); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let suspend = module'.Functions |> List.find (_.Name >> (=) "Suspend")
        Assert.Equal(Suspending, suspend.ActualExecution)

        let wrapTemplate =
            module'.FunctionTemplates |> List.find (_.Function.Name >> (=) "Wrap")

        let pickTemplate =
            module'.FunctionTemplates |> List.find (_.Function.Name >> (=) "Pick")

        let wrap =
            module'.FunctionApplications
            |> List.find (fun application -> application.TemplateFunctionId = wrapTemplate.Function.FunctionId)

        Assert.Contains(
            module'.FunctionApplications,
            fun application ->
                application.TemplateFunctionId = pickTemplate.Function.FunctionId
                && application.Arguments = wrap.Arguments
        )

        Assert.NotEqual(AccessSummary.independent, wrapTemplate.Function.AccessSummary)

        module'
        |> EntryPoint.validateExecutable builtins
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Fact; Trait("Category", "Semantics"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``await-for bodies participate in inferred effect ceilings``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            "module Main; union Option[T] { None, Some(T) } func Allocate(in: Allocator storage): i32 fails AllocError { let items = List[i32].Create(1); return 0; } func Work(in: Allocator storage): i32 fails AllocError { let values: [i32; 1] = [42]; await for value in values { let item = Allocate(); } return 0; } export func Main(): i32 { return 42; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get

        let module' = program.Module
        let work = module'.Functions |> List.find (_.Name >> (=) "Work")
        Assert.False(work.Pure)
        Assert.False(work.NoAlloc)

        program
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Fact; Trait("Category", "HIR")>]
    member _.``binding selects Main and HIR is autonomous``() =
        let context = Helpers.semanticContext ()
        let bound = Helpers.bind Helpers.canonical |> Helpers.get

        match bound.Main.Value.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] -> ()
        | statements -> failwithf "unexpected bound body %A" statements

        Assert.Equal(Helpers.i32 context, bound.Main.Value.ResultType)
        let hir = bound |> Hir.lower |> Hir.verify (Helpers.builtins context) |> Helpers.get
        Assert.Contains("return const.i32 42", Hir.dump hir)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR authenticates consuming defer obligations``() =
        let bound =
            Helpers.bind
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Work(take Resource owner): i32 { defer { owner.Close(); } return owner.Value; } export func Main(): i32 { return Work(Resource { Value: 42 }); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore

        let duplicateCleanup, _ = SemanticContext.addCleanup bound.Module.Context

        for duplicate in [ false; true ] do
            let forged =
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirDefer(_, target, captures, origin) as statement ->
                                            if duplicate then
                                                [ statement; HirDefer(duplicateCleanup, target, captures, origin) ]
                                            else
                                                []
                                        | statement -> [ statement ]) }) }

            match Hir.verify builtins forged with
            | Error message -> Assert.Contains((if duplicate then "HIR044" else "HIR046"), message)
            | Ok _ -> failwith "unauthenticated consuming defer obligation was admitted"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged defer action shape``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { var value = 0; defer { value = 1; } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, _, captures, origin) ->
                                        HirDefer(cleanupId, FunctionId.create 999, captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

        let forgedBinary =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(cleanupId, target, captures @ captures, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedBinary |> Result.isError)

        let forgedUnknownLocal =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (_, mode, typeId, cleanup) ->
                                                LocalId.create 999, mode, typeId, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedUnknownLocal |> Result.isError)

        let forgedCaptureModeAndType =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirDefer(cleanupId, target, captures, origin) ->
                                        HirDefer(
                                            cleanupId,
                                            target,
                                            captures
                                            |> List.map (fun (local, _, _, cleanup) ->
                                                local, Take, builtins.Bool, cleanup),
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedCaptureModeAndType |> Result.isError)

        let liveHir =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let main =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId = liveHir.MainFunctionId.Value)

        let sourceLocal =
            main.Statements
            |> List.choose (function
                | HirLocalDeclaration(local, false, { Kind = HirInt32Constant 1 }, _) -> Some local
                | _ -> None)
            |> List.exactlyOne

        let consume =
            liveHir.Bodies
            |> List.find (fun body -> body.FunctionId <> liveHir.MainFunctionId.Value)

        let forgedRetirement =
            { liveHir with
                Bodies =
                    liveHir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> liveHir.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, _, origin) ->
                                            HirReturn(
                                                local,
                                                { Kind =
                                                    HirCall(
                                                        consume.FunctionId,
                                                        None,
                                                        None,
                                                        [ { Kind =
                                                              HirPass(
                                                                  0,
                                                                  Take,
                                                                  true,
                                                                  None,
                                                                  { Kind = HirLocal sourceLocal
                                                                    Type = builtins.I32
                                                                    Origin = origin }
                                                              )
                                                            Type = builtins.I32
                                                            Origin = origin } ]
                                                    )
                                                  Type = builtins.I32
                                                  Origin = origin },
                                                origin
                                            )
                                        | statement -> statement) }) }

        Assert.True(Hir.verify builtins forgedRetirement |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR and MIR reject transfer outside return or aggregate storage``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Make(): R { use value = R { Value: 1 }; return take value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let transfer =
            hir.Bodies
            |> List.collect _.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirTransfer _ } as value), _) -> Some value
                | _ -> None)

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if
                            body.Statements
                            |> List.exists (function
                                | HirReturn(_, { Kind = HirTransfer _ }, _) -> true
                                | _ -> false)
                        then
                            { body with
                                Statements = HirExpressionStatement(transfer, transfer.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR048 invalid storage transfer placement", Hir.verify builtins forgedHir)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = body.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind =
                                                            MirTransfer(
                                                                false,
                                                                None,
                                                                { Kind = MirUnitConstant
                                                                  Type = builtins.Unit }
                                                            )
                                                          Type = builtins.Unit }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic with
        | Error "MIR056 invalid storage transfer placement phase=SemanticGeneric retirements=[]" -> ()
        | result -> failwithf "expected invalid storage transfer rejection, got %A" result

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("module Main; func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(x): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(Allocator storage): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(in: Allocator first, in: Allocator second): i32 { return 42; }")>]
    [<InlineData("module Main; export func Main(): nope { return 42; }")>]
    [<InlineData("module Main;")>]
    member _.``invalid entry contracts fail closed``(text: string) =
        Assert.True(Helpers.bind text |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``duplicate Main is rejected at entry policy``() =
        let result =
            let context = Helpers.semanticContext ()

            Helpers.parse "module Main; export func Main(): i32 { return 1; } export func Main(): i32 { return 2; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))

        Assert.True(Result.isError result)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects invalid types and calls``() =
        let context = Helpers.semanticContext ()
        let valid = Helpers.verifiedHir 1 |> Hir.value
        let body = valid.Bodies |> List.exactlyOne

        let invalidType =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      ResultType = TypeId.create 0 } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidType |> Result.isError)

        let badCall: HirExpression =
            { Kind = HirCall(FunctionId.create 999, None, None, [])
              Type = Helpers.i32 context
              Origin = TextRange.create 0 1 }

        let invalidCall =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      Statements = [ HirReturn(LocalId.create 999, badCall, TextRange.create 0 1) ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidCall |> Result.isError)

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let invalidRelationRoot =
            { valid with
                Bodies =
                    [ { body with
                          Relations = invalidRelations } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidRelationRoot |> Result.isError)

        let invalidMainParameter =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                valid.Types
                [ { body with
                      Parameters =
                          [ { LocalId = LocalId.create 999
                              Role = Ordinary
                              Mode = Look
                              Type = (Helpers.builtins context).Allocator
                              Origin = TextRange.create 0 1 } ] } ]

        Assert.True(Hir.verify (Helpers.builtins context) invalidMainParameter |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let recursiveType: HirTypeDefinition =
            { TypeId = recursiveTypeId
              Name = "Recursive"
              Kind = HirStruct
              Representation = None
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Self"
                    Type = recursiveTypeId } ]
              Cases = [] }

        let invalidRecursive =
            Hir.createUnchecked valid.Context valid.ModuleName valid.MainFunctionId.Value [ recursiveType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidRecursive |> Result.isError)

        let builtinType =
            { recursiveType with
                TypeId = (Helpers.builtins context).Allocator
                Fields = [] }

        let invalidBuiltin =
            Hir.createUnchecked valid.Context valid.ModuleName valid.MainFunctionId.Value [ builtinType ] valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidBuiltin |> Result.isError)

        let opaqueWithCase =
            { recursiveType with
                Kind = HirOpaque(Helpers.i32 context)
                Fields =
                    [ { FieldId = FieldId.create 998
                        Name = "Value"
                        Type = Helpers.i32 context } ]
                Cases =
                    [ { CaseId = CaseId.create 999
                        Name = "Forged"
                        Fields = [] } ] }

        let invalidOpaque =
            Hir.createUnchecked
                valid.Context
                valid.ModuleName
                valid.MainFunctionId.Value
                [ opaqueWithCase ]
                valid.Bodies

        Assert.True(Hir.verify (Helpers.builtins context) invalidOpaque |> Result.isError)

        let allocatorProgram =
            Helpers.parse "module Main; export func Main(in: Allocator storage): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let allocatorBody = allocatorProgram.Bodies |> List.exactlyOne
        let allocatorParameter = allocatorBody.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorProgram with
                Bodies =
                    [ { allocatorBody with
                          Statements =
                              HirLocalDeclaration(
                                  LocalId.create 998,
                                  false,
                                  { Kind = HirLocal allocatorParameter.LocalId
                                    Type = (Helpers.builtins context).Allocator
                                    Origin = TextRange.create 0 1 },
                                  TextRange.create 0 1
                              )
                              :: allocatorBody.Statements } ] }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorProgram =
            Helpers.parse
                "module Main; func Inspect(in: Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(in: storage); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let inspectBody =
            transportedAllocatorProgram.Bodies
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorProgram.MainFunctionId.Value)

        let replaceInspect replacement =
            { transportedAllocatorProgram with
                Bodies =
                    transportedAllocatorProgram.Bodies
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectBody.FunctionId then
                            replacement
                        else
                            candidate) }

        let invalidAllocatorParameter =
            replaceInspect
                { inspectBody with
                    Parameters =
                        inspectBody.Parameters
                        |> List.map (fun parameter ->
                            { parameter with
                                Role = UsingCapability }) }

        Assert.True(
            Hir.verify (Helpers.builtins context) invalidAllocatorParameter
            |> Result.isError
        )

        let invalidAllocatorFailure =
            replaceInspect
                { inspectBody with
                    FailureType = Some((Helpers.builtins context).Allocator) }

        Assert.True(Hir.verify (Helpers.builtins context) invalidAllocatorFailure |> Result.isError)

        let applicationContext = Helpers.semanticContext ()

        let applicationProgram =
            Helpers.parse
                "module Main; func Entry[T](): i32 { return 42; } export func Main(): i32 { return Entry[i32](); }"
            |> Binding.bindModule applicationContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins applicationContext))
            |> Helpers.get
            |> Hir.lower

        let application = applicationProgram.FunctionApplications |> List.exactlyOne

        let invalidApplicationMain =
            { applicationProgram with
                MainFunctionId = Some application.FunctionId }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationMain
            |> Result.isError
        )

        let invalidApplicationArity =
            { applicationProgram with
                FunctionApplications = [ { application with Arguments = [] } ] }

        Assert.True(
            Hir.verify (Helpers.builtins applicationContext) invalidApplicationArity
            |> Result.isError
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Box patterns and infers composite ownership``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.parse
                "module Main; func Inspect(take Box[i32] box): i32 { return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let inspect =
            valid.Bodies
            |> List.find (fun body -> body.FunctionId <> valid.MainFunctionId.Value)

        let parameter = inspect.Parameters |> List.exactlyOne
        let origin = TextRange.create 0 1

        let subject: HirExpression =
            { Kind = HirLocal parameter.LocalId
              Type = parameter.Type
              Origin = origin }

        let value: HirExpression =
            { Kind = HirInt32Constant 42
              Type = builtins.I32
              Origin = origin }

        let matched: HirExpression =
            { Kind =
                HirMatch(
                    subject,
                    LocalId.create 998,
                    [ { Pattern = HirWildcard
                        Condition = None
                        Value = value
                        Origin = origin } ],
                    LocalId.create 997
                )
              Type = builtins.I32
              Origin = origin }

        let forgedSubject =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = [ HirReturn(LocalId.create 995, matched, origin) ] }
                        else
                            body) }

        Assert.True(Hir.verify builtins forgedSubject |> Result.isError)

        let duplicate = LocalId.create 996

        let forgedAlias =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                Statements = HirLocalDeclaration(duplicate, false, subject, origin) :: body.Statements }
                        else
                            body) }

        match Hir.verify builtins forgedAlias with
        | Error message -> Assert.Equal("HIR043 Box owner requires fresh provenance", message)
        | Ok _ -> failwith "forged Box alias reached MIR"

        let allocationContext = Helpers.semanticContext ()
        let allocationBuiltins = Helpers.builtins allocationContext

        let allocation =
            Helpers.parse
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Binding.bindModule allocationContext
            |> Result.bind (EntryPoint.validateExecutable allocationBuiltins)
            |> Helpers.get
            |> Hir.lower

        let mutableBoxBody, mutableBoxLocal, initializer, declarationOrigin =
            allocation.Bodies
            |> List.pick (fun body ->
                body.Statements
                |> List.tryPick (function
                    | HirLocalDeclaration(local, true, value, declarationOrigin) when
                        value.Type <> allocationBuiltins.I32
                        ->
                        Some(body, local, value, declarationOrigin)
                    | _ -> None))

        let forgedOverwrite =
            { allocation with
                Bodies =
                    allocation.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = mutableBoxBody.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (fun statement ->
                                        match statement with
                                        | HirLocalDeclaration(local, _, _, _) when local = mutableBoxLocal ->
                                            [ statement
                                              HirAssignment(mutableBoxLocal, initializer, declarationOrigin) ]
                                        | _ -> [ statement ]) }
                        else
                            body) }

        match Hir.verify allocationBuiltins forgedOverwrite with
        | Error message -> Assert.Equal("HIR043 Box assignment requires owner replacement", message)
        | Ok _ -> failwith "forged Box overwrite reached MIR"

        let forgedFailure =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = inspect.FunctionId then
                            { body with
                                FailureType = Some parameter.Type }
                        else
                            body) }

        match Hir.verify builtins forgedFailure with
        | Error message -> Assert.Equal("HIR007 invalid body", message)
        | Ok _ -> failwith "forged Box failure type reached MIR"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authoritySource =
            "module Main; interface Owner { func Observe(Self value, take Box[i32] box): i32; } struct Cell { i32 Id; } conform Cell to Owner { func Observe(Cell value, take Box[i32] box): i32 { return 42; } } func Use[T](T value, take Box[i32] box): i32 requires T: Owner { return T.Observe(value, take box); } func Run(in: Allocator storage): i32 fails AllocError { let cell = Cell { Id: 1 }; let box = Box[i32].Create(42); return Use[Cell](cell, take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let authorityHir =
            Helpers.parse authoritySource
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower

        let forgedAuthority =
            { authorityHir with
                Interfaces =
                    authorityHir.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        ParameterModes =
                                            method'.ParameterModes
                                            |> List.map (function
                                                | Take -> Look
                                                | mode -> mode) }) }) }

        Assert.True(Hir.verify authorityBuiltins forgedAuthority |> Result.isError)

        let boxType = parameter.Type

        let holder: HirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = HirStruct
              Representation = None
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = [] }

        Assert.True(
            Hir.verify
                builtins
                { valid with
                    Types = valid.Types @ [ holder ] }
            |> Result.isOk
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects forged Change authority``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirLocalDeclaration(local, true, value, origin) ->
                                            HirLocalDeclaration(local, false, value, origin)
                                        | statement -> statement) }) }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier rejects a captured failure call outside its boundary``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, { Kind = HirCatch(call, _, _, _) }, origin) ->
                                            HirReturn(local, call, origin)
                                        | statement -> statement) }) }

        match Hir.verify (Helpers.builtins context) forged with
        | Error message -> Assert.Equal("HIR035 captured failure edge escaped its boundary", message)
        | Ok _ -> failwith "forged captured failure reached MIR"

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates nominal Result control``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.bindKernelFixture
                context
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): i32 fails E { fail E.Bad; } func G(): Result[i32,E] { return attempt F(); } export func Main(): i32 { return match G() { .Ok(value) => value, .Err(_) => 42, }; }"
            |> Helpers.get
            |> Hir.lower

        let forged =
            { valid with
                AuthenticatedTypes = valid.AuthenticatedTypes |> Map.remove ResultType }

        Assert.True(Hir.verify (Helpers.builtins context) forged |> Result.isError)

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR verifier authenticates Take and retirement``() =
        let context = Helpers.semanticContext ()

        let valid =
            Helpers.parse
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let main =
            valid.Bodies
            |> List.find (fun body -> body.FunctionId = valid.MainFunctionId.Value)

        let retiredLocal =
            main.Statements
            |> List.pick (function
                | HirLocalDeclaration(local, _, _, _) -> Some local
                | _ -> None)

        let useAfterTake =
            { valid with
                Bodies =
                    valid.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> valid.MainFunctionId.Value then
                            body
                        else
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirReturn _ as returned ->
                                            [ HirExpressionStatement(
                                                  { Kind = HirLocal retiredLocal
                                                    Type = Helpers.i32 context
                                                    Origin = TextRange.create 0 1 },
                                                  TextRange.create 0 1
                                              )
                                              returned ]
                                        | statement -> [ statement ]) }) }

        Assert.True(Hir.verify (Helpers.builtins context) useAfterTake |> Result.isError)

        let generic =
            Helpers.parse
                "module Main; func Consume[T](take T value): T { return value; } func Forward[T](T value): T { return Consume[T](take value); } export func Main(): i32 { return Forward[i32](42); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let implicitNonCopy =
            { generic with
                FunctionTemplates =
                    generic.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                { template.Body with
                                    Statements =
                                        template.Body.Statements
                                        |> List.map (function
                                            | HirReturn(local,
                                                        ({ Kind = HirCall(target, failureType, failure, arguments) } as call),
                                                        origin) ->
                                                HirReturn(
                                                    local,
                                                    { call with
                                                        Kind =
                                                            HirCall(
                                                                target,
                                                                failureType,
                                                                failure,
                                                                arguments
                                                                |> List.map (fun argument ->
                                                                    match argument.Kind with
                                                                    | HirPass(index, Take, true, disarm, passed) ->
                                                                        { argument with
                                                                            Kind =
                                                                                HirPass(
                                                                                    index,
                                                                                    Take,
                                                                                    false,
                                                                                    disarm,
                                                                                    passed
                                                                                ) }
                                                                    | _ -> argument)
                                                            ) },
                                                    origin
                                                )
                                            | statement -> statement) } }) }

        Assert.True(Hir.verify (Helpers.builtins context) implicitNonCopy |> Result.isError)
