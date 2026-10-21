namespace Buk.Tests

open Buk.Base
open Buk.Semantics
open Buk.Compiler
open System.IO
open Xunit

[<Trait("Slice", "semantics")>]
type ExpressionInferenceTests() =
    let verify source =
        let bound = Helpers.bind source |> Helpers.get

        Hir.lower bound
        |> Hir.verify (Helpers.builtins bound.Module.Context)
        |> Helpers.get
        |> ignore

        bound

    let reject source =
        Assert.Empty((Helpers.parse source).Diagnostics)

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "expression without a principal local contract was admitted"

    [<Theory; Trait("Category", "Inference"); Trait("Category", "Constants")>]
    [<InlineData("func Run[T,R](input: T, func step(T): R): R { return step(input); }",
                 "let count: usize = 3; let result = Run(count, |Count| [1; Count]);")>]
    [<InlineData("", "let count: usize = 3; let result = match count { Count => [1; Count], };")>]
    [<InlineData("func Run[T,R](input: T, func step(T): R): R { return step(input); }",
                 "let count: usize = 3; let result = Run(count, |item| { let Count: usize = item; return [1; Count]; });")>]
    member _.``inline repeat discovery preserves equal typed runtime const shadows``
        (declarations: string, body: string)
        =
        let source =
            $"module Main; const Count: usize = 3; {declarations} export func Main(): i32 {{ {body} return 42; }}"

        Assert.Empty((Helpers.parse source).Diagnostics)

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun problem -> problem.Id = "SEM322")
        | Ok _ -> failwith "runtime repeat extent captured an outer same-typed constant"

    [<Theory; Trait("Category", "Inference"); Trait("Category", "Constants")>]
    [<InlineData("let values: [i64; Count] = Fresh(); return values;", "[i64; 1]")>]
    [<InlineData("return Fresh[[i64; Count]]();", "[i64; 1]")>]
    [<InlineData("return Boxed[[i64; Count]] { Value: Fresh() };", "Boxed[[i64; 1]]")>]
    member _.``fresh callback constants qualify every declaration query``(body: string, expected: string) =
        let source =
            $"module Main; const Count: usize = 3; struct Boxed[T] {{ Value: T; }} func Fresh[T](): T {{ panic; }} func Make[T](func make(): T): T {{ return make(); }} export func Main(): i32 {{ let result = Make(|| {{ const Count: usize = 1; {body} }}); let expected: {expected} = result; return 42; }}"

        verify source |> ignore

    [<Theory; Trait("Category", "Inference"); Trait("Category", "Constants")>]
    [<InlineData("func Use[T](value: T): i32 { return 42; }", "return Use([]);", "SEM213")>]
    [<InlineData("func Use[T](value: [T; 2]): i32 { return 42; }", "return Use[i32]([1; 3]);", "SEM216")>]
    [<InlineData("func Use[T](value: [T; 2]): i32 { return 42; }", "return Use[i32]([1, 2, 3]);", "SEM391")>]
    [<InlineData("@move_only struct Owned { Value: i32; } func Use[T](value: [T; 0]): i32 { return 42; }",
                 "let value = Owned { Value: 42 }; return Use([take value; 0]);",
                 "SEM217")>]
    member _.``inline array discovery keeps ordinary construction boundaries``
        (declarations: string, body: string, expected: string)
        =
        let source = $"module Main; {declarations} export func Main(): i32 {{ {body} }}"
        Assert.Empty((Helpers.parse source).Diagnostics)

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun problem -> problem.Id = expected)
        | Ok _ -> failwith "invalid inline construction was admitted"

    [<Theory; Trait("Category", "Inference")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``default conflicts locate actual integer default origins``(nested: bool) =
        let call =
            if nested then
                "Pair(Same(7, 8), Pick(0, |item| byte, 0))"
            else
                "Pick(0, |item| byte, 0)"

        let source =
            $"module Main; func Same[T](left: T, right: T): T requires T: Copy {{ return right; }} func Pair[A,B](left: A, right: B): i32 {{ return 42; }} func Pick[T](value: T, func step(T): T, seed: T): T {{ return step(value); }} export func Main(): i32 {{ let byte: u8 = 1; let result = {call}; return 42; }}"

        match Helpers.bind source with
        | Error diagnostics ->
            let problem = diagnostics |> List.find (fun problem -> problem.Id = "SEM083")

            let defaults =
                problem.Related
                |> List.filter (fun related -> related.Label.Contains("defaulted to i32"))

            Assert.Equal(2, defaults.Length)

            let expected =
                [ source.IndexOf("Pick(0", System.StringComparison.Ordinal) + "Pick(".Length
                  source.IndexOf(", 0)", System.StringComparison.Ordinal) + 2 ]

            Assert.Equal<int list>(expected, defaults |> List.map _.Span.Start |> List.sort)
            Assert.Equal(defaults.Length, defaults |> List.map _.Span |> List.distinct |> List.length)

            for related in defaults do
                Assert.Equal("0", source.Substring(related.Span.Start, related.Span.Length))
        | Ok _ -> failwith "simultaneous default conflict was admitted"

    [<Fact; Trait("Category", "Inference")>]
    member _.``fixed conflicts never invent integer defaults from i32 values``() =
        let source =
            "module Main; func Same[T](left: T, right: T): T requires T: Copy { return right; } export func Main(): i32 { let big: i64 = 1; let small: i32 = 1; let result = Same(big, small); return 42; }"

        match Helpers.bind source with
        | Error diagnostics ->
            let problem = diagnostics |> List.find (fun problem -> problem.Id = "SEM019")
            Assert.Equal("Same(big, small)", source.Substring(problem.Range.Value.Start, problem.Range.Value.Length))
            Assert.Contains("i64", problem.Message)
            Assert.Contains("i32", problem.Message)

            for problem in diagnostics do
                Assert.DoesNotContain(problem.Related, fun related -> related.Label.Contains("defaulted to i32"))
        | Ok _ -> failwith "fixed value was retyped"

    [<Fact; Trait("Category", "Inference")>]
    member _.``bind only array conflicts retain actual default origins``() =
        let source =
            "module Main; func Pick[T](values: [T; 3], seed: T): T requires T: Copy { return seed; } export func Main(): i32 { let work: func(i64): i64 = |value| value; let result = Pick([work(1), 2, 3], 40); return 42; }"

        Assert.Empty((Helpers.parse source).Diagnostics)

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.True(diagnostics |> List.exists (fun problem -> problem.Id = "SEM019"), sprintf "%A" diagnostics)
            let problem = diagnostics |> List.find (fun problem -> problem.Id = "SEM019")

            let defaults =
                problem.Related
                |> List.filter (fun related -> related.Label.Contains("defaulted to i32"))

            let start = source.IndexOf(", 2, 3], 40);", System.StringComparison.Ordinal)

            Assert.Equal<int list>([ start + 2; start + 5; start + 9 ], defaults |> List.map _.Span.Start |> List.sort)
            Assert.Equal<int list>([ 1; 1; 2 ], defaults |> List.sortBy _.Span.Start |> List.map _.Span.Length)
            Assert.Equal(defaults.Length, defaults |> List.map _.Span |> List.distinct |> List.length)
        | Ok _ -> failwith "bind-only fixed result was retyped after defaults"

    // The float twin: a float literal default cited by the later SEM019 derives its note
    // from the same evidence role owner as the integer default.
    [<Fact; Trait("Category", "Inference")>]
    member _.``bind only array conflicts retain actual float default origins``() =
        let source =
            "module Main; func Pick[T](values: [T; 3], seed: T): T requires T: Copy { return seed; } export func Main(): i32 { let work: func(f32): f32 = |value| value; let result = Pick([work(1.0), 2.5, 3.5], 4.5); return 42; }"

        match Helpers.bind source with
        | Error diagnostics ->
            let problem = diagnostics |> List.find (fun problem -> problem.Id = "SEM019")

            let defaults =
                problem.Related
                |> List.filter (fun related -> related.Label.Contains("float literal defaulted to f64"))

            let start = source.IndexOf(", 2.5, 3.5], 4.5);", System.StringComparison.Ordinal)

            Assert.Equal<int list>([ start + 2; start + 7; start + 13 ], defaults |> List.map _.Span.Start |> List.sort)
            Assert.Equal<int list>([ 3; 3; 3 ], defaults |> List.map _.Span.Length)
            Assert.DoesNotContain(problem.Related, fun related -> related.Label.Contains("defaulted to i32"))
        | Ok _ -> failwith "bind-only fixed float result was retyped after defaults"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("var", "change action", true)>]
    [<InlineData("var", "action", false)>]
    [<InlineData("let", "change action", false)>]
    [<InlineData("var", "take action", false)>]
    member _.``existing scoped callable requires explicit mutable outer Change``
        (binding: string, argument: string, accepted: bool)
        =
        let source =
            $"module Main; func Run(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ {binding} action: scoped func change(): i32 = || 42; return Run({argument}); }}"

        if accepted then verify source |> ignore else reject source

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``fresh lambda receives outer Change context``() =
        verify
            "module Main; func Run(func change action(): i32): i32 { return action(); } export func Main(): i32 { return Run(|| 42); }"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("scoped func(T,T): T")>]
    [<InlineData("scoped func change(change T): T")>]
    [<InlineData("scoped func take(): T fails T")>]
    member _.``callable generic arguments use the ordinary type parser``(contract: string) =
        verify
            $"module Main; interface Policy[T] {{ func Consume(take value: T); }} func Bind[T](using policy: Policy[{contract}]) {{ }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``malformed nested callable arguments reject without parser recovery admission``() =
        let source =
            "module Main; interface Policy[T] { func Consume(take value: T); } func Bind(using policy: Policy[scoped func(i32,,bool): i32]) { } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "malformed callable generic argument was admitted"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``unmarked callable alias carries return and generic result context``() =
        verify
            "module Main; type Action = func(i32): i32; func Make(): Action { return |value| value; } func Forward[T](func maker(): T): T { return maker(); } export func Main(): i32 { let action: Action = Forward(|| Make()); return action(42); }"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("|item| item.MakeScore()")>]
    [<InlineData("|item| { var iter = Numbers { Value: 1 }; for unused in iter { return item.MakeScore(); } panic; }")>]
    [<InlineData("|item| { let (score, unused) = (item.MakeScore(), true); return score; }")>]
    [<InlineData("|item| match Choice.Left(item.MakeScore()) { .Left(a) => a, .Right(b) => b, }")>]
    member _.``ready callback chain reads declared members tuple locals and pattern payloads``(first: string) =
        for target in [ "Chain"; "Chain[Cell,Score,i32]" ] do
            verify
                $"module Main; union Option[T] {{ None, Some(T) }} struct Numbers {{ Value: i32; func Next(change self): Option[i32] {{ return .None; }} }} struct Score {{ Value: i32; }} struct Cell {{ Value: i32; func MakeScore(self): Score {{ return Score {{ Value: self.Value }}; }} }} union Choice {{ Left(Score), Right(Score) }} func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R {{ return second(first(input)); }} export func Main(): i32 {{ let result = {target}(second: |score| score.Value, first: {first}, input: Cell {{ Value: 42 }}); return result; }}"
            |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``ready callback normal block fallthrough supplies Unit to later callback``() =
        verify
            "module Main; func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R { return second(first(input)); } export func Main(): i32 { let result = Chain(second: |ignored| 42, first: |item| { }, input: 1); return result; }"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``selected nominal callable fields retain ready result context``() =
        for owner in [ "Holder"; "Holder[i32]" ] do
            verify
                $"module Main; type Action[R] = func(): R; struct Holder[R] {{ Action: Action[R]; }} export func Main(): i32 {{ let value = {owner} {{ Action: || 42 }}; let expected: Holder[i32] = value; return 42; }}"
            |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("Owner[i32].Read(42)")>]
    [<InlineData("Owner.Read(42)")>]
    member _.``static owner inference is independent of its method result family``(call: string) =
        verify
            $"module Main; struct Owner[T] {{ func Read(value: T): bool {{ return true; }} }} export func Main(): i32 {{ let result: bool = {call}; return 42; }}"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``static owner equations preserve partial pins and another result family``() =
        verify
            "module Main; struct Other[T] { Value: T; } struct Owner[A,B] { func Make(first: A, take second: B): Other[B] { return Other[B] { Value: second }; } } export func Main(): i32 { let value: Other[bool] = Owner[A:i32].Make(42, true); return 42; }"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``static scalar result does not invent an owner parameter``() =
        reject
            "module Main; struct Owner[T] { func Ready(): bool { return true; } } export func Main(): i32 { let value: bool = Owner.Ready(); return 42; }"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``later literal tuple arms do not override an earlier usize component``() =
        verify
            "module Main; func Run(values: Span[i32]): usize { let (status, count) = match true { true => (0, values.Count()), false => (1, 99), }; return count; } export func Main(): i32 { return 42; }"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``ready chain pattern discovery preserves borrowed payload types``() =
        for target in [ "Chain"; "Chain[View[Choice],View[Cell],i32]" ] do
            verify
                $"module Main; struct Cell {{ Value: i32; }} union Choice {{ Left(Cell), Right(Cell) }} func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R {{ return second(first(input)); }} func Run(choice: View[Choice]): i32 {{ let result = {target}(second: |cell| cell.Value, first: |item| match item {{ .Left(a) => a, .Right(b) => b, }}, input: choice); return result; }} export func Main(): i32 {{ return 42; }}"
            |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("panic;")>]
    [<InlineData("let ignored: i32 = match true { true => panic, false => panic, };")>]
    member _.``diverging witness free callbacks do not invent Unit for a chain``(body: string) =
        reject
            $"module Main; func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R {{ return second(first(input)); }} export func Main(): i32 {{ let result = Chain(second: |ignored| 42, first: |item| {{ {body} }}, input: 1); return result; }}"

    // A value `if` shares the match join; its diagnostics name the `if` the user wrote
    // and a branch mismatch reports expected and found (PR67 review P7).
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``value if diagnostics name the if and report expected and found``() =
        let problems source =
            match Helpers.bind source with
            | Ok _ -> failwith "admitted"
            | Error problems -> problems |> List.map (fun problem -> problem.Id, problem.Message)

        let annotated =
            problems "module Main; export func Main(): i32 { let c: i32 = if true { 1 } else { false }; return c; }"

        Assert.Contains(
            ("SEM064", "if branches must have the same result type: expected 'i32', found 'bool'"),
            annotated
        )

        let condition =
            problems "module Main; export func Main(): i32 { return if 5 { 1 } else { 2 }; }"

        Assert.Contains(("SEM061", "if condition must be bool"), condition)

        let matched =
            problems
                "module Main; export func Main(): i32 { let c: i32 = match true { true => 1, false => false, }; return c; }"

        Assert.Contains(
            matched,
            fun (id, message) ->
                id = "SEM064"
                && message.StartsWith "match arms must have the same result type: expected"
        )

        for _, message in annotated @ condition do
            Assert.DoesNotContain("match", message)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``conflicting whole call evidence points to the call with a conflict reason``() =
        let source =
            "module Main; func Same[T](first: T, last: T): T requires T: Copy { return first; } export func Main(): i32 { return Same(42, true); }"

        match Helpers.bind source with
        | Ok _ -> failwith "conflict admitted"
        | Error problems ->
            Assert.Contains(
                problems,
                fun problem ->
                    problem.Message.Contains("conflicting type evidence")
                    && (problem.Range
                        |> Option.exists (fun range -> source.Substring(range.Start, range.Length) = "Same(42, true)"))
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nominal explanation records payload and local expected annotation origins``() =
        let source =
            "module Main; struct Pair[A,B] { First: A; Second: B; } export func Main(): i32 { let pair: Pair[i32,bool] = Pair { First: 42, Second: true }; return pair.First; }"

        let bound = verify source

        let fact =
            bound.Module.ExpressionInferenceFacts
            |> List.find (fun fact -> fact.SelectedName = "Pair")

        Assert.Contains(
            fact.Evidence,
            fun (role, range) ->
                role = "expected nominal result"
                && source.Substring(range.Start, range.Length) = "Pair[i32,bool]"
        )

        Assert.Contains(
            fact.Evidence,
            fun (role, range) -> role = "field or payload" && source.Substring(range.Start, range.Length) = "42"
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nested discovery cannot reuse an unrelated outer annotation origin``() =
        let source =
            "module Main; struct Cell { Value: i32; } struct Pair[A,B] { First: A; Second: B; } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } export func Main(): i32 { let result: i32 = Transform(input: Cell { Value: 42 }, transform: |item| { let p: Pair[i32,bool] = Pair { First: 42, Second: true }; return p.First; }); return result; }"

        let bound = verify source

        let origins =
            bound.Module.ExpressionInferenceFacts
            |> List.filter (fun fact -> fact.SelectedName = "Pair")
            |> List.collect _.Evidence
            |> List.filter (fun (role, _) -> role = "expected nominal result")

        Assert.NotEmpty origins

        for _, range in origins do
            Assert.Equal("Pair[i32,bool]", source.Substring(range.Start, range.Length))

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``selected argument context does not cite the outer result annotation``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Empty[T](): Option[T] { return .None; } func Consume(value: Option[bool]): i32 { return 42; } export func Main(): i32 { let result: i32 = Consume(Empty()); return result; }"

        let bound = verify source

        let origins =
            bound.Module.ExpressionInferenceFacts
            |> List.filter (fun fact -> fact.SelectedName = "Empty")
            |> List.collect _.Evidence
            |> List.filter (fun (role, _) -> role = "expected result")

        // The selected slot owns its expected type: its origin is the callee's
        // parameter declaration (CALLABLE-ENV-DROP-001), never `let result: i32`.
        Assert.NotEmpty origins

        for _, range in origins do
            Assert.Equal("value: Option[bool]", source.Substring(range.Start, range.Length))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``source ordered product admission still rejects duplicate typed field identities``() =
        let bound =
            verify
                "module Main; struct Pair { First: i32; Second: i32; } func Make(): Pair { return Pair { Second: 2, First: 1 }; } export func Main(): i32 { return Make().First; }"

        let hir = Hir.lower bound
        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                { body with
                    Statements =
                        body.Statements
                        |> List.map (function
                            | HirReturn(local,
                                        ({ Kind = HirProduct(owner, [ (field, first); (_, second) ]) } as value),
                                        range) ->
                                changed <- changed + 1

                                HirReturn(
                                    local,
                                    { value with
                                        Kind = HirProduct(owner, [ field, first; field, second ]) },
                                    range
                                )
                            | statement -> statement) })

        Assert.Equal(1, changed)

        match Hir.verify (Helpers.builtins bound.Module.Context) { hir with Bodies = bodies } with
        | Error problem -> Assert.Equal("HIR009 invalid product type", problem)
        | Ok _ -> failwith "duplicate field identity passed independent HIR admission"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``API explanation identifies whole call argument and callback evidence locations``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } export func Main(): i32 { let result = Transform(transform: |item| item.Value, input: Cell { Value: 42 }); return result; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "api" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let explanation =
            report.Explanations
            |> List.filter (fun item -> item.Truth |> List.exists (fun fact -> fact.Kind = "expression-inference"))
            |> Assert.Single

        Assert.Contains(
            explanation.Witnesses,
            fun witness ->
                witness.Role = "callback result: transform"
                && source.Substring(witness.Range.Start, witness.Range.Length) = "|item| item.Value"
        )

        Assert.Contains(
            explanation.Witnesses,
            fun witness ->
                witness.Role = "argument: input"
                && source.Substring(witness.Range.Start, witness.Range.Length) = "Cell { Value: 42 }"
        )

        let properties = (Assert.Single explanation.Truth).Properties
        Assert.Contains(("T", "Cell"), properties)
        Assert.Contains(("R", "i32"), properties)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable"); Trait("Category", "HIR")>]
    [<InlineData("input: Cell { Value: 42 }, transform: |item| item.Value")>]
    [<InlineData("transform: |item| item.Value, input: Cell { Value: 42 }")>]
    [<InlineData("input: Cell { Value: 42 }, transform: |item| { return item.Value; }")>]
    [<InlineData("transform: |item| { let value = item.Value; return value; }, input: Cell { Value: 42 }")>]
    [<InlineData("transform: |item| { let nested: func(): bool = || { return true; }; nested(); return item.Value; }, input: Cell { Value: 42 }")>]
    member _.``ready callback output agrees with the explicitly selected application``(arguments: string) =
        let source =
            $"module Main; struct Cell {{ Value: i32; }} func Transform[T,R](input: T, func transform(T): R): R {{ return transform(input); }} export func Main(): i32 {{ let inferred = Transform({arguments}); let explicit = Transform[Cell,i32](Cell {{ Value: 42 }}, |item| item.Value); return inferred + explicit; }}"

        let bound = verify source

        let template =
            bound.Module.FunctionTemplates |> List.find (_.Function.Name >> (=) "Transform")

        let application =
            bound.Module.FunctionApplications
            |> List.filter (fun value -> value.TemplateFunctionId = template.Function.FunctionId)
            |> Assert.Single

        let cell = bound.Module.Types |> List.find (_.Name >> (=) "Cell")
        Assert.Equal<TypeId list>([ cell.TypeId; (Helpers.builtins bound.Module.Context).I32 ], application.Arguments)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable"); Trait("Category", "HIR")>]
    [<InlineData("input: Cell { Value: 42 }, first: |item| Score { Value: item.Value }, second: |score| score.Value")>]
    [<InlineData("second: |score| score.Value, first: |item| Score { Value: item.Value }, input: Cell { Value: 42 }")>]
    [<InlineData("second: |score| { return score.Value; }, input: Cell { Value: 42 }, first: |item| { return Score { Value: item.Value }; }")>]
    member _.``callback result makes the next callback ready regardless of named order``(arguments: string) =
        let source =
            $"module Main; struct Cell {{ Value: i32; }} struct Score {{ Value: i32; }} func Chain[T,U,R](input: T, func first(T): U, func second(U): R): R {{ return second(first(input)); }} export func Main(): i32 {{ let inferred = Chain({arguments}); let explicit = Chain[Cell,Score,i32](Cell {{ Value: 42 }}, |item| Score {{ Value: item.Value }}, |score| score.Value); return inferred + explicit; }}"

        let bound = verify source

        let template =
            bound.Module.FunctionTemplates |> List.find (_.Function.Name >> (=) "Chain")

        let application =
            bound.Module.FunctionApplications
            |> List.filter (fun value -> value.TemplateFunctionId = template.Function.FunctionId)
            |> Assert.Single

        let named name =
            (bound.Module.Types |> List.find (_.Name >> (=) name)).TypeId

        Assert.Equal<TypeId list>(
            [ named "Cell"; named "Score"; (Helpers.builtins bound.Module.Context).I32 ],
            application.Arguments
        )

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("func Probe(): i32 { let value = Holder { Value: Empty() }; return 42; }")>]
    [<InlineData("func Probe(): i32 { let value: (Option[i32], Option[bool]) = (Empty(), Empty()); return 42; }")>]
    [<InlineData("func Probe(): Optional[i32] { return Empty(); }")>]
    [<InlineData("func Probe(): Option[i32] { return Identity(Empty()); }")>]
    [<InlineData("func Probe(): i32 { let value = Holder { Value: Identity(Empty()) }; return 42; }")>]
    member _.``expected structure reaches selected nested calls without relay locals``(declaration: string) =
        let source =
            "module Main; union Option[T] { None, Some(T) } type Optional[T] = Option[T]; struct Holder { Value: Option[i32]; } func Empty[T](): Option[T] { return .None; } func Identity[T](value: T): T requires T: Copy { return value; } "
            + declaration
            + " export func Main(): i32 { return 42; }"

        verify source |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("let result = Transform(Cell { Value: 42 }, |item| .None);")>]
    [<InlineData("let result = Transform(Cell { Value: 42 }, |item| { if item.Value == 42 { return true; } return item.Value; });")>]
    [<InlineData("let result = Transform(Cell { Value: 42 }, |item| { return; return item.Value; });")>]
    [<InlineData("let result = Transform[Cell,bool](Cell { Value: 42 }, |item| item.Value);")>]
    [<InlineData("let result = Unseeded(first: |item| item, second: |item| item);")>]
    [<InlineData("let result = Empty(); let later: Option[i32] = result;")>]
    member _.``missing cyclic conflicting and separately bound evidence does not invent a contract``(body: string) =
        let source =
            "module Main; struct Cell { Value: i32; } union Option[T] { None, Some(T) } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } func Unseeded[T,U](func first(T): U, func second(U): T): i32 { return 42; } func Empty[T](): Option[T] { return .None; } export func Main(): i32 { "
            + body
            + " return 42; }"

        reject source

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    [<InlineData("action: |item| item.Value, first: Cell { Value: 42 }, last: true")>]
    [<InlineData("first: Cell { Value: 42 }, action: |item| item.Value, last: true")>]
    member _.``later contradictory arguments cannot be ignored after callback readiness``(arguments: string) =
        reject
            $"module Main; struct Cell {{ Value: i32; }} func Use[T](first: T, func action(T): i32, last: T): i32 {{ return action(first); }} export func Main(): i32 {{ return Use({arguments}); }}"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``whole call evidence anchors an unresolved integer literal``() =
        verify
            "module Main; func Same[T](first: T, last: T, func action(T): i32): i32 { return action(first); } export func Main(): i32 { let byte: u8 = 42; return Same(action: |item| 42, first: 0, last: byte); }"
        |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``inference retains a pinned empty capture set``() =
        let source =
            "module Main; struct Cell { Value: i32; } func Transform[T,R](input: T, func transform(T): R): R { return transform(input); } export func Main(): i32 { let captured = 42; return Transform(transform: [] |item| captured, input: Cell { Value: 42 }); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM015")
        | Ok _ -> failwith "inference discarded an explicit no-capture pin"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``later type evidence cannot revive an owner taken by an earlier callback``() =
        let source =
            "module Main; @move_only struct Cell { Value: i32; } func Use[T](func take action(): i32, value: T): i32 { return action(); } export func Main(): i32 { let owner = Cell { Value: 42 }; return Use(action: [take owner] || owner.Value, value: owner); }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM117")
        | Ok _ -> failwith "type discovery made a retired runtime owner available"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("let value = Pair { First: 42, Second: true }; let expected: Pair[i32,bool] = value;")>]
    [<InlineData("let value = Pair { Second: true, First: 42 }; let expected: Pair[i32,bool] = value;")>]
    [<InlineData("let value = Pair[i32] { First: 42, Second: true }; let expected: Pair[i32,bool] = value;")>]
    [<InlineData("let value = Pair[B: bool] { Second: true, First: 42 }; let expected: Pair[i32,bool] = value;")>]
    [<InlineData("let value: Pair[i32,bool] = Pair { First: 42, Second: true };")>]
    [<InlineData("let value = Option.Some(42); let expected: Option[i32] = value;")>]
    [<InlineData("let value: Result[i32,bool] = Result.Ok(42);")>]
    [<InlineData("let value = Crate.Create(42); let expected: Crate[i32] = value;")>]
    [<InlineData("let value: Crate[i32] = Crate.Create(42);")>]
    member _.``selected nominal products cases and factories reuse local equations``(body: string) =
        let source =
            "module Main; struct Pair[A,B] { First: A; Second: B; } union Option[T] { None, Some(T) } union Result[T,E] { Ok(T), Err(E) } struct Crate[T] { Value: T; func Create(take value: T): Crate[T] { return Crate[T] { Value: value }; } } export func Main(): i32 { "
            + body
            + " return 42; }"

        verify source |> ignore

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``expected collection owner reaches its selected factory``() =
        verify
            "module Main; func Probe(in storage: Allocator): i32 fails AllocError { let values: List[i32] = try List.Create(capacity: 1, in: storage); return 42; } export func Main(): i32 { return 42; }"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let value = Result.Ok(42);")>]
    [<InlineData("let value = Option.None;")>]
    [<InlineData("let value: Pair[i32,bool] = Pair { First: true, Second: true };")>]
    [<InlineData("let value = Pair[bool] { First: 42, Second: true };")>]
    [<InlineData("let value: Option[bool] = Option.Some(42);")>]
    [<InlineData("let value = Pair { First: 42 };")>]
    member _.``selected nominal identity cannot supply absent or contradictory arguments``(body: string) =
        reject (
            "module Main; struct Pair[A,B] { First: A; Second: B; } union Option[T] { None, Some(T) } union Result[T,E] { Ok(T), Err(E) } export func Main(): i32 { "
            + body
            + " return 42; }"
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``allocator and capacity cannot infer a collection element``() =
        reject
            "module Main; func Probe(in storage: Allocator): i32 fails AllocError { let values = List.Create(capacity: 1, in: storage); return 42; } export func Main(): i32 { return 42; }"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("false => .None, true => Option[i32].Some(42)")>]
    [<InlineData("true => Option[i32].Some(42), false => .None")>]
    [<InlineData("false => .None, true => Option.Some(42)")>]
    member _.``solved nominal match anchors reach contextual arms in either order``(arms: string) =
        verify
            $"module Main; union Option[T] {{ None, Some(T) }} export func Main(): i32 {{ let selected = match true {{ {arms}, }}; let expected: Option[i32] = selected; return 42; }}"
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("false => .None, true => .Some(42)")>]
    [<InlineData("false => Option[i32].None, true => Option[bool].Some(true)")>]
    [<InlineData("true => Option[bool].Some(true), false => Option[i32].None")>]
    member _.``unanchored or conflicting match arms do not select a common result``(arms: string) =
        reject
            $"module Main; union Option[T] {{ None, Some(T) }} export func Main(): i32 {{ let selected = match true {{ {arms}, }}; return 42; }}"

    // INTERP-001: a hole whose type has no DisplayFormat conformance is rejected at the
    // hole and the diagnostic names that type; an unknown specifier is rejected statically.
    [<Theory; Trait("Category", "Inference")>]
    [<InlineData("struct Plain { Value: i32; } export func Main(): i32 { let pack = $\"{Plain { Value: 42 }}\"; return 42; }",
                 "SEM342",
                 "'Plain'")>]
    [<InlineData("export func Main(): i32 { let pack = $\"{42:q}\"; return 42; }", "SEM344", "")>]
    member _.``interpolation rejects unformattable holes by type and unknown specifiers``
        (body: string, id: string, named: string)
        =
        let root = Helpers.tempKernelSourcePackage ("module Main; " + body)

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let problem = diagnostics |> List.exactlyOne
            Assert.Equal(id, problem.Id)
            Assert.Contains(named, problem.Message)
        | result -> failwithf "expected one user diagnostic, got %A" result
