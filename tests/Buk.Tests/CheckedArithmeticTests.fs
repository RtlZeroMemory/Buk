namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

type CheckedArithmeticTests() =
    let build source =
        let root = Helpers.tempSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scalar recipe adapter preserves concrete skipped calls without claiming deferred calls``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let functionId, context = SemanticContext.addFunction context
        let parameter, _ = SemanticContext.addType context
        let range = TextRange.create 0 1

        let left =
            { Type = builtins.Bool
              Origin = range
              Kind = BoundBooleanConstant false }

        let call =
            { left with
                Kind = BoundCall(functionId, None, None, []) }

        let expression =
            { left with
                Kind = BoundBinary(left, BoundAnd, call) }

        let concrete =
            Meta.evaluateConstant (Meta.constantBudget ()) builtins (SourceFileId.create 1) expression
            |> Helpers.get

        Assert.Equal(BoundBooleanConstant false, concrete.Kind)

        let adapted =
            Meta.constantTermOfExpression (Meta.constantBudget ()) builtins (SourceFileId.create 1) expression
            |> Helpers.get

        Assert.Equal(ScalarValue(ScalarBoolean false), adapted.Expression)

        let dependent =
            { expression with
                Kind =
                    BoundBinary(
                        { left with
                            Kind = BoundConstantParameter parameter },
                        BoundAnd,
                        call
                    ) }

        match Meta.constantTermOfExpression (Meta.constantBudget ()) builtins (SourceFileId.create 1) dependent with
        | Ok _ -> failwith "scalar-only recipe retained an unresolved function call"
        | Error diagnostic -> Assert.Equal("SEM322", diagnostic.Id)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``ordinary bound const parameters adapt without runtime locals``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let parameter, _ = SemanticContext.addType context
        let range = TextRange.create 7 3

        let operand =
            { Type = builtins.USize
              Origin = range
              Kind = BoundConstantParameter parameter }

        let right =
            { operand with
                Kind = BoundUnsignedConstant 2UL }

        let expression =
            { operand with
                Kind = BoundBinary(operand, BoundAdd, right) }

        match Meta.evaluateConstant (Meta.constantBudget ()) builtins (SourceFileId.create 1) operand with
        | Ok _ -> failwith "unresolved constant parameter reached concrete evaluation"
        | Error diagnostic -> Assert.Equal("SEM322", diagnostic.Id)

        let pending =
            Meta.constantTermOfExpression (Meta.constantBudget ()) builtins (SourceFileId.create 1) expression
            |> Helpers.get

        Assert.True((Meta.tryConstantTermValue range pending).IsNone)

        let result =
            Meta.normalizeConstantTerm
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                range
                (Map.ofList
                    [ parameter,
                      { ValueType = builtins.USize
                        Expression = ScalarValue(ScalarUnsigned 40UL) } ])
                pending
            |> Helpers.get

        let value = Meta.tryConstantTermValue range result |> Option.get
        Assert.Equal(BoundUnsignedConstant 42UL, value.Kind)
        Assert.Equal(range, value.Origin)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scalar recipe bounds fail without poisoning a fresh valid request``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let catalog = SemanticTypeCatalog.create [] [] []

        let literal =
            { ValueType = builtins.I32
              Expression = ScalarValue(ScalarInt32 42) }

        let tooDeep =
            [ 1..130 ]
            |> List.fold
                (fun operand _ ->
                    { literal with
                        Expression = ScalarUnary(BoundNegate, operand) })
                literal

        let request term =
            SemanticTypeCatalog.requestConstantArgument
                catalog
                context
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                (TextRange.create 0 1)
                Map.empty
                term

        match request tooDeep with
        | Ok _ -> failwith "over-deep scalar recipe was admitted"
        | Error diagnostic -> Assert.Equal("SEM324", diagnostic.Id)

        Assert.Empty(SemanticTypeCatalog.constantArguments catalog)
        let id, _ = request literal |> Helpers.get
        Assert.Equal(literal, (SemanticTypeCatalog.tryConstantArgument catalog id).Value.Term)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scalar constant arguments intern normalized values with exact types``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let catalog = SemanticTypeCatalog.create [] [] []

        let literal valueType number =
            { ValueType = valueType
              Expression = ScalarValue(ScalarUnsigned number) }

        let expression =
            { ValueType = builtins.USize
              Expression = ScalarBinary(literal builtins.USize 20UL, BoundAdd, literal builtins.USize 22UL) }

        let request context term =
            SemanticTypeCatalog.requestConstantArgument
                catalog
                context
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                (TextRange.create 0 1)
                Map.empty
                term
            |> Helpers.get

        let calculated, context = request context expression
        let direct, context = request context (literal builtins.USize 42UL)
        let byte, _ = request context (literal builtins.U8 42UL)
        Assert.Equal(calculated, direct)
        Assert.NotEqual(calculated, byte)
        Assert.Equal(2, SemanticTypeCatalog.constantArguments catalog |> Seq.length)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(20UL, false); InlineData(250UL, true)>]
    member _.``dependent scalar substitution uses declared intermediate width``(argument: uint64, overflow: bool) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let parameter, context = SemanticContext.addType context
        let catalog = SemanticTypeCatalog.create [] [] []

        SemanticTypeCatalog.registerParameter
            catalog
            { TypeId = parameter
              Name = "N"
              Kind = ConstKind builtins.U8 }

        let literal number =
            { ValueType = builtins.U8
              Expression = ScalarValue(ScalarUnsigned number) }

        let expression =
            { ValueType = builtins.U8
              Expression =
                ScalarBinary(
                    { ValueType = builtins.U8
                      Expression = ScalarParameter parameter },
                    BoundAdd,
                    literal 10UL
                ) }

        let request context substitution =
            SemanticTypeCatalog.requestConstantArgument
                catalog
                context
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                (TextRange.create 0 1)
                substitution
                expression

        let template, context = request context Map.empty |> Helpers.get
        Assert.True((SemanticTypeCatalog.tryConstantArgument catalog template).IsSome)

        match request context (Map.ofList [ parameter, literal argument ]) with
        | Error diagnostic ->
            Assert.True(overflow)
            Assert.Equal("SEM323", diagnostic.Id)
        | Ok(id, _) ->
            Assert.False overflow

            Assert.Equal(
                ScalarValue(ScalarUnsigned 30UL),
                (SemanticTypeCatalog.tryConstantArgument catalog id).Value.Term.Expression
            )

        Assert.Equal((if overflow then 1 else 2), SemanticTypeCatalog.constantArguments catalog |> Seq.length)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData(false); InlineData(true)>]
    member _.``dependent Boolean terms defer conditional arithmetic until selected``(condition: bool) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let parameter, _ = SemanticContext.addType context

        let integer number =
            { ValueType = builtins.I32
              Expression = ScalarValue(ScalarInt32 number) }

        let division =
            { ValueType = builtins.I32
              Expression = ScalarBinary(integer 1, BoundDivide, integer 0) }

        let comparison =
            { ValueType = builtins.Bool
              Expression = ScalarBinary(division, BoundEqual, integer 0) }

        let expression =
            { ValueType = builtins.Bool
              Expression =
                ScalarBinary(
                    { ValueType = builtins.Bool
                      Expression = ScalarParameter parameter },
                    BoundAnd,
                    comparison
                ) }

        let normalize substitution term =
            Meta.normalizeConstantTerm
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                (TextRange.create 0 1)
                substitution
                term

        let pending = normalize Map.empty expression |> Helpers.get
        let range = TextRange.create 0 1

        let boundInteger number =
            { Type = builtins.I32
              Origin = range
              Kind = BoundInt32Constant number }

        let boundDivision =
            { Type = builtins.I32
              Origin = range
              Kind = BoundBinary(boundInteger 1, BoundDivide, boundInteger 0) }

        let boundComparison =
            { Type = builtins.Bool
              Origin = range
              Kind = BoundBinary(boundDivision, BoundEqual, boundInteger 0) }

        let boundParameter =
            { Type = builtins.Bool
              Origin = range
              Kind = BoundConstantParameter parameter }

        let boundExpression =
            { boundParameter with
                Kind = BoundBinary(boundParameter, BoundAnd, boundComparison) }

        let adapted =
            Meta.constantTermOfExpression (Meta.constantBudget ()) builtins (SourceFileId.create 1) boundExpression
            |> Helpers.get

        Assert.Equal(pending, adapted)

        match
            normalize
                (Map.ofList
                    [ parameter,
                      { ValueType = builtins.Bool
                        Expression = ScalarValue(ScalarBoolean condition) } ])
                pending
        with
        | Ok result ->
            Assert.False condition
            Assert.Equal(ScalarValue(ScalarBoolean false), result.Expression)
        | Error diagnostic ->
            Assert.True condition
            Assert.Equal("SEM323", diagnostic.Id)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scalar constant parameter cycles and kind confusion cannot allocate identities``() =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let parameter, context = SemanticContext.addType context
        let catalog = SemanticTypeCatalog.create [] [] []

        SemanticTypeCatalog.registerParameter
            catalog
            { TypeId = parameter
              Name = "N"
              Kind = ConstKind builtins.USize }

        let term =
            { ValueType = builtins.USize
              Expression = ScalarParameter parameter }

        let request substitution term =
            SemanticTypeCatalog.requestConstantArgument
                catalog
                context
                (Meta.constantBudget ())
                builtins
                (SourceFileId.create 1)
                (TextRange.create 0 1)
                substitution
                term

        match request (Map.ofList [ parameter, term ]) term with
        | Ok _ -> failwith "cyclic constant substitution was admitted"
        | Error diagnostic -> Assert.Equal("SEM325", diagnostic.Id)

        match
            request
                Map.empty
                { term with
                    Expression = ScalarParameter builtins.USize }
        with
        | Ok _ -> failwith "a runtime type identity was admitted as a constant parameter"
        | Error diagnostic -> Assert.Equal("SEM282", diagnostic.Id)

        Assert.Empty(SemanticTypeCatalog.constantArguments catalog)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``selected supplied associated value does not hide invalid default``() =
        match
            Helpers.bind
                "module Main; interface Policy { const Value: i32 = 1 / 0; } struct Owner {} conform Owner to Policy { const Value: i32 = 42; } const Answer: i32 = Owner.Value; export func Main(): i32 { return Answer; }"
        with
        | Ok _ -> failwith "selected override hid invalid default"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM323")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Answer: i32 = Owner.Value; export func Main(): i32 { return Answer; }")>]
    [<InlineData("export func Main(): i32 { return Owner.Value; }")>]
    member _.``concrete associated constants select supplied values in expression contexts``(consumer: string) =
        Helpers.bind
            $"module Main; interface Policy {{ const Value: i32; }} struct Owner {{}} conform Owner to Policy {{ const Value: i32 = 20 + 22; }} {consumer}"
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``concrete associated defaults enter required usize positions``() =
        Helpers.bind
            "module Main; interface Sized { const Capacity: usize = 2; } struct Owner {} conform Owner to Sized; const Seed: u8 = 7; export func Main(): i32 { let values: [u8; Owner.Capacity] = [Seed; Owner.Capacity]; return 42; }"
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Native")>]
    member _.``concrete associated values retain distinct native selections``() =
        let artifact =
            build
                "module Main; interface Policy { const Value: i32; } struct Left {} struct Right {} conform Left to Policy { const Value: i32 = 20; } conform Right to Policy { const Value: i32 = 22; } export func Main(): i32 { return Left.Value + Right.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Other { const Value: i32 = 41; } conform Owner to Other;")>]
    [<InlineData("interface Other { const Value: i32 = 42; } conform Owner to Other;")>]
    member _.``equal values do not remove associated selection ambiguity``(other: string) =
        match
            Helpers.bind
                $"module Main; interface Policy {{ const Value: i32 = 42; }} struct Owner {{}} conform Owner to Policy; {other} export func Main(): i32 {{ return Owner.Value; }}"
        with
        | Ok _ -> failwith "ambiguous associated selection was admitted"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM326")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``missing concrete associated selection remains a source failure``() =
        match
            Helpers.bind
                "module Main; interface Policy { const Value: i32 = 42; } struct Owner {} export func Main(): i32 { return Owner.Value; }"
        with
        | Ok _ -> failwith "missing associated selection was admitted"
        | Error diagnostics -> Assert.NotEmpty diagnostics

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``concrete associated dependency cycles reject finitely``() =
        match
            Helpers.bind
                "module Main; interface Policy { const Value: i32; } struct Owner {} conform Owner to Policy { const Value: i32 = Owner.Value; } export func Main(): i32 { return Owner.Value; }"
        with
        | Ok _ -> failwith "associated constant cycle was admitted"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM325")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("struct Broken[T] { Missing Value; }", "Broken[i32]")>]
    [<InlineData("struct Broken[T] { [T; Missing] Values; }", "Broken[i32]")>]
    [<InlineData("struct Broken { Missing Value; }", "Broken")>]
    [<InlineData("struct Broken { List[Allocator] Value; }", "Broken")>]
    [<InlineData("type Invalid = List[Allocator]; struct Broken { Invalid Value; }", "Broken")>]
    [<InlineData("struct Holder[T] { T Item; } struct Broken { Holder[Box[i32]] Value; }", "Broken")>]
    [<InlineData("struct Holder[T] { T Item; } type Invalid = Holder[Box[i32]]; struct Broken { Invalid Value; }",
                 "Broken")>]
    member _.``failed nominal completion remains a source failure when referenced``
        (declaration: string, typeName: string)
        =
        match
            Helpers.bind
                $"module Main; {declaration} func Read({typeName} item): i32 {{ return 42; }} export func Main(): i32 {{ return 42; }}"
        with
        | Ok _ -> failwith "invalid nominal declaration was admitted"
        | Error diagnostics ->
            Assert.NotEmpty diagnostics
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal("binding", diagnostic.Stage))

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Read(Missing item): bool { return true; }", "Read(42)")>]
    [<InlineData("func Read(): Missing { return true; }", "Read()")>]
    [<InlineData("func Read[T,T](): bool { return true; }", "Read[bool]()")>]
    [<InlineData("func Read(List[Allocator] item): bool { return true; }", "Read(42)")>]
    [<InlineData("type Invalid = List[Allocator]; func Read(Invalid item): bool { return true; }", "Read(42)")>]
    member _.``failed signature completion preserves diagnostics in skipped calls``(declaration: string, call: string) =
        match
            Helpers.bind
                $"module Main; {declaration} const Value = true or {call}; export func Main(): i32 {{ return 42; }}"
        with
        | Ok _ -> failwith "invalid skipped-call signature was admitted"
        | Error diagnostics ->
            Assert.NotEmpty diagnostics
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal("binding", diagnostic.Stage))

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Open(): opaque Allocator { panic; }")>]
    [<InlineData("func Read(erased Allocator value): i32 { return 42; }")>]
    member _.``allocator interface boundaries produce source diagnostics``(declaration: string) =
        match Helpers.bind $"module Main; {declaration} export func Main(): i32 {{ return 42; }}" with
        | Ok _ -> failwith "unsupported allocator interface boundary was admitted"
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM180")

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData(false); InlineData(true)>]
    member _.``skipped constant calls preserve constructed type admission``(invalid: bool) =
        let argument = if invalid then "Box[i32]" else "i32"

        let result =
            Helpers.bind
                $"module Main; struct Holder[T] {{ i32 Value; }} func Read[T](T value): bool {{ return false; }} const Flag: bool = true or Read(Holder[{argument}] {{ Value: 0 }}); export func Main(): i32 {{ return 42; }}"

        if invalid then
            match result with
            | Ok _ -> failwith "skipped constant call admitted an invalid constructed type"
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM150")
        else
            let program = result |> Helpers.get

            program
            |> Hir.lower
            |> Hir.verify (Helpers.builtins program.Module.Context)
            |> Helpers.get
            |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData("parameter", false); InlineData("parameter", true)>]
    [<InlineData("result", false); InlineData("result", true)>]
    [<InlineData("field", false); InlineData("field", true)>]
    [<InlineData("alias", false); InlineData("alias", true)>]
    [<InlineData("owner", false); InlineData("owner", true)>]
    [<InlineData("local", false); InlineData("local", true)>]
    [<InlineData("generic", false); InlineData("generic", true)>]
    [<InlineData("small-list", false); InlineData("small-list", true)>]
    [<InlineData("expression", false); InlineData("expression", true)>]
    member _.``constant type extents share ordinary declaration values``(scenario: string, named: bool) =
        let extent =
            if not named then "3"
            elif scenario = "owner" then "Holder.Capacity"
            elif scenario = "expression" then "Capacity + 0"
            else "Capacity"

        let declarations, body =
            match scenario with
            | "parameter" -> $"func Read([u8; {extent}] values): i32 {{ return 42; }}", "return Read([1, 2, 3]);"
            | "result" -> $"func Make(): [u8; {extent}] {{ return [1, 2, 3]; }}", "let values = Make(); return 42;"
            | "field"
            | "owner" ->
                $"struct Holder {{ const Capacity: usize = 3; [u8; {extent}] Values; }}",
                "let holder = Holder { Values: [1, 2, 3] }; return 42;"
            | "alias" -> $"type Bytes = [u8; {extent}];", "let values: Bytes = [1, 2, 3]; return 42;"
            | "local" -> "", $"const Capacity: usize = 3; let values: [u8; {extent}] = [1, 2, 3]; return 42;"
            | "generic" ->
                "func Accept[T](T value): i32 { return 42; }",
                $"let values = [1, 2, 3]; return Accept[[i32; {extent}]](values);"
            | "small-list" -> "", $"let values = SmallList[i32, {extent}].Create(); return 42;"
            | _ -> "", $"let values: [u8; {extent}] = [1, 2, 3]; return 42;"

        let moduleCapacity = if scenario = "local" then 2 else 3

        let program =
            Helpers.bind
                $"module Main; const Capacity: usize = {moduleCapacity}; {declarations} export func Main(): i32 {{ {body} }}"
            |> Helpers.get

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins program.Module.Context)
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Capacity: usize = 3; let values: [i32; Capacity] = [1, 2, 3];")>]
    [<InlineData("const Capacity: usize = 3; let values = [1, 2, 3]; Accept[[i32; Capacity]](values);")>]
    [<InlineData("const Capacity: usize = 3; let values = SmallList[i32, Capacity].Create(); let expected: SmallList[i32, 3] = values;")>]
    [<InlineData("const Capacity: usize = 3; let values: Bytes = [1, 2];")>]
    [<InlineData("if true { const Capacity: usize = 3; let inner: [i32; Capacity] = [1, 2, 3]; } let outer: [i32; Capacity] = [1, 2];")>]
    member _.``type extents preserve lexical values and declaration scope``(body: string) =
        Helpers.bind
            $"module Main; const Capacity: usize = 2; type Bytes = [i32; Capacity]; func Accept[T](T value): i32 {{ return 42; }} export func Main(): i32 {{ {body} return 42; }}"
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values: [i32; LocalCapacity] = [1, 2, 3];")>]
    [<InlineData("let values = [1, 2, 3]; Accept[[i32; LocalCapacity]](values);")>]
    [<InlineData("let values = SmallList[i32, LocalCapacity].Create(); let expected: SmallList[i32, 3] = values;")>]
    member _.``type extents accept constants available only in the local scope``(body: string) =
        Helpers.bind
            $"module Main; func Accept[T](T value): i32 {{ return 42; }} export func Main(): i32 {{ const LocalCapacity: usize = 3; {body} return 42; }}"
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values: [i32; Capacity] = [1, 2, 3];")>]
    [<InlineData("let values = [1, 2, 3]; Accept[[i32; Capacity]](values);")>]
    [<InlineData("let values = SmallList[i32, Capacity].Create();")>]
    member _.``type extent discovery cannot register a shadowed module capacity``(body: string) =
        let program =
            Helpers.bind
                $"module Main; const Capacity: usize = 2; func Accept[T](T value): i32 {{ return 42; }} export func Main(): i32 {{ const Capacity: usize = 3; {body} return 42; }}"
            |> Helpers.get

        Assert.Contains(program.Module.FixedArrays, fun array -> array.Length = KnownExtent 3UL)
        Assert.DoesNotContain(program.Module.FixedArrays, fun array -> array.Length = KnownExtent 2UL)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``body requested generic fields retain their access summary``() =
        let program =
            Helpers.bind
                "module Main; struct Cell[T] { T Value; } export func Main(): i32 { let read: scoped func(Cell[i32] item): i32 = |item| item.Value; return read(Cell[i32] { Value: 42 }); }"
            |> Helpers.get

        let accesses =
            program.Module.Functions
            @ (program.Module.FunctionTemplates |> List.map _.Function)
            |> List.collect (fun function' -> AccessSummary.accesses function'.AccessSummary)

        Assert.Contains(
            { AccessKind = AccessLook
              Target =
                { Root = ParameterRoot 0
                  Path = [ "Value" ] } },
            accesses
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``body requested generic result cannot return a scoped callable``() =
        match
            Helpers.bind
                "module Main; type Work = scoped func(): i32; func Make[T](): T { trap; } export func Main(): i32 { let work = Make[Work](); return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "a body-requested specialization returned a scoped callable"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``body requested generic storage cannot retain a scoped callable``() =
        match
            Helpers.bind
                "module Main; type Work = scoped func(): i32; struct Holder[T] { T Callback; } export func Main(): i32 { let unused: scoped func(Holder[Work] item): i32 = |item| 42; return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "a body-requested generic owner stored a scoped callable"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Capacity: i32 = 3;", "Capacity", "SEM327")>]
    [<InlineData("const Capacity: bool = true;", "Capacity", "SEM327")>]
    [<InlineData("", "0 - 1", "SEM323")>]
    [<InlineData("", "18446744073709551615 + 1", "SEM323")>]
    [<InlineData("", "1 / 0", "SEM323")>]
    [<InlineData("const Capacity: usize = Other; const Other: usize = Capacity;", "Capacity", "SEM325")>]
    member _.``type extent entry points preserve constant failures``
        (declarations: string, extent: string, code: string)
        =
        let positions =
            [ $"func Read([u8; {extent}] value): i32 {{ return 42; }}", "return 42;"
              "func Accept[T](): i32 { return 42; }", $"return Accept[[u8; {extent}]]();"
              "", $"let values = SmallList[u8, {extent}].Create(); return 42;" ]

        for signature, body in positions do
            match Helpers.bind $"module Main; {declarations} {signature} export func Main(): i32 {{ {body} }}" with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)
            | Ok _ -> failwith $"invalid extent {extent} was admitted"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``generic field replacement does not depend on signature discovery``(early: bool, guarded: bool) =
        let signature =
            if early then
                "func Touch(Holder[Resource] value): i32 { return 42; }"
            else
                ""

        let condition = if guarded then "holder.Value is .Empty" else "true"

        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} union Slot[T] {{ Empty, Full(T) }} struct Holder[T] {{ Slot[T] Value; }} {signature} export func Main(): i32 {{ let update: scoped func(change Holder[Resource] holder) = |holder| {{ if {condition} {{ holder.Value = Slot[Resource].Empty; }} return; }}; return 42; }}"

        let program = Helpers.bind source |> Helpers.get

        match program |> Hir.lower |> Hir.verify (Helpers.builtins program.Module.Context) with
        | Ok _ when guarded -> ()
        | Error problem when not guarded -> Assert.Contains("HIR044 non-Copy field update", problem)
        | result -> failwithf "unexpected empty-case admission: %A" result

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(false); InlineData(true)>]
    member _.``generic own capacity determines open fields and concrete extents``(named: bool) =
        let openExtent = if named then "Holder[T].Capacity" else "3"
        let concreteExtent = if named then "Holder[i32].Capacity" else "3"

        let artifact =
            build
                $"module Main; struct Holder[T] {{ const Capacity: usize = 3; [T; {openExtent}] Values; }} export func Main(): i32 {{ let holder = Holder[i32] {{ Values: [14, 14, 14] }}; let values: [i32; {concreteExtent}] = holder.Values; return values[0] + values[1] + values[2]; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``early generic constant keeps extent type diagnostics``() =
        let source =
            "module Main; @must_drop struct Resource[T] { i32 Value; const Flag: bool = true or Observe(Resource[T] { Value: 0 }); @cleanup func Close(take self) { return; } } func Observe[T](Resource[T] item): bool { return false; } func Read([u8; Resource[i32].Flag] values): i32 { return 42; } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM327")
        | Ok _ -> failwith "Boolean constant was admitted as an array extent"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``named type extents execute through fields returns and generic arguments``() =
        let artifact =
            build
                "module Main; const Capacity: usize = 2 + 1; struct Holder { const Capacity: usize = 3; [i32; Holder.Capacity] Values; } func Make(): [i32; Capacity] { return [14, 14, 14]; } func Accept[T](T value): T { return value; } func Sum([i32; Capacity] values): i32 { return values[0] + values[1] + values[2]; } export func Main(): i32 { let holder = Holder { Values: Make() }; let values = Accept[[i32; Capacity]](holder.Values); return Sum(values); }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``type extent constant dependencies retain declaration scope``() =
        Helpers.bind
            "module Main; const Seed: usize = 2; const Capacity: usize = Seed; export func Main(): i32 { const Seed: usize = 3; let values: [i32; Capacity] = [1, 2]; return 42; }"
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("let values: [i32; Capacity] = [1, 2];")>]
    [<InlineData("let values = [1, 2]; Accept[[i32; Capacity]](values);")>]
    [<InlineData("let values = SmallList[i32, Capacity].Create();")>]
    member _.``runtime local cannot fall back to module constant in type extent``(body: string) =
        match
            Helpers.bind
                $"module Main; const Capacity: usize = 2; func Accept[T](T value): i32 {{ return 42; }} export func Main(): i32 {{ let Capacity: usize = 3; {body} return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | Ok _ -> failwith "runtime-local extent resolved a shadowed module constant"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants retain one declaration value across applications``() =
        let source =
            "module Main; struct Owner[T] { const Value: i32 = Seed + 1; } const Seed = 20; export func Main(): i32 { return Owner[i32].Value + Owner[bool].Value; }"

        let program = Helpers.bind source |> Helpers.get

        let constant =
            Assert.Single(program.Module.Constants |> List.filter (fun value -> value.OwnerTypeId.IsSome))

        let template =
            program.Module.TypeTemplates
            |> List.find (fun value -> value.Definition.Name = "Owner")

        Assert.Equal(Some template.Definition.TypeId, constant.OwnerTypeId)
        Assert.Equal(BoundInt32Constant 21, constant.Value.Kind)
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("type T = i32; struct Owner[T] { const Value: T = 42; }", "SEM327")>]
    [<InlineData("struct T { const Value = 42; } struct Owner[T] { const Value = T.Value; }", "SEM015")>]
    [<InlineData("enum T { Value } struct Owner[T] { const Value = false and (T.Value == T.Value); }", "SEM015")>]
    [<InlineData("struct T { func Read(): bool { return true; } } struct Owner[T] { const Value = false and T.Read(); }",
                 "SEM105")>]
    [<InlineData("struct Hidden { const Value = 42; } type T = Hidden; struct Owner[T] { const Value = T.Value; }",
                 "SEM015")>]
    [<InlineData("func Read(): i32 { return 42; } struct Owner[T] { const Value = Read(); }", "SEM322")>]
    member _.``generic inherent constants retain lexical parameters and reject dependent values``
        (declarations: string, expected: string)
        =
        match Helpers.bind $"module Main; {declarations} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "generic constant acquired a value from a shadowed module type or runtime call"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("struct Owner[T] { const Value = 42; }")>]
    [<InlineData("view struct Owner[T] { const Value = 42; }")>]
    [<InlineData("enum Owner[T] { First, const Value = 42; }")>]
    [<InlineData("union Owner[T] { First, const Value = 42; }")>]
    [<InlineData("opaque Owner[T]: i32 { const Value = 42; }")>]
    [<InlineData("struct Owner[T] { const Value = Other[T].Value + 1; } struct Other[T] { const Value = 41; }")>]
    member _.``generic inherent constants share nominal owner families and dependencies``(declarations: string) =
        let artifact =
            build $"module Main; {declarations} export func Main(): i32 {{ return Owner[bool].Value; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Callable")>]
    member _.``generic inherent constants normalize aliases in symbolic bodies and empty captures``() =
        let source =
            "module Main; struct Owner[A,B] { const Value = Other[A].Value + 1; } struct Other[T] { const Value = 41; } type Alias[X] = Owner[bool,X]; type Concrete = Alias[i32]; func Read[T](T marker): i32 { marker; const Value = Alias[T].Value; let work: scoped func(): i32 = [] || Value; return work(); } export func Main(): i32 { if Concrete.Value != 42 { return 1; } if Owner[B: i32,A: bool].Value != 42 { return 2; } return Read(true); }"

        let program = Helpers.bind source |> Helpers.get
        Assert.DoesNotContain(program.Module.ClosureAuthorityFacts, fun fact -> fact.Role = ClosureCapture)
        Assert.Equal(2, program.Module.Constants.Length)
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants preserve lexical type names in sibling declarations``() =
        let artifact =
            build
                "module Main; type T = i32; type Alias[T] = T; func Identity[T](T value): T { return value; } export func Main(): i32 { let value: Alias[bool] = true; if Identity(value) { return 42; } return 1; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants retain constructor parameter kinds``() =
        let artifact =
            build
                "module Main; struct Container[T] { T Item; } struct Family[F[_]] { const Value = 42; } export func Main(): i32 { return Family[Container[_]].Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(false, false); InlineData(true, false); InlineData(false, true); InlineData(true, true)>]
    member _.``generic inherent constants preserve constrained static call siblings``
        (shadowed: bool, genericMethod: bool)
        =
        let moduleType = if shadowed then "struct T {}" else ""
        let parameters = if genericMethod then "[M]" else ""
        let arguments = if genericMethod then "[bool]" else ""

        let artifact =
            build
                $"module Main; {moduleType} interface Readable {{ func Read{parameters}(): i32; }} struct Answer {{}} conform Answer to Readable {{ func Read{parameters}(): i32 {{ return 42; }} }} func Get[T](): i32 requires T: Readable {{ return T.Read{arguments}(); }} export func Main(): i32 {{ return Get[Answer](); }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("false and Read[T](42)", "")>]
    [<InlineData("false and Read[T](true)", "SEM019")>]
    [<InlineData("false and Read[Missing](42)", "SEM010")>]
    member _.``generic inherent constants type skipped generic calls before evaluation``
        (expression: string, expected: string)
        =
        let source =
            $"module Main; func Read[T](i32 value): bool {{ return true; }} struct Owner[T] {{ const Value: bool = {expression}; }} export func Main(): i32 {{ if Owner[bool].Value {{ return 1; }} return 42; }}"

        match Helpers.bind source with
        | Ok program when expected = "" ->
            let constant = Assert.Single program.Module.Constants
            Assert.Equal(BoundBooleanConstant false, constant.Value.Kind)
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error diagnostics when expected <> "" ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | other -> failwithf "generic constant skipped ordinary call typing: %A" other

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("Owner.Value")>]
    [<InlineData("Owner[_].Value")>]
    [<InlineData("Owner[i32,bool].Value")>]
    [<InlineData("Owner[T: i32,T: bool].Value")>]
    [<InlineData("Owner[Unknown: i32].Value")>]
    [<InlineData("Owner[T: i32,bool].Value")>]
    [<InlineData("Owner[Owner[_]].Value")>]
    [<InlineData("Family[i32].Value")>]
    [<InlineData("Alias[bool,i32].Value")>]
    [<InlineData("Alias[_].Value")>]
    member _.``generic inherent constants do not bypass owner argument validation``(selection: string) =
        let tree =
            Helpers.parse
                $"module Main; struct Owner[T] {{ const Value = 42; }} struct Family[F[_]] {{ const Value = 42; }} type Alias[T] = Owner[T]; export func Main(): i32 {{ return {selection}; }}"

        Assert.Empty tree.Diagnostics

        match Binding.bindModule (Helpers.semanticContext ()) tree with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | Ok _ -> failwith "malformed or partial owner application selected a uniform constant"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("let Owner = Holder { Value: 42 }; return Owner.Value;")>]
    [<InlineData("let Owner = [Holder { Value: 42 }]; return Owner[0].Value;")>]
    [<InlineData("const Owner = 42; return Owner;")>]
    member _.``generic inherent constants preserve runtime and local constant name precedence``(body: string) =
        let artifact =
            build
                $"module Main; struct Owner[T] {{ const Value = 17; }} struct Holder {{ i32 Value; }} export func Main(): i32 {{ {body} }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("struct Owner[T] { const Value = Other[T].Value; } struct Other[T] { const Value = Owner[T].Value; }",
                 "SEM325")>]
    [<InlineData("struct Owner[T] { const Value: u8 = 255 + 1; }", "SEM323")>]
    [<InlineData("struct Owner[T] { i32 Value; const Value = 42; }", "SEM326")>]
    [<InlineData("struct Owner[T] { export const Value = 42; }", "SEM328")>]
    member _.``generic inherent constants preserve cycles widths and member visibility``
        (declarations: string, expected: string)
        =
        match Helpers.bind $"module Main; {declarations} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "generic owner bypassed constant validation"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("", "Capacity")>]
    [<InlineData("", "Alias.Capacity")>]
    [<InlineData("", "(1 + 2) * 2 / 2")>]
    [<InlineData("", "18446744073709551615 - 18446744073709551612")>]
    [<InlineData("const Local: usize = Capacity - 1;", "Local + 1")>]
    [<InlineData("const Capacity: usize = 2;", "Capacity + 1")>]
    member _.``constant repeat counts normalize through ordinary lexical binding``(prefix: string, count: string) =
        let program =
            Helpers.bind
                $"module Main; const Capacity: usize = Later + 1; const Later: usize = 2; struct Limits {{ const Capacity: usize = 3; }} type Alias = Limits; export func Main(): i32 {{ {prefix} let values = [42; {count}]; return 42; }}"
            |> Helpers.get

        let main = program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        match main.Body.Statements with
        | [ BoundLocalDeclaration(_,
                                  _,
                                  { Kind = BoundFixedArrayRepeat(element, length)
                                    Type = typeId },
                                  _)
            BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] ->
            Assert.Equal(KnownExtent 3UL, length)
            Assert.Equal(BoundInt32Constant 42, element.Kind)

            let array =
                program.Module.FixedArrays |> List.find (fun value -> value.TypeId = typeId)

            Assert.Equal(KnownExtent 3UL, array.Length)
            Assert.Equal(element.Type, array.ElementTypeId)
        | other -> failwithf "repeat count emitted runtime evaluation: %A" other

        let builtins = Helpers.builtins program.Module.Context

        program
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "true", "SEM215")>]
    [<InlineData("const Wrong = 3;", "Wrong", "SEM215")>]
    [<InlineData("const Wrong: u32 = 3;", "Wrong", "SEM215")>]
    [<InlineData("", "parameter", "SEM322")>]
    [<InlineData("let Capacity: usize = 3;", "Capacity", "SEM322")>]
    [<InlineData("", "Read()", "SEM322")>]
    [<InlineData("", "Missing", "SEM015")>]
    [<InlineData("{ const Hidden: usize = 3; }", "Hidden", "SEM015")>]
    [<InlineData("", "0 - 1", "SEM323")>]
    [<InlineData("", "-1", "SEM016")>]
    [<InlineData("", "18446744073709551615 + 1", "SEM323")>]
    [<InlineData("", "18446744073709551616", "SEM006")>]
    [<InlineData("", "1 / 0", "SEM323")>]
    [<InlineData("", "1 % 0", "SEM323")>]
    [<InlineData("", "1 + true", "SEM014")>]
    member _.``constant repeat counts reject invalid types dependencies and arithmetic``
        (prefix: string, count: string, expected: string)
        =
        let source =
            $"module Main; const Capacity: usize = 3; func Read(): usize {{ return 3; }} func Probe(usize parameter): i32 {{ {prefix} let values = [42; {count}]; return 42; }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "invalid compile-time repeat count was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Count: usize = 2; let values: [i32; 3] = [42; Count];", "SEM216")>]
    [<InlineData("const Count: usize = 0; let values = [Owner { Value: 42 }; Count];", "SEM217")>]
    [<InlineData("const Count: usize = 2; let values = [Owner { Value: 42 }; Count];", "SEM217")>]
    member _.``constant repeat counts preserve expected dimensions and Copy requirements``
        (body: string, expected: string)
        =
        match
            Helpers.bind
                $"module Main; @move_only struct Owner {{ i32 Value; }} export func Main(): i32 {{ {body} return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "repeat normalization bypassed the element or expected-array contract"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``constant repeat counts share the local constant work budget``() =
        let declarations =
            [ 0..2047 ]
            |> List.map (fun index -> $"const Value{index} = 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1;")
            |> String.concat " "

        let repeats =
            [ 0..2047 ]
            |> List.map (fun index -> $"let values{index} = [42; 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1];")
            |> String.concat " "

        match Helpers.bind $"module Main; export func Main(): i32 {{ {declarations} {repeats} return 42; }}" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM324")
        | Ok _ -> failwith "repeat counts reset the body constant evaluation budget"

    [<Fact; Trait("Category", "Native")>]
    member _.``constant repeat counts evaluate the element once including zero``() =
        let artifact =
            build
                "module Main; const Capacity: usize = 3; func Next(change i32 count): i32 { count = count + 1; return count; } export func Main(): i32 { var count = 0; const Empty: usize = Capacity - 3; let empty: [i32; 0] = [Next(change count); Empty]; if count != 1 { return 1; } let values: [i32; 3] = [Next(change count); Capacity]; if count != 2 { return 2; } if empty.Count() != 0 { return 3; } if values.Count() != 3 { return 4; } if values[0] != 2 { return 5; } if values[2] != 2 { return 6; } return 42; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``constant repeat counts preserve closure scope and runtime parameter precedence``(shadowed: bool) =
        let contract, parameters, arguments =
            if shadowed then "usize", "Capacity", "3" else "", "", ""

        let source =
            $"module Main; export func Main(): i32 {{ const Capacity: usize = 3; let work: scoped func({contract}): i32 = [] |{parameters}| {{ let values = [42; Capacity]; return 42; }}; return work({arguments}); }}"

        match Helpers.bind source with
        | Error diagnostics when shadowed -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM322")
        | Ok program when not shadowed ->
            Assert.DoesNotContain(program.Module.ClosureAuthorityFacts, fun fact -> fact.Role = ClosureCapture)
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | other -> failwithf "repeat count changed closure name precedence: %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``associated scalar expressions normalize defaults and overrides``() =
        let program =
            Helpers.bind
                "module Main; interface Sized { const Capacity: i32 = Seed * 2 + Alias.Step; } const Seed = 20; struct Policy { const Step = 1; } type Alias = Policy; struct Defaulted {} struct Overridden {} conform Defaulted to Sized; conform Overridden to Sized { const Capacity: i32 = Seed * 2 + 2; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let _, defaultType, defaultValue =
            program.Module.Interfaces.Head.AssociatedConsts |> List.exactlyOne

        Assert.Equal((Helpers.builtins program.Module.Context).I32, defaultType)
        Assert.Equal(BoundInt32Constant 41, defaultValue.Value.Kind)

        let values =
            program.Module.Conformances
            |> List.map (fun conformance -> (conformance.AssociatedConsts |> List.exactlyOne |> snd).Kind)

        Assert.Contains(BoundInt32Constant 41, values)
        Assert.Contains(BoundInt32Constant 42, values)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("i32", "20 + 22", 42L)>]
    [<InlineData("i64", "-9223372036854775808", System.Int64.MinValue)>]
    [<InlineData("u8", "254 + 1", 255L)>]
    [<InlineData("u16", "65534 + 1", 65535L)>]
    [<InlineData("u32", "4294967294 + 1", 4294967295L)>]
    [<InlineData("usize", "2147483648 * 2", 4294967296L)>]
    member _.``associated scalar expressions preserve exact widths``
        (typeName: string, expression: string, expected: int64)
        =
        let program =
            Helpers.bind
                $"module Main; interface Defaulted {{ const Value: {typeName} = {expression}; }} interface Required {{ const Value: {typeName}; }} struct Owner {{}} conform Owner to Defaulted; conform Owner to Required {{ const Value: {typeName} = {expression}; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        for conformance in program.Module.Conformances do
            let value = conformance.AssociatedConsts |> List.exactlyOne |> snd

            match value.Kind with
            | BoundInt32Constant actual -> Assert.Equal(expected, int64 actual)
            | BoundInt64Constant actual -> Assert.Equal(expected, actual)
            | BoundUnsignedConstant actual -> Assert.Equal(uint64 expected, actual)
            | other -> failwithf "unexpected scalar %A" other

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``associated scalar expressions isolate substituted slot types``() =
        let program =
            Helpers.bind
                "module Main; interface Valued { type Item; const Value: Self.Item; } struct Number {} struct Flag {} conform Number to Valued { type Item = i32; const Value: i32 = 20 + 22; } conform Flag to Valued { type Item = bool; const Value: bool = not false; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        let values =
            program.Module.Conformances
            |> List.map (fun value -> value.AssociatedConsts |> List.exactlyOne |> snd)

        Assert.Contains(values, fun value -> value.Type = builtins.I32 && value.Kind = BoundInt32Constant 42)
        Assert.Contains(values, fun value -> value.Type = builtins.Bool && value.Kind = BoundBooleanConstant true)

        let _, slot, defaultValue =
            program.Module.Interfaces.Head.AssociatedConsts |> List.exactlyOne

        Assert.NotEqual(builtins.I32, slot)
        Assert.NotEqual(builtins.Bool, slot)
        Assert.True(defaultValue.IsNone)
        let verified = program |> Hir.lower |> Hir.verify builtins |> Helpers.get
        verified |> Pipeline.lower builtins |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("self", "none"); InlineData("self", "struct"); InlineData("self", "alias")>]
    [<InlineData("default", "none"); InlineData("default", "struct"); InlineData("default", "alias")>]
    [<InlineData("supplied", "none"); InlineData("supplied", "struct"); InlineData("supplied", "alias")>]
    member _.``associated initializer lexical names cannot select colliding module owners``
        (scope: string, collision: string)
        =
        let name = if scope = "self" then "Self" else "T"

        let declaration =
            match collision with
            | "struct" -> $"struct {name} {{ const Value = 42; }}"
            | "alias" -> $"struct Hidden {{ const Value = 42; }} type {name} = Hidden;"
            | _ -> ""

        let owner =
            match scope with
            | "self" -> "interface Policy { const Value: i32 = Self.Value; }"
            | "default" -> "interface Policy[T] { const Value: i32 = T.Value; }"
            | _ ->
                "interface Policy { const Value: i32; } struct Owner[T] {} conform[T] Owner[T] to Policy { const Value: i32 = T.Value; }"

        match Helpers.bind $"module Main; {declaration} {owner} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics ->
            let expected = "SEM015"
            Assert.Contains(diagnostics, fun value -> value.Id = expected && value.Stage = "binding")
        | Ok _ -> failwith "associated initializer resolved a lexical type through a module collision"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("none"); InlineData("struct"); InlineData("alias")>]
    member _.``associated initializer Self selects its concrete conformance target``(collision: string) =
        let declaration =
            match collision with
            | "struct" -> "struct Self { const Seed = 99; }"
            | "alias" -> "struct Hidden { const Seed = 99; } type Self = Hidden;"
            | _ -> ""

        let source =
            $"module Main; {declaration} interface Policy {{ const Value: i32; }} struct Owner {{ const Seed = 42; }} conform Owner to Policy {{ const Value: i32 = Self.Seed; }} export func Main(): i32 {{ return 42; }}"

        let program = Helpers.bind source |> Helpers.get

        let value =
            program.Module.Conformances.Head.AssociatedConsts |> List.exactlyOne |> snd

        Assert.Equal(BoundInt32Constant 42, value.Kind)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("method", false); InlineData("method", true)>]
    [<InlineData("generic", false); InlineData("generic", true)>]
    [<InlineData("case", false); InlineData("case", true)>]
    [<InlineData("applied", false); InlineData("applied", true)>]
    member _.``associated initializer concrete Self preserves typed skipped nominal expressions``
        (scenario: string, self: bool)
        =
        let name =
            if self then "Self"
            elif scenario = "applied" then "Owner[T]"
            else "Owner"

        let target = if scenario = "applied" then "[T] Owner[T]" else " Owner"

        let declaration, expression =
            match scenario with
            | "method" -> "struct Owner { func Read(): bool { return true; } }", $"{name}.Read()"
            | "generic" -> "struct Owner { func Read[T](): bool { return true; } }", $"{name}.Read[i32]()"
            | "applied" -> "struct Owner[T] { func Read(): bool { return true; } }", $"{name}.Read()"
            | _ -> "enum Owner { A } func Accept(Owner value): bool { return true; }", $"Accept({name}.A)"

        let program =
            Helpers.bind
                $"module Main; {declaration} interface Policy {{ const Value: bool; }} conform{target} to Policy {{ const Value: bool = true or {expression}; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let value =
            program.Module.Conformances.Head.AssociatedConsts |> List.exactlyOne |> snd

        Assert.Equal(BoundBooleanConstant true, value.Kind)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("i32", "1 / 0", "SEM323")>]
    [<InlineData("i32", "1 % 0", "SEM323")>]
    [<InlineData("i32", "-2147483648 / -1", "SEM323")>]
    [<InlineData("i64", "-9223372036854775808 % -1", "SEM323")>]
    [<InlineData("u8", "0 - 1", "SEM323")>]
    [<InlineData("u16", "65535 + 1", "SEM323")>]
    [<InlineData("u32", "4294967296", "SEM006")>]
    [<InlineData("usize", "18446744073709551615 + 1", "SEM323")>]
    [<InlineData("bool", "false and 1", "SEM021")>]
    [<InlineData("bool", "false and Missing", "SEM015")>]
    [<InlineData("bool", "Read()", "SEM322")>]
    member _.``associated scalar expressions reject invalid defaults and supplies``
        (typeName: string, expression: string, expected: string)
        =
        for defaulted in [ false; true ] do
            let declaration, supplied =
                if defaulted then
                    $" = {expression}", $"const Value: {typeName} = " + (if typeName = "bool" then "true;" else "1;")
                else
                    "", $"const Value: {typeName} = {expression};"

            let source =
                $"module Main; func Read(): bool {{ return true; }} interface Policy {{ const Value: {typeName}{declaration}; }} struct Owner {{}} conform Owner to Policy {{ {supplied} }} export func Main(): i32 {{ return 42; }}"

            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
            | Ok _ -> failwith "invalid associated initializer was admitted"

    [<Theory; InlineData("Self"); InlineData("Owner"); Trait("Category", "SemanticCore")>]
    member _.``associated initializer concrete Self rejects recursive selected value``(name: string) =
        match
            Helpers.bind
                $"module Main; interface Policy {{ const Value: i32; }} struct Owner {{}} conform Owner to Policy {{ const Value: i32 = {name}.Value; }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM325" && value.Stage = "binding")
        | Ok _ -> failwith "recursive associated member was admitted on the conformance target"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "SEM097")>]
    [<InlineData("const Value: i32;", "SEM097")>]
    [<InlineData("const Value: bool = 42;", "SEM327")>]
    [<InlineData("const Value: i32 = 1; const Value: i32 = 2;", "SEM115")>]
    member _.``associated scalar expressions retain required declarations``(supplied: string, expected: string) =
        match
            Helpers.bind
                $"module Main; interface Policy {{ const Value: i32; }} struct Owner {{}} conform Owner to Policy {{ {supplied} }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "invalid associated declaration was admitted"

    [<Theory;
      InlineData("true or Read()", true);
      InlineData("false and Read()", false);
      InlineData("false and (1 / 0 == 0)", false);
      Trait("Category", "SemanticCore")>]
    member _.``associated scalar expressions preserve typed short circuit``(expression: string, expected: bool) =
        let program =
            Helpers.bind
                $"module Main; func Read(): bool {{ return true; }} interface Policy {{ const Value: bool = {expression}; }} struct Owner {{}} conform Owner to Policy; export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let value =
            program.Module.Conformances.Head.AssociatedConsts |> List.exactlyOne |> snd

        Assert.Equal(BoundBooleanConstant expected, value.Kind)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``associated scalar expressions share the module work budget``() =
        let declarations =
            [ 0..4095 ]
            |> List.map (fun index -> $"const Value{index}: i32 = 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1;")
            |> String.concat " "

        match
            Helpers.bind $"module Main; interface Policy {{ {declarations} }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM324")
        | Ok _ -> failwith "associated defaults reset the module constant budget"

    [<Theory;
      InlineData("type");
      InlineData("missing");
      InlineData("unit");
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``associated scalar expressions authenticate required slot values``(scenario: string) =
        let source =
            "module Main; interface Policy { const Value: i32 = 42; } struct Owner {} conform Owner to Policy; export func Main(): i32 { return 42; }"

        let program = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        let verified = Hir.verify builtins hir |> Helpers.get
        Assert.Single(hir.Conformances) |> ignore

        let forged =
            { hir with
                Interfaces =
                    hir.Interfaces
                    |> List.map (fun interface' ->
                        if scenario = "unit" then
                            { interface' with
                                AssociatedConsts = [ "Value", builtins.Unit, None ] }
                        else
                            interface')
                Conformances =
                    hir.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedConsts =
                                if scenario = "missing" then
                                    []
                                else
                                    conformance.AssociatedConsts
                                    |> List.map (fun value ->
                                        { value with
                                            Type = if scenario = "unit" then builtins.Unit else builtins.Bool
                                            Kind =
                                                if scenario = "unit" then
                                                    HirUnitConstant
                                                else
                                                    HirBooleanConstant true }) }) }

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR022", message)
        | Ok _ -> failwith "invalid associated HIR value was admitted"

        let forge (body: UncheckedMir) =
            Assert.Single(body.Conformances) |> ignore

            { body with
                Interfaces =
                    body.Interfaces
                    |> List.map (fun interface' ->
                        if scenario = "unit" then
                            { interface' with
                                AssociatedConsts = [ "Value", builtins.Unit, None ] }
                        else
                            interface')
                Conformances =
                    body.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedConsts =
                                if scenario = "missing" then
                                    []
                                else
                                    conformance.AssociatedConsts
                                    |> List.map (fun value ->
                                        { value with
                                            Type = if scenario = "unit" then builtins.Unit else builtins.Bool
                                            Kind =
                                                if scenario = "unit" then
                                                    MirUnitConstant
                                                else
                                                    MirBooleanConstant true }) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge (Pipeline.lower builtins verified) with
        | Error message -> Assert.Contains("MIR027", message)
        | Ok _ -> failwith "invalid associated generic MIR value was admitted"

    // Specialization removes static interfaces and their constants before CodegenReady.

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``associated scalar expressions reject pending defaults before ordinary bodies``() =
        match
            Helpers.bind
                "module Main; interface Policy { const First: i32 = 1 / 0; const Second: i32 = 1 / 0; } struct Owner {} conform Owner to Policy { const First: i32 = 42; const Second: i32 = 42; } export func Main(): i32 { return Missing; }"
        with
        | Error diagnostics ->
            Assert.Equal(2, diagnostics |> List.filter (fun value -> value.Id = "SEM323") |> List.length)
            Assert.DoesNotContain(diagnostics, fun value -> value.Id = "SEM015")
        | Ok _ -> failwith "invalid pending defaults reached ordinary body binding"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``associated scalar expressions retain dependent default refusal``() =
        match
            Helpers.bind
                "module Main; interface Valued { type Item; const Value: Self.Item = 42; } struct Owner {} conform Owner to Valued { type Item = i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM327")
        | Ok _ -> failwith "dependent default was normalized before type substitution"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``inherent constants resolve their semantic owner through aliases``() =
        let artifact =
            build
                "module Main; const Seed = 21; struct Answer { const Value = Seed * 2; } struct Other { const Value = 17; } type Alias = Answer; export func Main(): i32 { if Other.Value != 17 { return 1; } return Alias.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("struct Owner { const Value: i32 = 42; }")>]
    [<InlineData("view struct Owner { const Value: i32 = 42; }")>]
    [<InlineData("enum Owner { First, const Value: i32 = 42; }")>]
    [<InlineData("union Owner { First, const Value: i32 = 42; }")>]
    [<InlineData("opaque Owner: i32 { const Value: i32 = 42; }")>]
    [<InlineData("struct Owner { const Value = Other.Value + 1; } struct Other { const Value = 41; }")>]
    [<InlineData("const Value = Owner.Value; struct Owner { const Value = 42; }")>]
    member _.``inherent constants share nominal owner admission``(declaration: string) =
        let artifact =
            build $"module Main; {declaration} export func Main(): i32 {{ return Owner.Value; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("struct Owner { const Value = Owner.Value; }", "SEM325")>]
    [<InlineData("const Value = Owner.Value; struct Owner { const Value = Value; }", "SEM325")>]
    [<InlineData("struct Owner { const Value: u8 = 255 + 1; }", "SEM323")>]
    [<InlineData("struct Owner { const Value = 1; const Value = 2; }", "SEM326")>]
    [<InlineData("struct Owner { i32 Value; const Value = 2; }", "SEM326")>]
    [<InlineData("struct Owner { func Value(): i32 { return 1; } const Value = 2; }", "SEM326")>]
    [<InlineData("enum Owner { Value, const Value = 2; }", "SEM326")>]
    [<InlineData("struct Owner { export const Value = 2; }", "SEM328")>]
    [<InlineData("struct Owner { @pure const Value = 2; }", "SYN192")>]
    [<InlineData("flags enum Owner { First, const Value: i32 = 42; }", "SEM067")>]
    member _.``inherent constants reject invalid owners and dependencies``(declaration: string, expected: string) =
        match Helpers.bind $"module Main; {declaration} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "invalid inherent constant was admitted"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``inherent constants retain runtime name precedence``() =
        let artifact =
            build
                "module Main; struct Owner { const Value = 17; } struct Holder { i32 Value; } export func Main(): i32 { let Owner = Holder { Value: 42 }; return Owner.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``indexed receiver calls preserve runtime name precedence``(sameNamedType: bool) =
        let declaration = if sameNamedType then "struct Owner[T] { T Value; }" else ""

        let artifact =
            build
                $"module Main; {declaration} struct Holder {{ i32 Value; func Read(self): i32 {{ return self.Value; }} }} export func Main(): i32 {{ let Owner = [Holder {{ Value: 42 }}; 1]; return Owner[0].Read(); }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic receiver calls preserve runtime name precedence``(explicitArguments: bool) =
        let call =
            if explicitArguments then
                "Owner.Read[i32](42)"
            else
                "Owner.Read(42)"

        let source =
            $"module Main; struct Owner {{ func Read[T](T value): T {{ return value; }} }} struct Holder {{ i32 Value; func Read[T](self, T value): T {{ return value; }} }} export func Main(): i32 {{ let Owner = Holder {{ Value: 1 }}; return {call}; }}"

        if explicitArguments then
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM031")
            | Ok _ -> failwith "unsupported explicit value-call syntax selected a shadowed static member"
        else
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local constants normalize earlier scalar declarations``() =
        let bound =
            Helpers.bind
                "module Main; export func Main(): i32 { const Seed: i32 = 21; const Answer = Seed * 2; return Answer; }"
            |> Helpers.get

        let function' =
            bound.Module.Functions |> List.find (fun value -> value.Name = "Main")

        match function'.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] -> ()
        | other -> failwithf "local constants emitted runtime statements: %A" other

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("const Answer = Answer + 41; return Answer;")>]
    [<InlineData("{ const Value = 1; } const Value = 42; return Value;")>]
    [<InlineData("if true { const Value = 1; } else { const Value = 2; } const Value = 42; return Value;")>]
    [<InlineData("var again = false; while again { const Value = 1; again = false; } const Value = 42; return Value;")>]
    [<InlineData("const Value = 42; let work: scoped func(): i32 = [] || Value; return work();")>]
    [<InlineData("let work: scoped func(): i32 = [] || { const Value = 41; return Value; }; let prior = work(); const Value = 42; return Value + prior - 41;")>]
    [<InlineData("const Value = 11; let work: scoped func(i32): i32 = [] |Value| Value; return work(42);")>]
    [<InlineData("const Value = 42; let work: scoped func(i32): i32 = [] |Value| Value; let result = work(1); return Value + result - 1;")>]
    [<InlineData("{ const Answer = 19; } return Answer * 42;")>]
    member _.``local constants respect blocks and closure scopes``(body: string) =
        let artifact =
            build $"module Main; const Answer = 1; export func Main(): i32 {{ {body} }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Value = parameter; return Value;", "SEM322")>]
    [<InlineData("let runtime = 42; const Value = runtime; return Value;", "SEM322")>]
    [<InlineData("const Value = Read(); return Value;", "SEM322")>]
    [<InlineData("const Value = Later; const Later = 42; return Value;", "SEM015")>]
    [<InlineData("const Value = Next; const Next = Value; return Value;", "SEM015")>]
    [<InlineData("const Value = 1; const Value = 2; return Value;", "SEM011")>]
    [<InlineData("const Value = 1; let Value = 2; return Value;", "SEM011")>]
    [<InlineData("let Value = 1; const Value = 2; return Value;", "SEM011")>]
    [<InlineData("const parameter = 1; return parameter;", "SEM011")>]
    [<InlineData("const Value = 1; { const Value = 2; } return Value;", "SEM011")>]
    [<InlineData("{ const Hidden = 42; } return Hidden;", "SEM015")>]
    [<InlineData("if parameter == 0 { const Hidden = 42; } else { return Hidden; } return 0;", "SEM015")>]
    [<InlineData("let work: scoped func(): i32 = [] || { const Hidden = 42; return Hidden; }; return Hidden;", "SEM015")>]
    [<InlineData("const Value: u8 = 255 + 1; return 0;", "SEM323")>]
    [<InlineData("const Value: i32 = true; return 0;", "SEM327")>]
    [<InlineData("const Value = 42; let work: scoped func(i32): i32 = [] |Value| { const Copy = Value; return Copy; }; return work(17);",
                 "SEM322")>]
    member _.``local constants reject runtime dependencies and scope leaks``(body: string, expected: string) =
        let source =
            $"module Main; func Read(): i32 {{ return 42; }} func Probe(i32 parameter): i32 {{ {body} }} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> failwith "invalid local constant was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local constant declarations share a finite evaluation budget``() =
        let declarations =
            [ 0..4095 ]
            |> List.map (fun index -> $"const Value{index} = 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1;")
            |> String.concat " "

        match Helpers.bind $"module Main; export func Main(): i32 {{ {declarations} return 42; }}" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM324")
        | Ok _ -> failwith "local declaration count reset the constant evaluation budget"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Cleanup"); Trait("Category", "Native")>]
    [<InlineData("return action();", true)>]
    [<InlineData("42; return action();", false)>]
    [<InlineData("return Answer;", false)>]
    member _.``erased constants preserve immediate closure discharge``(suffix: string, accepted: bool) =
        let source =
            $"module Main; type Work = scoped func take(): i32; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; let action: Work = [take resource] || Consume(take resource); const Answer = 42; {suffix} }}"

        if accepted then
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        else
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM321")
            | Ok _ -> failwith "constant declaration discharged a runtime closure obligation"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``local constant short circuit emits no runtime reads or calls``() =
        let source =
            "module Main; func Bump(change i32 value): bool { value = value + 1; return false; } export func Main(): i32 { let runtime = false; var value = 42; const No = false and runtime; const Yes = true or Bump(change value); if No or not Yes { return 0; } return value; }"

        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Cleanup")>]
    member _.``local constant short circuit retains ownership join checks``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Consume(take Resource resource): bool { resource.Close(); return true; } export func Main(): i32 { use resource = Resource { Value: 42 }; const Skipped = false and Consume(take resource); let value = resource.Value; resource.Close(); return value; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM169")
        | Ok _ -> failwith "erased initializer bypassed the existing resource join refusal"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical mutable merge stays aligned after erased constants``() =
        let source =
            "module Main; export func Main(): i32 { const First = 1; First; const Answer = 42; var value = 0; if true { value = Answer; } else { value = 9; } return value; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let fix =
            Assert.Single(report.Fixes |> List.filter (fun value -> value.Id = "CAN005"))

        Assert.Equal("let value = match true { true => Answer, false => 9, };", fix.Replacement)

        let result =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix |> Helpers.get

        let rewritten = Encoding.UTF8.GetString result
        Assert.Contains("const Answer = 42; let value", rewritten)
        let artifact = build rewritten
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Answer = Later * 2; const Later: i32 = 21;", "i32", "42")>]
    [<InlineData("const Answer: i64 = -9223372036854775808 + 2;", "i64", "-9223372036854775806")>]
    [<InlineData("const Answer: u32 = 4294967295 - 5;", "u32", "4294967290")>]
    [<InlineData("const Answer: bool = false and (1 / 0 == 0);", "bool", "False")>]
    [<InlineData("const Answer: bool = true or (1 / 0 == 0);", "bool", "True")>]
    [<InlineData("const Answer: u8 = 255;", "u8", "255")>]
    [<InlineData("const Answer: u16 = 65535;", "u16", "65535")>]
    [<InlineData("const Answer: usize = 18446744073709551615;", "usize", "18446744073709551615")>]
    member _.``module constants evaluate named scalar dependencies``
        (declarations: string, resultType: string, expected: string)
        =
        let context = Helpers.semanticContext ()

        let bound =
            Helpers.parse
                $"module Main; {declarations} func Value(): {resultType} {{ return Answer; }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Helpers.get

        let value = bound.Functions |> List.find (fun function' -> function'.Name = "Value")

        match value.Body.Statements with
        | [ BoundReturn(_, expression, _) ] ->
            let actual =
                match expression.Kind with
                | BoundInt32Constant value -> string value
                | BoundInt64Constant value -> string value
                | BoundUnsignedConstant value -> string value
                | BoundBooleanConstant value -> string value
                | other -> failwithf "constant was not normalized: %A" other

            Assert.Equal(expected, actual)
        | statements -> failwithf "unexpected constant consumer: %A" statements

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Answer: i32 = 2147483647 + 1;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: u8 = 0 - 1;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: i64 = -9223372036854775808 / -1;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: i64 = -9223372036854775808 % -1;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: i32 = 1 / 0;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: i32 = 1 % 0;", "SEM323", "const-evaluation")>]
    [<InlineData("const Answer: bool = 1;", "SEM327", "binding")>]
    [<InlineData("const Answer = Later; const Later = Answer;", "SEM325", "binding")>]
    [<InlineData("const Answer = 1; const Answer = 2;", "SEM326", "binding")>]
    [<InlineData("const Main = 1;", "SEM326", "binding")>]
    [<InlineData("const Answer = 1; interface Answer {}", "SEM326", "binding")>]
    [<InlineData("const Answer = 1; type Answer = i32;", "SEM326", "binding")>]
    [<InlineData("const Answer = local; func Value(i32 local): i32 { return Answer; }", "SEM015", "binding")>]
    [<InlineData("const Answer = Compute(); func Compute(): i32 { return 42; }", "SEM322", "const-evaluation")>]
    member _.``module constants reject invalid evaluation at its owner``
        (declarations: string, expected: string, stage: string)
        =
        match Helpers.bind $"module Main; {declarations} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected && diagnostic.Stage = stage)
        | Ok _ -> failwith "invalid constant was admitted"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``module constants cache failed dependency graphs``() =
        let declarations =
            [ "const C0 = Missing;"
              for index in 1..30 do
                  $"const C{index} = C{index - 1} + C{index - 1};" ]
            |> String.concat " "

        match Helpers.bind $"module Main; {declarations} export func Main(): i32 {{ return 42; }}" with
        | Error diagnostics ->
            Assert.Equal(31, diagnostics.Length)
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal("SEM015", diagnostic.Id))
        | Ok _ -> failwith "failed constant dependencies were admitted"

    [<Theory;
      InlineData(128, false);
      InlineData(128, true);
      InlineData(129, false);
      InlineData(129, true);
      Trait("Category", "SemanticCore")>]
    member _.``module constants bound dependency depth``(count: int, arithmetic: bool) =
        let operation = if arithmetic then " + 0" else ""
        let annotation = if arithmetic then ": i32" else ""

        let declarations =
            [ for index in 0 .. count - 2 do
                  $"const C{index}{annotation} = C{index + 1}{operation};"
              $"const C{count - 1} = 42;" ]
            |> String.concat " "

        match Helpers.bind $"module Main; {declarations} export func Main(): i32 {{ return C0; }}" with
        | Error diagnostics when count > 128 ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM324" && diagnostic.Stage = "binding")
        | Ok program when count = 128 ->
            let first = program.Module.Constants |> List.find (fun value -> value.Name = "C0")
            Assert.Equal(BoundInt32Constant 42, first.Value.Kind)
        | other -> failwithf "unexpected constant dependency boundary result: %A" other

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore")>]
    member _.``module constants bound typed evaluation work``(deep: bool) =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let literal =
            { Kind = BoundBooleanConstant true
              Type = builtins.Bool
              Origin = { Start = 0; Length = 1 } }

        let budget = Meta.constantBudget ()
        let evaluate = Meta.evaluateConstant budget builtins (SourceFileId.create 1)

        let result =
            if deep then
                [ 1..130 ]
                |> List.fold
                    (fun (value: BoundExpression) _ ->
                        { value with
                            Kind = BoundUnary(BoundNot, value) })
                    literal
                |> evaluate
            else
                for _ in 1..65536 do
                    evaluate literal |> Helpers.get |> ignore

                evaluate literal

        match result with
        | Error diagnostic ->
            Assert.Equal("SEM324", diagnostic.Id)
            Assert.Equal("const-evaluation", diagnostic.Stage)
        | Ok _ -> failwith "typed evaluation exceeded its finite budget"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``module constants preserve parameter shadowing``() =
        let bound =
            Helpers.bind
                "module Main; const Answer = 42; func Value(i32 Answer): i32 { return Answer; } export func Main(): i32 { return Value(1); }"
            |> Helpers.get

        let value =
            bound.Module.Functions |> List.find (fun function' -> function'.Name = "Value")

        match value.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundLocal _ }, _) ] -> ()
        | statements -> failwithf "parameter lost precedence: %A" statements

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("i32")>]
    [<InlineData("i64")>]
    member _.``signed negation preserves operand width and values``(width: string) =
        let minimum =
            if width = "i64" then
                "9223372036854775808"
            else
                "2147483648"

        let maximum =
            if width = "i64" then
                "9223372036854775807"
            else
                "2147483647"

        let artifact =
            build
                $"module Main; func Negate({width} value): {width} {{ return -value; }} func Literal(): {width} {{ return -42; }} func Minimum(): {width} {{ return -{minimum}; }} export func Main(): i32 {{ let value: {width} = 42; if Negate(value) != Literal() {{ return 1; }} if Negate(Literal()) != value {{ return 2; }} let zero: {width} = 0; if Negate(zero) != zero {{ return 3; }} let maximum: {width} = {maximum}; if Minimum() + maximum != -1 {{ return 4; }} return 42; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("i32")>]
    [<InlineData("i64")>]
    member _.``signed negation observes Copy views``(width: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; func Negate(View[{width}] value): {width} {{ return -value; }} func Run(in: Allocator storage): i32 fails AllocError {{ var value = Box[{width}].Create(-42); if Negate(value.Get()) == 42 {{ return 42; }} return 1; }} export func Main(in: Allocator storage): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("i32", "2147483648")>]
    [<InlineData("i64", "9223372036854775808")>]
    [<InlineData("i32", "-2147483649")>]
    [<InlineData("i64", "-9223372036854775809")>]
    member _.``signed literal boundaries reject out of range values``(width: string, literal: string) =
        match
            Helpers.bind
                $"module Main; func Invalid(): {width} {{ return {literal}; }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM006")
        | Ok _ -> failwith "out-of-range signed literal was admitted"

    [<Fact; Trait("Category", "MIR")>]
    member _.``signed negation verifies width and dedicated Panic control``() =
        let source =
            "module Main; export func Negate(i64 value): i64 { return -value; } export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, ({ Kind = HirUnary(HirNegate, operand) } as value), origin) ->
                                        changed <- true

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind =
                                                    HirUnary(
                                                        HirNegate,
                                                        { operand with
                                                            Kind = HirInt32Constant 1
                                                            Type = builtins.I32 }
                                                    ) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        match Hir.verify builtins forgedHir with
        | Error _ -> ()
        | Ok _ -> failwith "mixed-width negation reached MIR"

        Assert.True(changed)

        let verified = Helpers.codegenReadySource source

        for raw in [ false; true ] do
            let mutable changed = false

            let verified =
                if raw then
                    Helpers.codegenReadySource
                        "module Main; export func Value(i64 value): i64 { if value == 0 { panic; } return value; } export func Main(): i32 { return 42; }"
                else
                    verified

            let forge (body: UncheckedMir) =
                { body with
                    Functions =
                        body.Functions
                        |> List.map (fun function' ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirCheckedBinary(zero,
                                                                       MirSubtract,
                                                                       operand,
                                                                       resultType,
                                                                       success,
                                                                       panic) ->
                                                        changed <- true

                                                        MirCheckedBinary(
                                                            { zero with Kind = MirInt32Constant 0 },
                                                            MirSubtract,
                                                            operand,
                                                            resultType,
                                                            success,
                                                            panic
                                                        )
                                                    | MirReturn({ Kind = MirLoadLocal _ } as value) when raw ->
                                                        changed <- true

                                                        MirReturn
                                                            { value with
                                                                Kind = MirUnary(MirNegate, value) }
                                                    | terminator -> terminator) }) }) }

            match Pipeline.tryAdmitCodegenReadyUnchecked forge verified with
            | Error problem ->
                if raw then
                    Assert.Contains("MIR015", problem)
                else
                    Assert.DoesNotContain("MIR064", problem)
            | Ok _ -> failwith "malformed negation reached codegen"

            Assert.True(changed)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("u8")>]
    [<InlineData("u16")>]
    [<InlineData("u32")>]
    [<InlineData("usize")>]
    [<InlineData("bool")>]
    member _.``negation rejects non signed operands``(typeName: string) =
        match
            Helpers.bind
                $"module Main; func Invalid({typeName} value): {typeName} {{ return -value; }} export func Main(): i32 {{ return 42; }}"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM016")
        | Ok _ -> failwith "non-signed negation was admitted"

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let values = [Mark(change x), x + 1]; if values[0] != 42 { return 1; } if values[1] != 43 { return 2; }")>]
    [<InlineData("let values = [x, Mark(change x)]; if values[0] != 41 { return 1; } if values[1] != 42 { return 2; }")>]
    [<InlineData("let values = (Mark(change x), x + 1); if values.0 != 42 { return 1; } if values.1 != 43 { return 2; }")>]
    [<InlineData("let values = (x, Mark(change x)); if values.0 != 41 { return 1; } if values.1 != 42 { return 2; }")>]
    [<InlineData("let values = [Set(change x), x + 1]; if values[0] != 42 { return 1; } if values[1] != 43 { return 2; }")>]
    [<InlineData("let values = (Token { Value: Set(change x) }, x + 1); if values.0.Value != 42 { return 1; } if values.1 != 43 { return 2; }")>]
    [<InlineData("let values = (Token { Value: x }, Mark(change x)); if values.0.Value != 41 { return 1; } if values.1 != 42 { return 2; }")>]
    [<InlineData("if First(41, 42) != 41 { return 1; }")>]
    [<InlineData("if Borrow(Token { Value: 41 }) != 2 { return 1; }")>]
    [<InlineData("if FieldFirst(41, 42) != 41 { return 1; }")>]
    [<InlineData("let values = Pair { First: Mark(change x), Second: x + 1 }; if values.First != 42 { return 1; } if values.Second != 43 { return 2; }")>]
    [<InlineData("let values = Pair { First: x, Second: Mark(change x) }; if values.First != 41 { return 1; } if values.Second != 42 { return 2; }")>]
    [<InlineData("if Check(Mark(change x), x + 1, 42, 43) != 42 { return 3; }")>]
    [<InlineData("if Check(x, Mark(change x), 41, 42) != 42 { return 3; }")>]
    [<InlineData("if TakeFirst(x, Mark(change x)) != 42 { return 3; }")>]
    [<InlineData("if x + Mark(change x) != 83 { return 3; }")>]
    [<InlineData("if Mark(change x) - Mark(change x) - 1 != -2 { return 3; } if x != 43 { return 4; }")>]
    [<InlineData("if Generic(1) != 42 { return 3; } if Generic(true) != 42 { return 4; }")>]
    [<InlineData("let first = Mark(change x); let second = x + 1; if Check(first, second, 42, 43) != 42 { return 3; }")>]
    [<InlineData("let first = x; let second = Mark(change x); if Check(first, second, 41, 42) != 42 { return 3; }")>]
    member _.``expression operands preserve source order and snapshots``(body: string) =
        let artifact =
            build
                $"""module Main;
struct Pair {{ i32 First; i32 Second; }}
@move_only struct Token {{ i32 Value; }}
struct Holder[T] {{ T Value; }}
func ReplaceField[T](change Holder[T] current, T next): i32 {{ current = Holder[T] {{ Value: next }}; return 1 + 1; }}
func FieldFirst[T](T initial, T next): T
{{
    var current = Holder[T] {{ Value: initial }};
    return Select(current.Value, ReplaceField(change current, next));
}}
func Replace[T](change T current, T next): i32 {{ current = next; return 1 + 1; }}
func Select[T](T first, i32 ignored): T {{ return first; }}
func Observe[T](T first, i32 second): i32 {{ return second; }}
func Borrow[T](T value): i32 {{ return Observe(value, 1 + 1); }}
func First[T](T initial, T next): T
{{
    var current = initial;
    return Select(current, Replace(change current, next));
}}
func Mark(change i32 x): i32 {{ x = x + 1; return x; }}
func Set(change i32 x): i32 [noalloc, no_panic, no_trap] {{ x = 42; return x; }}
func TakeFirst(take i32 first, i32 second): i32
{{
    if first != 41 {{ return 1; }}
    if second != 42 {{ return 2; }}
    return 42;
}}
func Generic[T](T unused): i32
{{
    var x = 41;
    let values = [x, Mark(change x)];
    if values[0] != 41 {{ return 1; }}
    if values[1] != 42 {{ return 2; }}
    return 42;
}}
func Check(i32 first, i32 second, i32 expectedFirst, i32 expectedSecond): i32
{{
    if first != expectedFirst {{ return 1; }}
    if second != expectedSecond {{ return 2; }}
    return 42;
}}
export func Main(): i32 {{ var x = 41; {body} return 42; }}
"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(0)>]
    [<InlineData(1)>]
    member _.``Copy collection operands snapshot before later mutation``(collection: int) =
        let sources =
            [ "module Main; func Select([i32; 1] first, i32 ignored): i32 { return first[0]; } func Mutate(change [i32; 1] values): i32 { values = [42]; return 0 + 0; } export func Main(): i32 { var values = [41]; let first = Select(values, Mutate(change values)); if first != 41 { return 1; } if values[0] != 42 { return 2; } return 42; }"
              "module Main; func Ignore() { return; } func Select(SmallList[i32, 1] first, i32 ignored): usize { return first.Count(); } func Mutate(change SmallList[i32, 1] values): i32 { values.Add(42) catch { _ => Ignore(), }; return 0 + 0; } export func Main(): i32 { var values = SmallList[i32, 1].Create(); let first = Select(values, Mutate(change values)); if first != 0 { return 1; } if values.Count() != 1 { return 2; } return 42; }" ]

        let root = Helpers.tempKernelSourcePackage sources[collection]

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Copy intrinsic receivers precede their later operands``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Index(change StringView text): usize { text = \"B\"; return 0 + 0; } func Read(): Option[u8] { var text = \"A\"; return text.GetByteChecked(Index(change text)); } func CheckByte(u8 byte): i32 { if byte == 65 { return 42; } return 1; } export func Main(): i32 { return match Read() { .None => 0, .Some(byte) => CheckByte(byte), }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``List Add evaluates its payload before reservation``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; func Probe(List[i32] values): i32 [noalloc, no_panic, no_trap] { if values.Capacity() == 0 { return 42; } return 1; } func Ignore(Rejected[i32,AllocError] failure) { return; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(0); values.Add(Probe(values)) catch { failure => Ignore(failure), }; return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``ordinary integer operators are checked across admitted widths``() =
        let source =
            "module Main; func Ops(i32 left, i32 right): i32 { let added = left + right; let restored = added - right; let multiplied = restored * 2; let divided = multiplied / 2; let remainder = divided % 5; if remainder != 2 { return 0; } return divided; } func I64(i64 left, i64 right): i64 { return left + right; } func U8(u8 left, u8 right): u8 { return left + right; } func U16(u16 left, u16 right): u16 { return left + right; } func U32(u32 left, u32 right): u32 { return left + right; } func USize(usize left, usize right): usize { return left + right; } export func Main(): i32 { if I64(20, 22) != 42 { return 0; } if U8(20, 22) != 42 { return 0; } if U16(20, 22) != 42 { return 0; } if U32(20, 22) != 42 { return 0; } if USize(20, 22) != 42 { return 0; } return Ops(42, 2); }"

        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for intrinsic in
            [ "llvm.sadd.with.overflow.i32"
              "llvm.sadd.with.overflow.i64"
              "llvm.uadd.with.overflow.i8"
              "llvm.uadd.with.overflow.i16"
              "llvm.uadd.with.overflow.i32"
              "llvm.uadd.with.overflow.i64"
              "llvm.ssub.with.overflow.i32"
              "llvm.smul.with.overflow.i32" ] do
            Assert.Contains(intrinsic, artifact.LlvmText)

        Assert.Contains("sdiv i32", artifact.LlvmText)
        Assert.Contains("srem i32", artifact.LlvmText)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value: i32 = 2147483647; let ignored = value + 1;")>]
    [<InlineData("let value: u8 = 255; let ignored = value + 1;")>]
    [<InlineData("let value: u16 = 0; let ignored = value - 1;")>]
    [<InlineData("let value: i64 = 3037000500; let ignored = value * value;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value / zero;")>]
    [<InlineData("let value: u32 = 1; let zero: u32 = 0; let ignored = value / zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum / -1;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = -minimum;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value % zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum % -1;")>]
    [<InlineData("let byte: u8 = 0; let ignored = [250 + 10, byte];")>]
    [<InlineData("let byte: u8 = 0; let ignored = [(250 + 10) - 10, byte];")>]
    member _.``exceptional arithmetic exits through controlled Panic``(operation: string) =
        let artifact =
            build $"module Main; export func Main(): i32 {{ {operation} return 0; }}"

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "NumericConversion")>]
    member _.``checked integer matrix rejects every non-exact boundary family natively``() =
        let source =
            """module Main;
import Std.Kernel.{NumericConversionError,TryFrom};
func Checked[T,S](S value): T fails NumericConversionError requires T: TryFrom[S] { return T.TryFrom(value); }
func Next(change i32 calls): i32 { calls = calls + 1; return 42; }
export func Main(): i32 {
    let i32Negative: i32 = -1;
    let i64Negative: i64 = -1;
    let overI32: i64 = 2147483648;
    let u16OverU8: u16 = 256;
    let u32OverI32: u32 = 2147483648;
    let u32OverU8: u32 = 256;
    let u32OverU16: u32 = 65536;
    let usizeOverI32: usize = 2147483648;
    let usizeOverI64: usize = 9223372036854775808;
    let usizeOverU8: usize = 256;
    let usizeOverU16: usize = 65536;
    let usizeOverU32: usize = 4294967296;
    let a01: u8 = Checked(i32Negative) catch { .OutOfRange => 42, };
    let a02: u16 = Checked(i32Negative) catch { .OutOfRange => 42, };
    let a03: u32 = Checked(i32Negative) catch { .OutOfRange => 42, };
    let a04: usize = Checked(i32Negative) catch { .OutOfRange => 42, };
    let a05: i32 = Checked(overI32) catch { .OutOfRange => 42, };
    let a06: u8 = Checked(i64Negative) catch { .OutOfRange => 42, };
    let a07: u16 = Checked(i64Negative) catch { .OutOfRange => 42, };
    let a08: u32 = Checked(i64Negative) catch { .OutOfRange => 42, };
    let a09: usize = Checked(i64Negative) catch { .OutOfRange => 42, };
    let a10: u8 = Checked(u16OverU8) catch { .OutOfRange => 42, };
    let a11: i32 = Checked(u32OverI32) catch { .OutOfRange => 42, };
    let a12: u8 = Checked(u32OverU8) catch { .OutOfRange => 42, };
    let a13: u16 = Checked(u32OverU16) catch { .OutOfRange => 42, };
    let a14: i32 = Checked(usizeOverI32) catch { .OutOfRange => 42, };
    let a15: i64 = Checked(usizeOverI64) catch { .OutOfRange => 42, };
    let a16: u8 = Checked(usizeOverU8) catch { .OutOfRange => 42, };
    let a17: u16 = Checked(usizeOverU16) catch { .OutOfRange => 42, };
    let a18: u32 = Checked(usizeOverU32) catch { .OutOfRange => 42, };
    if a01 != 42 { return 1; } if a02 != 42 { return 2; }
    if a03 != 42 { return 3; } if a04 != 42 { return 4; }
    if a05 != 42 { return 5; } if a06 != 42 { return 6; }
    if a07 != 42 { return 7; } if a08 != 42 { return 8; }
    if a09 != 42 { return 9; } if a10 != 42 { return 10; }
    if a11 != 42 { return 11; } if a12 != 42 { return 12; }
    if a13 != 42 { return 13; } if a14 != 42 { return 14; }
    if a15 != 42 { return 15; } if a16 != 42 { return 16; }
    if a17 != 42 { return 17; } if a18 != 42 { return 18; }
    let i32U8Maximum: i32 = 255;
    let i64I32Maximum: i64 = 2147483647;
    let usizeU32Maximum: usize = 4294967295;
    let usizeI64Maximum: usize = 9223372036854775807;
    let s01: u8 = Checked(i32U8Maximum) catch { .OutOfRange => 0, };
    let s02: i32 = Checked(i64I32Maximum) catch { .OutOfRange => 0, };
    let s03: u32 = Checked(usizeU32Maximum) catch { .OutOfRange => 0, };
    let s04: i64 = Checked(usizeI64Maximum) catch { .OutOfRange => 0, };
    if s01 != 255 { return 19; }
    if s02 != 2147483647 { return 20; }
    if s03 != 4294967295 { return 21; }
    if s04 != 9223372036854775807 { return 22; }
    var calls = 0;
    let once: u8 = Checked(Next(change calls)) catch { .OutOfRange => 0, };
    let equalUnsigned: u32 = Checked(42) catch { .OutOfRange => 0, };
    let equalSigned: i32 = Checked(equalUnsigned) catch { .OutOfRange => 0, };
    if calls != 1 { return 23; }
    if once != 42 { return 24; }
    if equalSigned != 42 { return 25; }
    return 42;
}"""

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out multiline"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``reserved append permits no trap but exceeds no panic``() =
        let source ceiling =
            $"module Main; func Append(change List[i32] values) [{ceiling}] {{ values.AddReserved(42); }} export func Main(): i32 {{ return 42; }}"

        Helpers.bind (source "noalloc, no_trap") |> Helpers.get |> ignore

        match Helpers.bind (source "noalloc, no_panic, no_trap") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM309")
        | Ok _ -> failwith "reservation overflow exceeded a no_panic ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no panic ceiling rejects ordinary checked arithmetic``() =
        let source =
            "module Main; interface Safe { func Value(self): i32 [noalloc, no_panic, no_trap]; } struct Bad { func Value(self): i32 { return 40 + 2; } } conform Bad to Safe; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "checked arithmetic exceeded a no_panic ceiling"

    [<Fact; Trait("Category", "MIR")>]
    member _.``generic operand snapshots reject malformed definitions``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified =
            Helpers.parse
                "module Main; func Observe[T](T value, i32 ignored): i32 { return 42; } func Run[T](T value): i32 { return Observe(value, 1 + 1); } export func Main(): i32 { return Run(41); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        for malformed in [ 0; 1; 2 ] do
            let mutable changed = false

            let forge (body: UncheckedMir) =
                { body with
                    FunctionTemplates =
                        body.FunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Function =
                                    { template.Function with
                                        Blocks =
                                            template.Function.Blocks
                                            |> List.map (fun block ->
                                                { block with
                                                    Instructions =
                                                        block.Instructions
                                                        |> List.map (function
                                                            | MirSnapshotLocal(local, value) when
                                                                not changed
                                                                && (template.Parameters
                                                                    |> List.exists (fun parameter ->
                                                                        parameter.TypeId = value.Type))
                                                                ->
                                                                changed <- true

                                                                match malformed with
                                                                | 0 ->
                                                                    MirSnapshotLocal(
                                                                        local,
                                                                        { value with Kind = MirLoadLocal local }
                                                                    )
                                                                | 1 ->
                                                                    MirSnapshotLocal(
                                                                        local,
                                                                        { value with
                                                                            Kind =
                                                                                MirCall(
                                                                                    template.Function.FunctionId,
                                                                                    []
                                                                                ) }
                                                                    )
                                                                | _ -> MirDeclareLocal(local, false, value.Type)
                                                            | instruction -> instruction) }) } }) }

            match Pipeline.tryAdmitSemanticGenericUnchecked forge verified with
            | Error problem -> Assert.DoesNotContain("MIR064", problem)
            | Ok _ -> failwith "malformed generic snapshot was admitted"

            Assert.True(changed)

    [<Fact; Trait("Category", "MIR")>]
    member _.``operand snapshots must be initialized before their use``() =
        let verified =
            Helpers.codegenReadySource
                "module Main; func Mark(change i32 x): i32 { x = x + 1; return x; } export func Main(): i32 { var x = 41; let values = (x, Mark(change x)); return values.0; }"

        let mutable removed = false

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirSnapshotLocal(local, ({ Kind = MirLoadLocal _ } as value)) when
                                                    not removed
                                                    && not (
                                                        body.SourceLocals
                                                        |> List.contains (function'.FunctionId, local)
                                                    )
                                                    ->
                                                    removed <- true
                                                    MirEvaluate value
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge verified with
        | Error problem -> Assert.DoesNotContain("MIR064", problem)
        | Ok _ -> failwith "uninitialized operand snapshot reached codegen"

        Assert.True(removed)

    [<Fact; Trait("Category", "MIR")>]
    member _.``operand snapshot declarations precede initialization in CodegenReady``() =
        let verified =
            Helpers.codegenReadySource
                "module Main; func Observe(i32 first, i32 second) [noalloc, no_panic, no_trap] { return; } func Run(i32 value): i32 { Observe(value, 1); return 42; } export func Main(): i32 { return Run(41); }"

        let mutable changed = false

        let rec reorder instructions =
            match instructions with
            | (MirDeclareLocal(local, _, _) as declaration) :: (MirSnapshotLocal(target, _) as snapshot) :: use' :: rest when
                local = target && not changed
                ->
                changed <- true
                snapshot :: use' :: declaration :: rest
            | instruction :: rest -> instruction :: reorder rest
            | [] -> []

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions = reorder block.Instructions }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge verified with
        | Error problem -> Assert.DoesNotContain("MIR064", problem)
        | Ok _ -> failwith "snapshot initialized before declaration reached codegen"

        Assert.True(changed)

    [<Fact; Trait("Category", "MIR")>]
    member _.``reservation append requires mutable receiver authority``() =
        let source =
            "module Main; func Append(in: Allocator storage) fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); } export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable hirChanged = false

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, true, value, origin) ->
                                        hirChanged <- true
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        match Hir.verify builtins forgedHir with
        | Error _ -> ()
        | Ok _ -> failwith "immutable reservation receiver reached MIR"

        Assert.True(hirChanged)
        let mutable mirChanged = false

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirDeclareLocal(local, true, typeId) ->
                                                    mirChanged <- true
                                                    MirDeclareLocal(local, false, typeId)
                                                | instruction -> instruction) }) }) }

        match
            Helpers.codegenReadySource source
            |> Pipeline.tryAdmitCodegenReadyUnchecked forge
        with
        | Error problem -> Assert.DoesNotContain("MIR064", problem)
        | Ok _ -> failwith "immutable reservation receiver reached codegen"

        Assert.True(mirChanged)

    [<Fact; Trait("Category", "MIR")>]
    member _.``reservation append requires dedicated checked Panic control``() =
        let verified =
            Helpers.codegenReadySource
                "module Main; export func Append(change List[i32] values) { values.AddReserved(42); } export func Main(): i32 { return 42; }"

        let ready = Pipeline.value verified

        Assert.Contains(
            ready.Functions |> List.collect _.Blocks,
            fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, MirListAddReserved, _, _, _, _)) -> true
                | _ -> false
        )

        for raw in [ false; true ] do
            let forge (body: UncheckedMir) =
                { body with
                    Functions =
                        body.Functions
                        |> List.map (fun function' ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirCheckedBinary(left,
                                                                       MirListAddReserved,
                                                                       right,
                                                                       resultType,
                                                                       success,
                                                                       _) ->
                                                        if raw then
                                                            MirReturn
                                                                { Kind = MirBinary(left, MirListAddReserved, right)
                                                                  Type = resultType }
                                                        else
                                                            MirCheckedBinary(
                                                                left,
                                                                MirListAddReserved,
                                                                right,
                                                                resultType,
                                                                success,
                                                                success
                                                            )
                                                    | terminator -> terminator) }) }) }

            match Pipeline.tryAdmitCodegenReadyUnchecked forge verified with
            | Error problem ->
                Assert.DoesNotContain("MIR064", problem)

                if raw then
                    Assert.Contains("checked operation requires a checked terminator", problem)
            | Ok _ -> failwith "reservation append lost its dedicated Panic edge"

    [<Fact; Trait("Category", "MIR")>]
    member _.``inferred u8 arithmetic Panic runs armed use and defer cleanup``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Guard { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Run(): i32 { var marker = 0; use guard = Guard { Value: 1 }; defer { marker = 7; } let byte: u8 = 0; let values = [250 + 10, byte]; values; return 0; } export func Main(): i32 { return Run(); }"
            |> Pipeline.value

        let cleanupTarget = ready.Functions |> List.find _.IsCleanup |> _.FunctionId

        let deferTarget =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | MirStoreLocal(_, { Kind = MirInt32Constant 7 }) -> true
                    | _ -> false))
            |> _.FunctionId

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary _) -> true
                    | _ -> false))

        let blocks = run.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let starts =
            blocks.Values
            |> Seq.choose (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, _, _, _, _, panic)) -> Some panic
                | _ -> None)
            |> Seq.toList

        let rec callsOnPanicPath visiting target blockId =
            if Set.contains blockId visiting then
                false
            else
                let block = blocks[blockId]

                (block.Instructions
                 |> List.exists (function
                     | MirEvaluate { Kind = MirCall(candidate, _) } -> candidate = target
                     | _ -> false))
                || (match block.Terminator with
                    | Some(MirGoto next) -> callsOnPanicPath (Set.add blockId visiting) target next
                    | _ -> false)

        Assert.Contains(starts, callsOnPanicPath Set.empty cleanupTarget)
        Assert.Contains(starts, callsOnPanicPath Set.empty deferTarget)

    [<Fact; Trait("Category", "MIR")>]
    member _.``checked bounds Panic runs direct cleanup exactly once``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Guard { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Fixed(usize index): i32 { use guard = Guard { Value: 1 }; let values: [i32; 1] = [42]; return values[index]; } export func Prefix(usize count): usize { use guard = Guard { Value: 2 }; let values: [i32; 1] = [42]; let span = values.AsSpan(); return span.Prefix(count).Count(); } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let cleanupTarget = ready.Functions |> List.find _.IsCleanup |> _.FunctionId

        let cleanupCalls blocks start =
            let rec count visiting blockId =
                if Set.contains blockId visiting then
                    0
                else
                    let block = Map.find blockId blocks

                    let here =
                        block.Instructions
                        |> List.sumBy (function
                            | MirEvaluate { Kind = MirCall(target, _) } when target = cleanupTarget -> 1
                            | _ -> 0)

                    here
                    + (match block.Terminator with
                       | Some(MirGoto next) -> count (Set.add blockId visiting) next
                       | _ -> 0)

            count Set.empty start

        let checkedAccesses =
            ready.Functions
            |> List.collect (fun function' ->
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                function'.Blocks
                |> List.choose (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, operation, _, _, _, panic)) when
                        operation = MirFixedArrayIndex || operation = MirSpanPrefix
                        ->
                        Some(operation, cleanupCalls blocks panic)
                    | _ -> None))

        Assert.Equal<(MirBinaryOperator * int) list>(
            [ MirFixedArrayIndex, 1; MirSpanPrefix, 1 ],
            checkedAccesses |> List.sortBy (fst >> string)
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``checked Span Prefix preserves its exact source only on success``() =
        let verified =
            Helpers.codegenReadySource
                "module Main; func Prefix(Span[i32] source, usize count): Span[i32] { return source.Prefix(count); } export func Main(): i32 { return 42; }"

        let ready = Pipeline.value verified

        let prefix =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, MirSpanPrefix, _, _, _, _)) -> true
                    | _ -> false))

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ])
              BackedBy({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            RelationDescriptor.relations prefix.Relations
        )

        let forge (ready: UncheckedMir) =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> prefix.FunctionId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirCheckedBinary(left,
                                                                       operation,
                                                                       right,
                                                                       resultType,
                                                                       success,
                                                                       panic) ->
                                                        MirCheckedBinary(
                                                            left,
                                                            operation,
                                                            right,
                                                            resultType,
                                                            panic,
                                                            success
                                                        )
                                                    | terminator -> terminator) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge verified with
        | Error problem -> Assert.DoesNotContain("MIR064", problem)
        | Ok _ -> failwith "checked result crossed its Panic edge"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Policy { const Value: usize; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy { const Value: usize = N + 1; }")>]
    [<InlineData("interface Policy[const N: usize] { const Value: usize = N + 1; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N];")>]
    member _.``associated const parameter recipes select exact concrete subjects``(declarations: string) =
        let program =
            Helpers.bind
                $"module Main; {declarations} const First: usize = Owner[40].Value; const Second: usize = Owner[42].Value; export func Main(): i32 {{ return 42; }}"
            |> Helpers.get

        let values =
            program.Module.Constants
            |> List.map (fun value -> value.Name, value.Value.Kind)
            |> Map.ofList

        Assert.Equal(BoundUnsignedConstant 41UL, values["First"])
        Assert.Equal(BoundUnsignedConstant 43UL, values["Second"])

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Policy { const Value: usize; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy { const Value: usize = N + 1; }")>]
    [<InlineData("interface Policy[const N: usize] { const Value: usize = N + 1; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N];")>]
    [<InlineData("interface Policy[const N: usize] { const Value: usize = N + 1; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N] { const Value: usize = 42; }")>]
    [<InlineData("struct Owner[const N: usize] { const Value: usize = N + 1; }")>]
    member _.``associated constant concrete substitution rejects overflow including overridden defaults``
        (declarations: string)
        =
        match
            Helpers.bind
                $"module Main; {declarations} const Answer: usize = Owner[18446744073709551615].Value; export func Main(): i32 {{ return 42; }}"
        with
        | Ok _ -> failwith "concrete associated constant overflow was admitted"
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM323"
                    && diagnostic.Stage = "const-evaluation"
                    && diagnostic.Message = "constant arithmetic overflows its declared integer width"
            )

    [<Theory; InlineData(41); InlineData(42); Trait("Category", "SemanticCore")>]
    member _.``generic associated constant selection rejects distinct interfaces even for equal values``
        (otherValue: int)
        =
        let declarations =
            $"interface First {{ const Value: usize; }} interface Second {{ const Value: usize; }} struct Owner[const N: usize] {{}} conform[const N: usize] Owner[N] to First {{ const Value: usize = N + 1; }} conform[const N: usize] Owner[N] to Second {{ const Value: usize = {otherValue}; }}"

        match
            Helpers.bind
                $"module Main; {declarations} const Answer: usize = Owner[41].Value; export func Main(): i32 {{ return 42; }}"
        with
        | Ok _ -> failwith "ambiguous generic associated constant selection was admitted"
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM326"
                    && diagnostic.Stage = "binding"
                    && diagnostic.Message = "ambiguous associated constant 'Value'"
            )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic conformance rejects a missing required associated constant``() =
        match
            Helpers.bind
                "module Main; interface Policy { const Value: usize; } struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy; const Answer: usize = Owner[41].Value; export func Main(): i32 { return 42; }"
        with
        | Ok _ -> failwith "generic conformance omitted its required associated constant"
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM097"
                    && diagnostic.Stage = "binding"
                    && diagnostic.Message = "conformance must define associated const 'Value'"
            )

    [<Theory;
      InlineData("member");
      InlineData("interface");
      InlineData("subject");
      InlineData("constraint");
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``dependent associated selections require their exact owning constraint``(scenario: string) =
        let source =
            "module Main; interface Valued { const Value: i32; } interface Other { const Value: i32; } struct Owner {} conform Owner to Valued { const Value: i32 = 42; } func Read[T](): i32 requires T: Valued { return T.Value; } export func Main(): i32 { return Read[Owner](); }"

        let program = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        let verified = Hir.verify builtins hir |> Helpers.get
        let generic = Pipeline.lower builtins verified
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get |> ignore
        Assert.Single(hir.FunctionTemplates) |> ignore
        let mutable hirChanged = false

        let alter (selection: AssociatedConstantSelection) =
            match scenario with
            | "member" -> { selection with Name = "Missing" }
            | "interface" ->
                { selection with
                    Interface =
                        hir.Interfaces
                        |> List.find (fun item -> item.InterfaceId <> selection.Interface)
                        |> fun item -> item.InterfaceId }
            | "subject" ->
                { selection with
                    Subject = builtins.Bool }
            | _ -> selection

        let rec rewriteHir (value: HirExpression) =
            match value.Kind with
            | HirAssociatedConstant selection ->
                hirChanged <- true

                { value with
                    Kind = HirAssociatedConstant(alter selection) }
            | HirTransfer(copy, cleanup, nested) ->
                { value with
                    Kind = HirTransfer(copy, cleanup, rewriteHir nested) }
            | _ -> value

        let forgedHir =
            { hir with
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Constraints = if scenario = "constraint" then [] else template.Constraints
                            Body =
                                { template.Body with
                                    Statements =
                                        template.Body.Statements
                                        |> List.map (function
                                            | HirReturn(local, value, origin) ->
                                                HirReturn(local, rewriteHir value, origin)
                                            | statement -> statement) } }) }

        Assert.True(hirChanged, "the authentic generic HIR body must retain its selection")

        Assert.Equal<HirGenericParameter list>(
            hir.FunctionTemplates.Head.Parameters,
            forgedHir.FunctionTemplates.Head.Parameters
        )

        match Hir.verify builtins forgedHir with
        | Error message -> Assert.Contains("HIR", message)
        | Ok _ -> failwith "forged dependent associated HIR selection was admitted"

        let mutable mirChanged = false

        let rec rewriteMir (value: MirValue) =
            match value.Kind with
            | MirScalarConstantRecipe({ Expression = ScalarAssociatedConstant selection } as term) ->
                mirChanged <- true

                { value with
                    Kind =
                        MirScalarConstantRecipe
                            { term with
                                Expression = ScalarAssociatedConstant(alter selection) } }
            | MirTransfer(copy, cleanup, nested) ->
                { value with
                    Kind = MirTransfer(copy, cleanup, rewriteMir nested) }
            | _ -> value

        let forge (body: UncheckedMir) =
            { body with
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Constraints = if scenario = "constraint" then [] else template.Constraints
                            Function =
                                { template.Function with
                                    Blocks =
                                        template.Function.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirStoreLocal(local, value) ->
                                                            MirStoreLocal(local, rewriteMir value)
                                                        | MirSnapshotLocal(local, value) ->
                                                            MirSnapshotLocal(local, rewriteMir value)
                                                        | instruction -> instruction)
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirReturn value -> MirReturn(rewriteMir value)
                                                        | terminator -> terminator) }) } }) }

        let outcome = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(mirChanged, "the authentic generic MIR body must retain its selection")

        match outcome with
        | Error message -> Assert.Contains("MIR", message)
        | Ok _ -> failwith "forged dependent associated MIR selection was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("value"); InlineData("cycle"); InlineData("width")>]
    member _.``constant identity substitution follows parameters introduced by replacement recipes``(scenario: string) =
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context
        let callee, context = SemanticContext.addType context
        let caller, context = SemanticContext.addType context
        let recipeId, context = SemanticContext.addType context
        let valueId, _ = SemanticContext.addType context

        let term parameter =
            { ValueType = builtins.USize
              Expression = ScalarParameter parameter }

        let replacement =
            match scenario with
            | "cycle" -> term callee
            | "width" ->
                { ValueType = builtins.U8
                  Expression = ScalarValue(ScalarUnsigned 41UL) }
            | _ ->
                { ValueType = builtins.USize
                  Expression = ScalarValue(ScalarUnsigned 41UL) }

        let recipe =
            { ValueType = builtins.USize
              Expression =
                ScalarBinary(
                    term caller,
                    BoundAdd,
                    { ValueType = builtins.USize
                      Expression = ScalarValue(ScalarUnsigned 1UL) }
                ) }

        let outcome =
            Meta.substituteConstantTermIds
                (Meta.constantBudget ())
                builtins
                (Map.ofList [ recipeId, recipe; valueId, replacement ])
                (Map.ofList [ callee, recipeId; caller, valueId ])
                (term callee)

        match scenario, outcome with
        | "value", Ok result -> Assert.Equal(ScalarValue(ScalarUnsigned 42UL), result.Expression)
        | "cycle", Error diagnostic -> Assert.Equal("SEM325", diagnostic.Id)
        | "width", Error diagnostic -> Assert.Equal("SEM327", diagnostic.Id)
        | _ -> failwithf "unexpected transitive constant substitution: %s %A" scenario outcome

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``signature-only associated extents require their own constraint evidence``() =
        let program =
            Helpers.bind
                "module Main; interface Sized { const Capacity: usize; } func Make[T](): [i32; T.Capacity] requires T: Sized { panic; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        let verified = Hir.verify builtins hir |> Helpers.get
        Assert.Single(hir.FunctionTemplates) |> ignore
        Assert.NotEmpty(hir.ConstantArguments)

        let forged =
            { hir with
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template -> { template with Constraints = [] }) }

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR", message)
        | Ok _ -> failwith "signature-only HIR selection lost its owner evidence"

        let generic = Pipeline.lower builtins verified
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get |> ignore

        let forge (body: UncheckedMir) =
            { body with
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template -> { template with Constraints = [] }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error message -> Assert.Contains("MIR", message)
        | Ok _ -> failwith "signature-only MIR selection lost its owner evidence"

    [<Theory; InlineData("scalar"); InlineData("associated"); InlineData("prerequisite"); Trait("Category", "MIR")>]
    member _.``symbolic MIR instances cannot borrow unrelated template parameters``(scenario: string) =
        let program =
            Helpers.bind (
                if scenario <> "scalar" then
                    "module Main; interface Sized { const Capacity: usize; } struct Owner {} conform Owner to Sized { const Capacity: usize = 42; } func Read[T](): usize requires T: Sized { return T.Capacity; } func Forward[U](): usize requires U: Sized { return Read[U](); } func Unrelated[V,W](): usize { return 0; } export func Main(): i32 { if Forward[Owner]() == 42 { return 42; } return 0; }"
                else
                    "module Main; func Count[const N: usize](): usize { return N; } func Forward[const M: usize](): usize { return Count[M](); } func Unrelated[const K: usize, const L: usize](): usize { return K + L; } export func Main(): i32 { if Forward[42]() == 42 { return 42; } return 0; }"
            )
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context

        let generic =
            Hir.lower program
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get |> ignore
        let mutable changed = false

        let forge (body: UncheckedMir) =
            let unrelated =
                body.FunctionTemplates
                |> List.find (fun template -> template.Parameters.Length = 2)

            let symbolic =
                body.FunctionApplications
                |> List.find (fun application -> not application.Concrete)

            { body with
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        if
                            scenario = "prerequisite"
                            && template.Parameters.Length = 1
                            && template.Function.FunctionId <> symbolic.TemplateFunctionId
                        then
                            changed <- true
                            { template with Constraints = [] }
                        else
                            template)
                FunctionApplications =
                    body.FunctionApplications
                    |> List.map (fun application ->
                        if scenario <> "prerequisite" && not application.Concrete then
                            changed <- true

                            { application with
                                Arguments = [ unrelated.Parameters.Head.TypeId ] }
                        else
                            application) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error message -> Assert.Contains("MIR", message)
        | Ok _ -> failwith "symbolic MIR application borrowed an unrelated parameter"

        Assert.True(changed)


    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``generic interface defaults select associated values under their declared constraint``(generic: bool) =
        let owner, selection =
            if generic then
                "struct Owner[T] {} conform[T] Owner[T] to Policy[T] requires T: Sized;", "Owner[Subject].Value"
            else
                "struct Owner {} conform Owner to Policy[Subject];", "Owner.Value"

        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} interface Policy[T] requires T: Sized {{ const Value: usize = T.Capacity; }} struct Subject {{}} conform Subject to Sized {{ const Capacity: usize = 42; }} {owner} export func Main(): i32 {{ if {selection} == 42 {{ return 42; }} return 0; }}"

        Helpers.bind source |> Helpers.get |> ignore
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``signature direct const parameter extent cannot borrow an unrelated function parameter``() =
        let program =
            Helpers.bind
                "module Main; func Make[const N: usize](): [i32; N] { panic; } func Unrelated[const K: usize, const L: usize](): usize { return K + L; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins program.Module.Context
        let hir = Hir.lower program
        let verified = Hir.verify builtins hir |> Helpers.get

        let make =
            hir.FunctionTemplates
            |> List.find (fun template -> template.Parameters.Length = 1)

        let unrelated =
            hir.FunctionTemplates
            |> List.find (fun template -> template.Parameters.Length = 2)

        let unrelatedK = unrelated.Parameters.Head.TypeId
        Assert.False(hir.ConstantArguments |> List.exists (fun row -> row.TypeId = unrelatedK))

        let target =
            hir.FixedArrays |> List.find (fun array -> array.TypeId = make.Body.ResultType)

        Assert.NotEqual(make.Parameters.Head.TypeId, unrelatedK)

        let forged =
            { hir with
                FixedArrays =
                    hir.FixedArrays
                    |> List.map (fun array ->
                        if array.TypeId = target.TypeId then
                            { array with
                                Length = DependentExtent unrelatedK }
                        else
                            array) }

        Assert.Equal<HirFunctionTemplate list>(hir.FunctionTemplates, forged.FunctionTemplates)

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR", message)
        | Ok _ -> failwith "HIR admitted a signature extent using another function's direct const parameter"

        let generic = Pipeline.lower builtins verified
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get |> ignore
        let mutable changed = false

        let forge (body: UncheckedMir) =
            let make =
                body.FunctionTemplates
                |> List.find (fun template -> template.Parameters.Length = 1)

            let unrelated =
                body.FunctionTemplates
                |> List.find (fun template -> template.Parameters.Length = 2)

            let unrelatedK = unrelated.Parameters.Head.TypeId
            Assert.False(body.ConstantArguments |> List.exists (fun row -> row.TypeId = unrelatedK))

            { body with
                FixedArrays =
                    body.FixedArrays
                    |> List.map (fun array ->
                        if array.TypeId = make.Function.ResultType then
                            changed <- true

                            { array with
                                Length = DependentExtent unrelatedK }
                        else
                            array) }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.True(changed, "the authentic MIR signature must retain its dependent fixed-array shape")

        match result with
        | Error message -> Assert.Contains("MIR", message)
        | Ok _ -> failwith "MIR admitted a signature extent using another function's direct const parameter"

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("false and Read[N]()", "false")>]
    [<InlineData("true or Read[N]()", "true")>]
    member _.``skipped const calls do not require executable symbolic instances``
        (expression: string, expected: string)
        =
        let source =
            $"module Main; func Read[const N: usize](): bool {{ return N == 0; }} struct Owner[const N: usize] {{ const Value: bool = {expression}; }} export func Main(): i32 {{ if Owner[42].Value == {expected} {{ return 42; }} return 0; }}"

        Helpers.codegenReadySource source |> ignore
