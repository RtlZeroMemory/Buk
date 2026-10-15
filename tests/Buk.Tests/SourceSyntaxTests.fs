// What this file is:
// Syntax, package and binding tests. `SourceSyntaxTests` is one xUnit collection in that domain.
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
type SourceSyntaxTests() =

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``range expressions are nonassociative and keep endpoint precedence``() =
        let expression body =
            let tree = Helpers.parse ($"module Main; func Probe(): i32 {{ return {body}; }}")
            tree, tree.Functions.Head.Body.Head

        let halfOpen, halfOpenStatement = expression "1 + 2..8 | 1"
        Assert.Empty halfOpen.Diagnostics

        match halfOpenStatement with
        | ReturnStatement(Some(RangeExpression(BinaryExpression(IntegerExpression _, Add, IntegerExpression _, _),
                                               BinaryExpression(IntegerExpression _, BitOr, IntegerExpression _, _),
                                               false,
                                               _)),
                          _) -> ()
        | value -> failwithf "unexpected half-open range syntax: %A" value

        let inclusive, inclusiveStatement = expression "1..=8"
        Assert.Empty inclusive.Diagnostics

        match inclusiveStatement with
        | ReturnStatement(Some(RangeExpression(IntegerExpression _, IntegerExpression _, true, _)), _) -> ()
        | value -> failwithf "unexpected inclusive range syntax: %A" value

        Assert.Contains((fst (expression "1..2..3")).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN201")
        Assert.Contains((fst (expression "1..2 == 3")).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN200")

        let openStart = Helpers.parse "module Main; func Probe(): i32 { return ..3; }"
        Assert.Contains(openStart.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN019")

        let openEnd = Helpers.parse "module Main; func Probe(): i32 { return 3..; }"
        Assert.Contains(openEnd.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN019")

        let sliced =
            Helpers.parse "module Main; func Probe(values: Span[i32]): Span[i32] { return values[1..3]; }"

        Assert.Empty sliced.Diagnostics

        match sliced.Functions.Head.Body.Head with
        | ReturnStatement(Some(BracketExpression(NameExpression _, [ item ], _)), _) ->
            Assert.Contains(item.Tokens, fun token -> token.Kind = DotDot)
        | value -> failwithf "unexpected slice syntax: %A" value

        let suffix =
            Helpers.parse "module Main; func Probe(values: Span[i32]): Span[i32] { return values[1..]; }"

        Assert.Empty suffix.Diagnostics

        let prefix =
            Helpers.parse "module Main; func Probe(values: Span[i32]): Span[i32] { return values[..2]; }"

        Assert.Empty prefix.Diagnostics

        let identity =
            Helpers.parse "module Main; func Probe(values: Span[i32]): Span[i32] { return values[..]; }"

        Assert.Empty identity.Diagnostics

    // D15, FR1 S6: an empty product nested in an array or repeat literal, an unsafe value
    // body or a field value is inside its own delimiters, so a control header admits it (one
    // grammar-context owner); empty braces at the header's outer level stay the control
    // body (the corpus twin fail/control/empty-product-header-brace.buk).
    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("if [Empty {}][0] == x { }", 1)>]
    [<InlineData("while [Empty {}; 2][1] == x { }", 1)>]
    [<InlineData("for item in [Empty {}, Empty {}] { }", 2)>]
    [<InlineData("if unsafe \"probe\" { Empty {} } == x { }", 1)>]
    [<InlineData("match [Wrap { Inner: Empty {} }][0] { _ => { }, };", 1)>]
    member _.``empty products nested in delimiters parse inside a control header``(statement: string, count: int) =
        let tree = Helpers.parse $"module Main; func Probe(x: Empty) {{ {statement} }}"

        Assert.Empty tree.Diagnostics

        let rec emptyProducts part =
            match part with
            | SyntaxPart.Expression value ->
                let own =
                    match value with
                    | ProductExpression(NameExpression name, [], _) when name.Text = "Empty" -> 1
                    | _ -> 0

                own + (SyntaxParts.expression value |> List.sumBy emptyProducts)
            | SyntaxPart.Statement value -> SyntaxParts.statement value |> List.sumBy emptyProducts

        let statement = Assert.Single tree.Functions.Head.Body
        Assert.Equal(count, emptyProducts (SyntaxPart.Statement statement))

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``negated is and empty else remain explicit in syntax``() =
        let parse body =
            let tree =
                Helpers.parse (
                    $"module Main; union Maybe {{ None, Some(i32) }} func Probe(value: Maybe): i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"
                )

            Assert.Empty tree.Diagnostics

            tree.Functions
            |> List.find (fun function' -> function'.Name |> Option.exists (fun name -> name.Text = "Probe"))

        let withoutElse = parse "if value is not .Some(item) { return 0; } return 42;"

        let withEmptyElse =
            parse "if value is not .Some(item) { return 0; } else { } return 42;"

        let withExplicitTake =
            parse "if value is not .Some(take item) { return 0; } return 42;"

        match withoutElse.Body.Head, withEmptyElse.Body.Head with
        | IfStatement(IsExpression(_, true, _, _), _, _, false, _),
          IfStatement(IsExpression(_, true, _, _), _, _, true, _) -> ()
        | values -> failwithf "unexpected negated-if syntax: %A" values

        match withExplicitTake.Body.Head with
        | IfStatement(IsExpression(_, true, CasePattern(_, _, [ BindingPattern(_, true) ], _), _), _, _, false, _) -> ()
        | value -> failwithf "explicit take was not preserved in pattern syntax: %A" value

        let roundTrip =
            Helpers.parse (Lexer.reconstruct (Helpers.parse "if value is not .Some(take item) { return 0; }").Lexemes)

        Assert.Equal(
            Parser.dump (Helpers.parse "if value is not .Some(take item) { return 0; }"),
            Parser.dump roundTrip
        )

    [<Theory>]
    [<InlineData("Capacity");
      InlineData("Owner.Capacity");
      InlineData("(Capacity + 1) * 2");
      InlineData("Read[usize](Capacity)")>]
    member _.``type extent and token entry share the ordinary expression parser``(expression: string) =
        let prefix = "module Main; func Read(values: [u8; "
        let tree = Helpers.parse (prefix + expression + "]) { return; }")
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

    // A number after a member dot is a positional member, never a float; a float
    // literal elsewhere keeps its fraction. A Unicode escape's brace stays inside
    // interpolation text and does not open a hole.
    [<Theory;
      InlineData("t.0.1", "Identifier Dot Integer Dot Integer");
      InlineData("t.0.1 + 1.5", "Identifier Dot Integer Dot Integer Plus Floating");
      InlineData("t . 12.3", "Identifier Dot Integer Dot Integer");
      InlineData("0.1 + t.2", "Floating Plus Identifier Dot Integer");
      InlineData("$\"\\u{7B}{x}\"",
                 "InterpolationStart InterpolationText InterpolationHoleStart Identifier InterpolationHoleEnd InterpolationEnd");
      InlineData("\"\\u{7B}\"", "String")>]
    member _.``member positions and Unicode escapes keep their token kinds``(text: string, kinds: string) =
        let lexemes, diagnostics = Lexer.lex (Helpers.source text)
        Assert.Empty diagnostics

        let actual =
            lexemes
            |> Array.choose (function
                | Token token when token.Kind <> EndOfFile -> Some(string token.Kind)
                | _ -> None)
            |> String.concat " "

        Assert.Equal(kinds, actual)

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
        | ReturnStatement(Some(GroupedExpression(IntegerExpression _, _)), _),
          ReturnStatement(Some(TupleExpression(values, _)), _) -> Assert.Equal(2, values.Length)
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

            [ $"module Main; struct Value {{ Item: {nestedType depth}; }} export func Main(): i32 {{ return 42; }}"
              $"module Main; export func Main(): i32 {{ return {nestedUnary depth}; }}"
              $"module Main; export func Main(): i32 {{ return {binaryChain depth}; }}"
              $"module Main; export func Main(): i32 {{ return {conjunction}; }}"
              $"module Main; export func Main(): i32 {{ return {disjunction}; }}"
              $"module Main; func Probe(value: i32): i32 {{ return {postfixChain depth}; }} export func Main(): i32 {{ return 42; }}"
              $"module Main; export func Main(): i32 {{ return match (0, 0) {{ {nestedPattern depth} => 42, }}; }}"
              $"module Main; export func Main(): i32 {{ {nestedBlocks depth} return 42; }}" ]

        for source in sources 64 do
            Assert.DoesNotContain((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN188")

        for source in sources 160 do
            Assert.Contains((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN188")

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``name-first parameters fields storage using and typed closures parse``() =
        let source =
            "module Main; struct Pair { Left: i32; Right: i32; } func Add(left: i32, change pair: Pair, take extra: i32, in storage: Allocator, using policy: Discharge[i32], map: (func(value: i32): i32)): i32 { return left; } export func Main(): i32 { return Add(1, Pair { Left: 2, Right: 3 }, 4, |value: i32| value); }"

        let tree = Helpers.parse source
        Assert.Empty tree.Diagnostics

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("take _")>]
    [<InlineData("take 1")>]
    [<InlineData("take .Some(item)")>]
    member _.``take is restricted to binding pattern leaves``(pattern: string) =
        let source =
            $"module Main; union Maybe {{ None, Some(i32) }} func Probe(value: Maybe): i32 {{ if value is .Some({pattern}) {{ return 0; }} return 42; }} export func Main(): i32 {{ return 42; }}"

        Assert.Contains((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN198")

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("return 1 + 2 & 3;")>]
    [<InlineData("return 1 | 2 + 3;")>]
    [<InlineData("return 1 << 2 + 3;")>]
    [<InlineData("return 1 + 2 << 3;")>]
    [<InlineData("return 1 * 2 ^ 3;")>]
    member _.``unparenthesized arithmetic and bitwise families are rejected``(body: string) =
        let source = $"module Main; export func Main(): i32 {{ {body} }}"
        Assert.Contains((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = "SYN199")

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("return (1 + 2) & 3;")>]
    [<InlineData("return 1 | (2 + 3);")>]
    [<InlineData("return (1 + 2) << 3;")>]
    [<InlineData("return 1 << (2 + 3);")>]
    member _.``parenthesized arithmetic and bitwise families parse``(body: string) =
        let tree = Helpers.parse $"module Main; export func Main(): i32 {{ {body} }}"
        Assert.Empty tree.Diagnostics

    [<Theory; Trait("Category", "SourceSyntax")>]
    [<InlineData("module Main; func Add(i32 left): i32 { return left; }", "SYN195")>]
    [<InlineData("module Main; struct Pair { i32 Left; }", "SYN196")>]
    [<InlineData("module Main; type Work = func(i32 value): i32;", "SYN197")>]
    [<InlineData("module Main; func Run(in: Allocator storage): i32 { return 42; }", "SYN007")>]
    member _.``type-first named slots are rejected``(source: string, expected: string) =
        Assert.Contains((Helpers.parse source).Diagnostics, fun diagnostic -> diagnostic.Id = expected)

    // Every let/var head built from these fragments must parse to completion; a
    // malformed head reports at least one diagnostic and a well-formed one none. A
    // refutable tuple element once looped the parser until it ran out of memory.
    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``malformed let patterns always terminate with located diagnostics``() =
        let names = [ "x"; "_" ]

        let fragments =
            names
            @ [ "true"
                "0"
                "-1"
                "'a'"
                "b'a'"
                "1..=3"
                ".Some(v)"
                "Maybe.Some(v)"
                "take a"
                "Point { X: x, .. }"
                "(a, b)"
                "(a, (b, c))"
                ","
                "+"
                "=>"
                "{"
                "}"
                ")"
                "("
                ";"
                "=" ]

        let check (head: string) wellFormed complete =
            let source =
                if complete then
                    $"module Main; export func Main(): i32 {{ {head} = (1, 2); return 42; }}"
                else
                    $"module Main; export func Main(): i32 {{ {head}"

            let tree = Helpers.parse source
            // At most one diagnostic per character of the head, with a floor of 64.
            let bound = max 64 head.Length
            Assert.True(tree.Diagnostics.Length <= bound, $"{head}: {tree.Diagnostics.Length} diagnostics")

            if wellFormed && complete then
                let ids = tree.Diagnostics |> List.map _.Id |> String.concat ","
                Assert.True(tree.Diagnostics.IsEmpty, $"{head}: unexpected {ids}")
            else
                Assert.False(tree.Diagnostics.IsEmpty, $"{head}: no diagnostic")

            for diagnostic in tree.Diagnostics do
                Assert.True(diagnostic.Range.Start <= source.Length, $"{head}: unlocated {diagnostic.Id}")

        for keyword in [ "let"; "var" ] do
            for first in fragments do
                let named value = List.contains value names
                check $"{keyword} {first}" (named first || first = "(a, b)") true
                check $"{keyword} {first}" false false

                for second in fragments do
                    check $"{keyword} ({first}, {second})" (named first && named second) true
                    check $"{keyword} ({first}, {second}" false false
                    // `({first} )` is a complete one-name tuple, not a malformed head.
                    if second <> ")" then
                        check $"{keyword} ({first} {second}" false true

            check (keyword + " " + String.replicate 400 "(") false true
            check (keyword + " (x, " + String.replicate 400 "(") false false
