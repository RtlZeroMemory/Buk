// What this file is:
// Semantic admission tests for finite enums, flags, integer bit/shift operators and named methods.
// What it does:
// Binds source, checks diagnostics, constant folding, HIR/MIR neighbors and forged IR.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution.
namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type FiniteScalarSemanticTests() =
    let expectError source code =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = code)
        | Ok _ -> failwithf "expected %s" code

    let bind source = Helpers.bind source |> Helpers.get

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("enum Color: u8 { Red = 1, Green = 1 }", "SEM334")>]
    [<InlineData("enum Color: u8 { Red = 255, Green }", "SEM336")>]
    [<InlineData("enum Color { Red = 1 }", "SEM339")>]
    [<InlineData("enum Color: bool { Red }", "SEM332")>]
    [<InlineData("flags enum Access { Read = 1 }", "SEM333")>]
    [<InlineData("flags enum Access: i32 { Read = 1 }", "SEM333")>]
    [<InlineData("flags enum Access: u8 { Read }", "SEM341")>]
    [<InlineData("flags enum Access: u8 { Read = 1, Extra = 5 }", "SEM338")>]
    [<InlineData("enum Color: u8 { Red, const Cases: i32 = 1; }", "SEM326")>]
    [<InlineData("@repr(C) enum Color { Red }", "SEM244")>]
    [<InlineData("enum Color: i32 { Red = true }", "SEM327")>]
    member _.``finite scalars reject invalid representations domains and replacements``
        (declaration: string, expected: string)
        =
        expectError $"module Main; {declaration} export func Main(): i32 {{ return 42; }}" expected

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("enum Color: u8 { Red, Blue } export func Main(): i32 { return Color.Red & Color.Blue; }", "SEM013")>]
    [<InlineData("flags enum Access: u8 { Read = 1 } export func Main(): i32 { let count: u32 = 1; return Access.Read << count; }",
                 "SEM014")>]
    [<InlineData("export func Main(): i32 { let count: i32 = -1; return 1 << count; }", "SEM013")>]
    [<InlineData("export func Main(): i32 { let value: u8 = 1; return value.WrappingNeg(); }", "SEM039")>]
    [<InlineData("enum Color { Red } export func Main(): i32 { return Color.TryFrom(1) catch { _ => Color.Red, }; }",
                 "SEM056")>]
    [<InlineData("enum Color: u8 { Red } export func Main(): i32 { return Color.TryFrom(1) catch { _ => Color.Red, }; }",
                 "SEM039")>]
    [<InlineData("opaque HashState: i32; export func Main(): i32 { let seedBits: u32 = 1; return HashState.Seed(seedBits); }",
                 "SEM056")>]
    [<InlineData("enum Color { Count } export func Main(): i32 { return 42; }", "SEM326")>]
    [<InlineData("enum Color { Equals } export func Main(): i32 { return 42; }", "SEM326")>]
    [<InlineData("enum Color: i32 { Before = -2, Successor, Explicit = -1 } export func Main(): i32 { return 42; }",
                 "SEM334")>]
    member _.``integer and conversion neighbors reject the nearest invalid form``(source: string, expected: string) =
        expectError $"module Main; {source}" expected

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``represented enum with a hole binds exact From and membership TryFrom``() =
        let program =
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; export enum NumericConversionError { OutOfRange, InvalidDiscriminant, UndeclaredBits } export interface From[S] { func From(take value: S): Self [pure, noalloc]; } enum Color: i32 { Red = 1, Blue = 3 } export func Main(): i32 { let admitted = Color.TryFrom(1) catch { _ => Color.Red, }; let hole = Color.TryFrom(2) catch { .InvalidDiscriminant => Color.Blue, _ => Color.Red, }; if admitted == Color.Red { return i32.From(hole); } return 0; }"
            |> Helpers.get

        Assert.Contains(
            program.Module.Types,
            fun definition -> definition.Name = "Color" && definition.FiniteScalar.IsSome
        )

        let rec calledNames (expression: BoundExpression) =
            match expression.Kind with
            | BoundCall(functionId, _, _, arguments) ->
                let name =
                    program.Module.Functions
                    |> List.tryFind (fun value -> value.FunctionId = functionId)
                    |> Option.map _.Name
                    |> Option.defaultValue ""

                name :: List.collect calledNames arguments
            | BoundUnary(_, operand) -> calledNames operand
            | BoundBinary(left, _, right) -> calledNames left @ calledNames right
            | BoundCatch(inner, _, handler, _) -> calledNames inner @ calledNames handler
            | BoundMatch(scrutinee, _, arms, _) ->
                calledNames scrutinee
                @ (arms |> List.collect (fun arm -> calledNames arm.Value))
            | _ -> []

        let rec statementNames (statement: BoundStatement) =
            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _) -> calledNames value
            | BoundIf(condition, thenBody, elseBody, _) ->
                calledNames condition
                @ List.collect statementNames thenBody
                @ List.collect statementNames elseBody
            | BoundBlock(body, _) -> List.collect statementNames body
            | _ -> []

        let main = program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        Assert.Contains("From", List.collect statementNames main.Body.Statements)

        let color =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Color")

        let bits = color.Cases |> List.choose _.DiscriminantBits |> Set.ofList
        Assert.Equal<uint64>(set [ 1UL; 3UL ], bits)

        let sequential =
            bind "module Main; enum Color: u8 { Red = 1, Green } export func Main(): i32 { return 42; }"

        let sequentialColor =
            sequential.Module.Types
            |> List.find (fun definition -> definition.Name = "Color")

        let sequentialBits =
            sequentialColor.Cases
            |> List.map (fun case -> case.Name, case.DiscriminantBits)
            |> Map.ofList

        Assert.Equal(Some 1UL, sequentialBits["Red"])
        Assert.Equal(Some 2UL, sequentialBits["Green"])

        let signed =
            bind "module Main; enum Color: i32 { Before = -2, Successor } export func Main(): i32 { return 42; }"

        let signedColor =
            signed.Module.Types |> List.find (fun definition -> definition.Name = "Color")

        let signedBits =
            signedColor.Cases
            |> List.map (fun case -> case.Name, case.DiscriminantBits)
            |> Map.ofList

        Assert.Equal(Some(uint64 (-2L)), signedBits["Before"])
        Assert.Equal(Some(uint64 (-1L)), signedBits["Successor"])

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``unrepresented enums keep compiler-owned tags and refuse integer conversion``() =
        let program =
            bind
                "module Main; enum Color { Red, Green } export func Main(): i32 { return match Color.Green { .Red => 0, .Green => 42, }; }"

        let color =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Color")

        Assert.True(color.FiniteScalar.IsNone)
        expectError "module Main; enum Color { Red } export func Main(): i32 { return i32.From(Color.Red); }" "SEM205"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``inherent Cases and Count occupy declaration order and reject collisions``() =
        let program =
            bind
                "module Main; enum Color: u8 { Red, Green, Blue } export func Main(): i32 { const Total = Color.Count; let expected: usize = 3; if Total == expected { return 42; } return 0; }"

        let color =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Color")

        Assert.Equal(3, TypeDefinitions.tableCases color |> List.length)

        let usize = (SemanticContext.builtins program.Module.Context).USize

        Assert.Contains(
            program.Module.Constants,
            fun constant ->
                constant.Name = "Count"
                && constant.OwnerTypeId = Some color.TypeId
                && constant.Value.Type = usize
                && match constant.Value.Kind with
                   | BoundUnsignedConstant 3UL -> true
                   | _ -> false
        )

        Assert.False(
            program.Module.Constants
            |> List.exists (fun constant -> constant.Name = "Cases" && constant.OwnerTypeId = Some color.TypeId)
        )

        expectError
            "module Main; enum Color { Red, const Count: i32 = 1; } export func Main(): i32 { return 42; }"
            "SEM326"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``flags publish atom Cases Empty All and reject atom-only matches``() =
        let program =
            bind
                "module Main; flags enum Access: u8 { Read = 1, Write = 2, Both = 3 } export func Main(): i32 { if Access.Empty.IsEmpty() { if Access.All.Has(Access.Read) { return 42; } } return 0; }"

        let access =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Access")

        Assert.True(access.FiniteScalar.IsSome)

        let function' =
            program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        Assert.NotEmpty function'.Body.Statements

        expectError
            "module Main; flags enum Access: u8 { Read = 1, Write = 2 } export func Main(): i32 { return match Access.Read { .Read => 1, .Write => 2, }; }"
            "SEM065"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``named wrapping methods fold in local constants``() =
        let program =
            bind
                "module Main; export func Main(): i32 { const Left: i32 = 40; const Right: i32 = 2; const Answer = Left.WrappingAdd(Right); return Answer; }"

        let function' =
            program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        match function'.Body.Statements with
        | [ BoundReturn(_, { Kind = BoundInt32Constant 42 }, _) ] -> ()
        | other -> failwithf "wrapping constant did not fold: %A" other

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("const Answer: i32 = 1 << 32;")>]
    [<InlineData("const Answer: u8 = 1 << 8;")>]
    member _.``constant shifts outside width are rejected before evaluation``(declaration: string) =
        expectError $"module Main; export func Main(): i32 {{ {declaration} return Answer; }}" "SEM323"

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``forged integer named operations are rejected at HIR``() =
        let bound =
            bind "module Main; export func Main(): i32 { let value: i32 = 1; return value.WrappingAdd(2); }"

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) ->
                                        let rec rewrite (expression: HirExpression) =
                                            match expression.Kind with
                                            | HirIntegerNamed(operation, operands) ->
                                                { expression with
                                                    Kind =
                                                        HirIntegerNamed(
                                                            operation,
                                                            operands
                                                            |> List.map (fun (operand: HirExpression) ->
                                                                { operand with
                                                                    Kind = HirBooleanConstant true
                                                                    Type = builtins.Bool })
                                                        ) }
                                            | HirBinary(left, operator, right) ->
                                                { expression with
                                                    Kind = HirBinary(rewrite left, operator, rewrite right) }
                                            | _ -> expression

                                        HirReturn(local, rewrite value, origin)
                                    | statement -> statement) }) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "MIR")>]
    member _.``forged finite-scalar representation width is rejected at instantiated MIR``() =
        let bound =
            bind
                "module Main; enum Color: i32 { Red = 1, Blue = 3 } export func Main(): i32 { return i32.From(Color.Red); }"

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Helpers.get |> ignore

        let result =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    { program with
                        Types =
                            program.Types
                            |> List.map (fun definition ->
                                if definition.Name <> "Color" then
                                    definition
                                else
                                    { definition with
                                        FiniteScalar =
                                            definition.FiniteScalar
                                            |> Option.map (fun facts ->
                                                { facts with
                                                    Width = 8
                                                    IntegerType = builtins.U8 }) }) })
                instantiated

        match result with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwith "forged finite-scalar representation was admitted"

    // Seed belongs to the authenticated kernel HashState only after the qualifier
    // resolves; a lookalike keeps ordinary static member lookup and its diagnostic.
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``a local opaque named HashState does not receive Seed or Mix``() =
        match
            Helpers.bind
                "module Main; opaque HashState: i32; export func Main(): i32 { let seedBits: u32 = 1; return HashState.Seed(seedBits); }"
        with
        | Error diagnostics ->
            Assert.Equal<(string * string) list>(
                [ "SEM056", "unknown case 'Seed' on 'HashState'" ],
                diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)
            )
        | Ok _ -> Assert.Fail "a lookalike HashState received the kernel Seed operation"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``kernel HashState seed and mix stay compiler-known integer named operations``() =
        let program =
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; export opaque HashState: i32; enum Color { Red, Blue } export func Main(): i32 { let seedBits: u32 = 1; let mixBits: u32 = 2; let state = HashState.Seed(seedBits); Color.Red; state.Mix(mixBits); return 42; }"
            |> Helpers.get

        let function' =
            program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        let rec named (expression: BoundExpression) =
            match expression.Kind with
            | BoundIntegerNamed(operation, _) -> [ operation ]
            | BoundBinary(left, _, right) -> named left @ named right
            | BoundUnary(_, operand) -> named operand
            | BoundCall(_, _, _, arguments) -> arguments |> List.collect named
            | _ -> []

        let operations =
            function'.Body.Statements
            |> List.collect (function
                | BoundLocalDeclaration(_, _, value, _)
                | BoundExpressionStatement(value, _)
                | BoundReturn(_, value, _) -> named value
                | BoundAssignment(_, value, _) -> named value
                | _ -> [])

        Assert.Contains(IntegerHashSeed, operations)
        Assert.Contains(IntegerHashMix, operations)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``synthesized Hash mixes the HashState parameter with self``() =
        let program =
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; export opaque HashState: i32; export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } export interface Hash requires Self: Eq { func Hash(self, state: HashState): HashState [pure, noalloc]; } enum Color { Red, Blue } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let color =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Color")

        let hashFunction =
            program.Module.Functions
            |> List.find (fun value -> value.Name = "Hash" && value.OwnerTypeId = Some color.TypeId)

        match hashFunction.Body.Statements with
        | [ BoundReturn(_, value, _) ] ->
            match value.Kind with
            | BoundIntegerNamed(IntegerHashMix, [ state; self ]) ->
                Assert.Equal(color.TypeId, self.Type)

                match state.Kind, self.Kind with
                | BoundLocal _, BoundLocal _ -> ()
                | _ -> failwith "Hash Mix operands must be the HashState and self parameters"
            | _ -> failwith "Hash body is not IntegerHashMix of the parameters"
        | _ -> failwith "unexpected Hash body"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``local Eq replacement is allowed while kernel Eq replacement is SEM340``() =
        bind
            "module Main; interface Eq { func Equals(self, other: Self): bool; } enum Color { Red } conform Color to Eq { func Equals(self, other: Color): bool { return true; } } export func Main(): i32 { return 42; }"
        |> ignore

        match
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } enum Color { Red } conform Color to Eq { func Equals(self, other: Color): bool { return true; } } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM340")
        | Ok _ -> failwith "expected kernel Eq replacement to be SEM340"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``same-width unsigned shifts bind and flags composite aliases are distinct names``() =
        bind
            "module Main; export func Main(): i32 { let count: u32 = 1; let value: u32 = 1; let shifted = value << count; shifted; return 42; }"
        |> ignore

        let program =
            bind
                "module Main; flags enum Access: u8 { Read = 1, Write = 2, Both = 3, Also = 3 } export func Main(): i32 { return 42; }"

        let access =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Access")

        let names = access.Cases |> List.map _.Name |> Set.ofList
        Assert.True(names.Contains "Both")
        Assert.True(names.Contains "Also")

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "HIR")>]
    member _.``forged represented enum without conversion facts is rejected at HIR``() =
        let bound =
            bind "module Main; enum Color: i32 { Red = 1, Blue = 3 } export func Main(): i32 { return 42; }"

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore

        let forged =
            { hir with
                Types =
                    hir.Types
                    |> List.map (fun definition ->
                        if definition.Name <> "Color" then
                            definition
                        else
                            { definition with FiniteScalar = None }) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "FFI")>]
    member _.``closed enums are not CAbiSafe foreign values``() =
        let context = Helpers.semanticContext ()

        let authority =
            Ffi.grantRawFfi true "Buk.Tests" (Set.singleton "Main") "finite scalar cabi"
            |> Helpers.get

        let result =
            """@link(test) module Main;
enum Color: i32 { Red = 1 }
export extern unsafe func raw(value: Color): i32;
export func Main(): i32 { return 42; }"""
            |> Helpers.parse
            |> Binding.bindFfiModule "Buk.Tests" authority context

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM247")
        | Ok _ -> failwith "expected closed enum CAbiSafe rejection"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no panic ceiling rejects a shift``() =
        match
            Helpers.bind
                "module Main; interface Safe { func Value(self): i32 [noalloc, no_panic, no_trap]; } struct Bad { func Value(self): i32 { let count: u32 = 1; return 1 << count; } } conform Bad to Safe; export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "expected shift to exceed a no_panic ceiling"

    [<Theory; Trait("Category", "HIR")>]
    [<InlineData("<<")>]
    [<InlineData(">>")>]
    member _.``MustDrop Take parameter cannot survive a panicking shift``(shift: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        // The binder rejects the live Take owner at the shift that may panic (MP1);
        // HIR046 stays behind it as the tripwire.
        match
            Helpers.parse
                $"module Main; @must_drop struct Guard {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Run(take guard: Guard): i32 {{ let count: u32 = 32; let ignored = 1 {shift} count; ignored; guard.Close(); return 0; }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
        with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Id = "SEM170" && diagnostic.Message.Contains "'guard'"
            )
        | Ok _ -> failwith "MustDrop Take parameter survived a panicking shift"

    [<Fact; Trait("Category", "MIR")>]
    member _.``oversized shift Panic runs armed use and defer cleanup``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Guard { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Run(): i32 { var marker = 0; use guard = Guard { Value: 1 }; defer { marker = 7; } let value: i32 = 1; let count: u32 = 32; let ignored = value << count; ignored; return 0; } export func Main(): i32 { return Run(); }"
            |> Pipeline.value

        let cleanupTarget = ready.Functions |> List.find _.IsCleanup |> _.FunctionId

        let deferTarget =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | (MirInitializeLocal(_, { Kind = MirInt32Constant 7 }) | MirStoreLocal(_,
                                                                                            { Kind = MirInt32Constant 7 })) ->
                        true
                    | _ -> false))
            |> _.FunctionId

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinary(_, MirShiftLeft, _, _, _, _)) -> true
                    | _ -> false))

        let blocks = run.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let starts =
            blocks.Values
            |> Seq.choose (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, MirShiftLeft, _, _, _, panic)) -> Some panic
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
