// What this file is:
// HIR/MIR verifier tests. `MirVerifierTests` is one xUnit collection in that domain.
// What it does:
// Admits and rejects structured IR independently of host execution.
// Why and how:
// Async, borrow and core verifier cases are separate collections because they do not share mutable IR. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
type MirVerifierTests() =

    [<Theory;
      InlineData("high-bits");
      InlineData("arity");
      InlineData("mixed-width");
      InlineData("integer-domain");
      Trait("Category", "MIR")>]
    member _.``MIR float admission rejects malformed bits operations and domains``(mutation: string) =
        let bound =
            Helpers.bind "module Main; func Value(): f32 { return 1.25; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable changed = 0

        let forge (body: UncheckedMir) =
            let functions =
                body.Functions
                |> List.map (fun function' ->
                    let blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            match block.Terminator with
                            | Some(MirReturn value) when value.Type = builtins.F32 ->
                                changed <- changed + 1

                                let operand =
                                    { value with
                                        Kind = MirFloatConstant 0x3f800000UL }

                                let kind =
                                    match mutation with
                                    | "high-bits" -> MirFloatConstant 0x100000000UL
                                    | "arity" -> MirFloatOperation(FloatAdd, [ operand ])
                                    | "mixed-width" ->
                                        MirFloatOperation(FloatAdd, [ operand; { operand with Type = builtins.F64 } ])
                                    | _ -> MirFloatOperation(FloatIntegralConvert, [ operand ])

                                { block with
                                    Terminator = Some(MirReturn { value with Kind = kind }) }
                            | _ -> block)

                    { function' with Blocks = blocks })

            { body with Functions = functions }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forge generic |> Result.isError)
        Assert.Equal(1, changed)

    // Panic classification follows every successor of an interface invoke (FB4): a
    // function whose interface call precedes a reachable panic stays in the Panic
    // set, so its caller keeps the panic edge instead of a no-panic call.
    [<Fact; Trait("Category", "MIR")>]
    member _.``an interface invoke before a reachable panic keeps the caller's panic edge``() =
        let bound =
            Helpers.bind
                "module Main; interface Show { func Show(self): i32; } struct A { V: i32; } conform A to Show { func Show(self): i32 { return self.V; } } func Fails[T](value: T): i32 requires T: Show { let shown = value.Show(); if shown == 7 { panic; } return shown; } export func Main(): i32 { let a = A { V: 42 }; return Fails(a); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let ready =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let body = Pipeline.value ready

        let terminators =
            body.Functions
            |> List.collect (fun function' -> function'.Blocks |> List.choose _.Terminator)

        let failsId =
            terminators
            |> List.tryPick (function
                | MirInvokePanic(target, _, _, _)
                | MirInvokeNoPanic(target, _, _) -> Some target
                | _ -> None)
            |> Option.get

        Assert.Contains(
            terminators,
            fun terminator ->
                match terminator with
                | MirInvokePanic(target, _, _, _) -> target = failsId
                | _ -> false
        )

        Assert.DoesNotContain(
            terminators,
            fun terminator ->
                match terminator with
                | MirInvokeNoPanic(target, _, _) -> target = failsId
                | _ -> false
        )

    // C15 (PR68 review s2-F3): a fallible interface call before a reachable panic keeps
    // `Fails` in the Panic set, so its caller keeps the panic edge beside the failure edge.
    // Interface invoke terminators are dispatched to direct invokes before classification
    // and bounded erased dispatch is an instruction-level call, so a classification that
    // stops at interface invoke terminators (the base) passes this test too: the base
    // under-approximation the review suspected is not reachable from source.
    [<Fact; Trait("Category", "MIR")>]
    member _.``a fallible interface invoke before a reachable panic keeps the caller's panic edge``() =
        let bound =
            Helpers.bind
                "module Main; union E { Bad } interface Show { func Show(self): i32 fails E; } struct A { V: i32; } conform A to Show { func Show(self): i32 fails E { if self.V == 0 { fail E.Bad; } return self.V; } } func Fails[T](value: T): i32 fails E requires T: Show { let shown = try value.Show(); if shown == 7 { panic; } return shown; } export func Main(): i32 { let a = A { V: 42 }; return Fails(a) catch { _ => 1, }; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let ready =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let body = Pipeline.value ready

        let failsBody =
            body.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some MirPanic -> function'.FailureType.IsSome
                    | _ -> false))

        let terminators =
            body.Functions
            |> List.collect (fun function' -> function'.Blocks |> List.choose _.Terminator)

        Assert.Contains(
            terminators,
            fun terminator ->
                match terminator with
                | MirInvokeFailurePanic(target, _, _, _, _) -> target = failsBody.FunctionId
                | _ -> false
        )

        Assert.DoesNotContain(
            terminators,
            fun terminator ->
                match terminator with
                | MirInvoke(target, _, _, _) -> target = failsBody.FunctionId
                | _ -> false
        )

    // Semantic-generic verification materializes only the applications a root or a
    // materialized body targets (FB4). The reachable selection is exactly the needed
    // subset of materializing every application, in the same order, and it leaves out
    // the applications no body targets: here the interface default `G1.Get` at the
    // generic-head conformance's own `Crate[T]`, which only the concrete `Crate[i32]`
    // call reaches. (The binder's eager method-generic candidate requests that this test
    // used before were removed by PERF-REDUNDANT-001 T1.7, decision FB4-OBJ.)
    // Verification returns its input body, so no materialized application reaches an
    // emitted artifact.
    [<Fact; Trait("Category", "MIR")>]
    member _.``reachable materialization is the needed subset of every application``() =
        let bound =
            Helpers.bind
                "module Main; struct Crate[T] { item: T; } interface G1 { func Get(self): i32 { return 42; } } conform[T] Crate[T] to G1; export func Main(): i32 { let c = Crate[i32] { item: 1 }; return c.Get(); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable captured = None

        let admitted =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    captured <- Some body
                    body)
                generic

        admitted |> Helpers.get |> ignore
        let body = captured.Value

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let targets = MirFacts.functionFunctionTargets ignore definitions Map.empty

        let roots =
            (body.Functions @ (body.FunctionTemplates |> List.map _.Function)
             |> List.collect targets)
            @ (body.FunctionApplications |> List.filter _.Concrete |> List.map _.FunctionId)

        let materialize selection =
            let failures = ResizeArray<Diagnostic>()

            let functions, _, _, _ =
                MirMaterialization.materializeFunctionsWithWork ignore None builtins failures false selection None body

            Assert.Empty failures
            functions

        let every = materialize AllApplications
        let reachable = materialize (ReachableApplications(lazy roots, targets))

        let byId =
            every
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let needed = System.Collections.Generic.HashSet<FunctionId>()
        let pending = System.Collections.Generic.Queue<FunctionId>(roots)

        while pending.Count > 0 do
            let target = pending.Dequeue()

            if needed.Add target then
                Map.tryFind target byId
                |> Option.iter (fun function' -> targets function' |> List.iter pending.Enqueue)

        let expected =
            every |> List.filter (fun function' -> needed.Contains function'.FunctionId)

        Assert.Equal<FunctionId list>(expected |> List.map _.FunctionId, reachable |> List.map _.FunctionId)

        Assert.Equal<int list>(expected |> List.map _.Blocks.Length, reachable |> List.map _.Blocks.Length)

        // The default member's application at the conformance's own parameter is not
        // targeted: the selection is strict, and it leaves out only non-concrete applications.
        Assert.True(every.Length > reachable.Length)

        let concrete =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application.Concrete)
            |> Map.ofList

        let reached = reachable |> List.map _.FunctionId |> Set.ofList

        every
        |> List.filter (fun function' -> not (reached.Contains function'.FunctionId))
        |> List.iter (fun function' -> Assert.Equal(Some false, Map.tryFind function'.FunctionId concrete))

    // Each mutation breaks exactly one shared-capture rule: the valid control admits; an
    // untracked constant operand is not a compiler-known view source (MIR061); a
    // mismatched payload of a tracked place, a MutView result (in a MutView local) and a
    // Change operand are MIR070.
    [<Theory;
      InlineData("valid", "");
      InlineData("constant", "MIR061");
      InlineData("payload", "MIR070");
      InlineData("mutview", "MIR070");
      InlineData("change", "MIR070");
      Trait("Category", "MIR");
      Trait("Category", "BorrowCore")>]
    member _.``MIR shared capture requires tracked place exact payload and Look authority``
        (mutation: string, code: string)
        =
        let bound =
            Helpers.bind
                "module Main; func Observe(value: i32, borrowed: View[i32], writable: MutView[i32]) { let observed = value; let alias = borrowed; let other = borrowed; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable changed = 0

        let forge (body: UncheckedMir) =
            let functions =
                body.Functions
                |> List.map (fun function' ->
                    if function'.Parameters.Length <> 3 then
                        function'
                    else
                        let parameter = function'.Parameters[0]
                        let borrowed = function'.Parameters[1]
                        let writable = function'.Parameters[2]

                        let rewrite (value: MirValue) =
                            changed <- changed + 1

                            let operand =
                                { value with
                                    Kind = MirLoadLocal parameter.LocalId
                                    Type = parameter.Type }

                            let operand, resultType =
                                match mutation with
                                | "constant" ->
                                    { operand with
                                        Kind = MirInt32Constant 42 },
                                    value.Type
                                | "payload" ->
                                    { operand with
                                        Kind = MirLoadLocal borrowed.LocalId
                                        Type = borrowed.Type },
                                    value.Type
                                | "mutview" -> operand, writable.Type
                                | "change" ->
                                    { operand with
                                        Kind = MirPass(0, Change, false, None, operand) },
                                    value.Type
                                | _ -> operand, value.Type

                            { value with
                                Kind = MirUnary(MirBorrowPlace, operand)
                                Type = resultType }

                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                let instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | MirDeclareLocal(local, mutable', declared) when
                                            mutation = "mutview" && changed = 0 && declared = borrowed.Type
                                            ->
                                            MirDeclareLocal(local, mutable', writable.Type)
                                        | MirInitializeLocal(local, value) when
                                            changed = 0 && value.Type = borrowed.Type
                                            ->
                                            MirInitializeLocal(local, rewrite value)
                                        | MirStoreLocal(local, value) when changed = 0 && value.Type = borrowed.Type ->
                                            MirStoreLocal(local, rewrite value)
                                        | MirSnapshotLocal(local, value) when
                                            changed = 0 && value.Type = borrowed.Type
                                            ->
                                            MirSnapshotLocal(local, rewrite value)
                                        | instruction -> instruction)

                                { block with
                                    Instructions = instructions })

                        { function' with Blocks = blocks })

            { body with Functions = functions }

        let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.Equal(1, changed)

        match result, code with
        | Ok _, "" -> ()
        | Error problem, expected when expected <> "" -> Assert.Contains(expected, sprintf "%A" problem)
        | result, _ -> failwithf "%s: unexpected admission result %A" mutation result

    [<Fact; Trait("Category", "MIR"); Trait("Category", "AggregateEdges")>]
    member _.``collection boundary paths preserve public prefixes and reject fabricated members``() =
        let bound =
            Helpers.bind
                "module Main; struct Collection { Value: i32; } struct Wrapper { Values: Collection; } union Choice { Some(Collection) } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let collection =
            hir.Types |> List.find (fun definition -> definition.Name = "Collection")

        let wrapper = hir.Types |> List.find (fun definition -> definition.Name = "Wrapper")
        let choice = hir.Types |> List.find (fun definition -> definition.Name = "Choice")

        let hirDefinitions =
            hir.Types
            |> List.map (fun definition ->
                let definition =
                    if definition.TypeId = collection.TypeId then
                        { definition with
                            Kind = HirOwnedArray builtins.I32
                            Fields = [] }
                    else
                        definition

                definition.TypeId, definition)
            |> Map.ofList

        let assertPaths valid =
            Assert.True(valid collection.TypeId [])
            Assert.False(valid collection.TypeId [ "Value" ])
            Assert.True(valid wrapper.TypeId [ "Values" ])
            Assert.False(valid wrapper.TypeId [ "Values"; "Value" ])
            Assert.True(valid choice.TypeId [ "Some" ])
            Assert.False(valid choice.TypeId [ "Some"; "Value" ])

        assertPaths (HirTypes.validBoundaryPathWithFacts (Map.empty, hirDefinitions))

        hir
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            let definitions =
                body.Types
                |> List.map (fun definition ->
                    let definition =
                        if definition.TypeId = collection.TypeId then
                            { definition with
                                Kind = MirOwnedArray builtins.I32
                                Fields = [] }
                        else
                            definition

                    definition.TypeId, definition)
                |> Map.ofList

            let facts: MirBoundaryTypeFacts =
                { Definitions = definitions
                  TypeApplications = Map.empty
                  ApplicationTemplates = Map.empty
                  ConstructorTemplates = Map.empty
                  Templates = Map.empty
                  FixedArrays = Map.empty }

            assertPaths (MirContracts.validBoundaryPath facts)
            body)
        |> Helpers.get
        |> ignore

    [<Theory;
      InlineData("struct Holder { Span: MutableSpan[u8]; }", "Holder", "Holder { Span: Mk(change b) }");
      InlineData("union Holder { Some(MutableSpan[u8]) }", "Holder", "Holder.Some(Mk(change b))");
      InlineData("", "[MutableSpan[u8]; 1]", "[Mk(change b)]");
      Trait("Category", "MIR")>]
    member _.``sequenced constructor takes materialized call result carrier``
        (declaration: string, holderType: string, constructed: string)
        =
        let bound =
            Helpers.bind
                $"module Main; {declaration} func Mk(change b: [u8; 4]): MutableSpan[u8] {{ return b.AsMutableSpan(); }} func Two(take c: {holderType}, change d: [u8; 4]) {{ }} export func Main(): i32 {{ var b: [u8; 4] = [42; 4]; var d: [u8; 4] = [1; 4]; Two({constructed}, change d); return 42; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        Hir.lower bound
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get

    [<Theory;
      InlineData("raw", "MIR056");
      InlineData("non-retiring", "MIR056");
      InlineData("await", "MIR056");
      InlineData("reuse", "MIR032");
      InlineData("borrowed", "MIR032");
      Trait("Category", "MIR")>]
    member _.``field storage verifies owner transfer independently of availability``
        (mutation: string, diagnostic: string)
        =
        // The field belongs to a local holder, not a Change input: a Look OwnedArray stored
        // into a Change input is also a BA8 callee escape (MIR061, a source violation, which
        // the verifier reports before an invariant), so a local target leaves availability
        // alone to answer the borrowed form (ruling BP-R81).
        let bound =
            Helpers.bind
                "module Main; struct Holder { V: OwnedArray[i32]; } func Set(take first: OwnedArray[i32], take incoming: OwnedArray[i32], borrowed: OwnedArray[i32]): usize { var h = Holder { V: take first }; h.V = take incoming; return h.V.Count(); } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        // The admitted SemanticGeneric body, which the forgery below rewrites.
        let mutable admitted = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                admitted <- Some body
                body)
            generic
        |> Helpers.get

        let mutable changed = 0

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
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStoreField(target,
                                                                path,
                                                                ({ Kind = MirTransfer(true, cleanup, nested) } as value)) ->
                                                    changed <- changed + 1

                                                    match mutation with
                                                    | "raw" -> [ MirStoreField(target, path, nested) ]
                                                    | "await" ->
                                                        [ MirStoreField(
                                                              target,
                                                              path,
                                                              { value with Kind = MirAwait nested }
                                                          ) ]
                                                    | "non-retiring" ->
                                                        [ MirStoreField(
                                                              target,
                                                              path,
                                                              { value with
                                                                  Kind = MirTransfer(false, cleanup, nested) }
                                                          ) ]
                                                    | "reuse" -> [ instruction; MirEvaluate nested ]
                                                    | "borrowed" ->
                                                        let borrowed =
                                                            function'.Parameters
                                                            |> List.find (fun parameter -> parameter.Mode = Look)

                                                        let alias =
                                                            { nested with
                                                                Kind = MirLoadLocal borrowed.LocalId }

                                                        [ MirStoreField(
                                                              target,
                                                              path,
                                                              { value with
                                                                  Kind = MirTransfer(true, cleanup, alias) }
                                                          ) ]
                                                    | _ -> failwith "unknown transfer mutation"
                                                | _ -> [ instruction ]) }) }) }

        // The structural verifier alone owns these diagnostics (MIR056 transfer, MIR032
        // availability), whatever BUK_VERIFY selects: in the full admission a stricter stage
        // may reject first (the BA8 callee rule rejects the borrowed store with MIR061; ruling
        // BP-R81).
        match MirVerification.verifyUnchecked SemanticGeneric builtins Map.empty Map.empty (forge admitted.Value) with
        | Error problem -> Assert.StartsWith(diagnostic, MirRejection.message problem)
        | Ok _ -> failwith "field storage admitted incomplete ownership"

        Assert.Equal(1, changed)

        // The full admission rejects the forgery too.
        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forge generic |> Result.isError)

    [<Theory;
      InlineData("struct Holder { V: OwnedArray[i32]; } func Set(change h: Holder, take incoming: OwnedArray[i32], take other: OwnedArray[i32]) { h.V = take incoming; h.V = take other; }");
      InlineData("struct Holder { V: i32; } func Set(change h: Holder, incoming: i32) { h.V = incoming; h.V = incoming; }");
      InlineData("union Borrowed { Some(OwnedArray[i32]), None } func Observe(incoming: Borrowed): usize { if incoming is .Some(alias) { return alias.Count(); } return 0; }");
      InlineData("func Forward(take incoming: OwnedArray[i32]): OwnedArray[i32] { return incoming; }");
      Trait("Category", "MIR")>]
    member _.``ownership handoffs preserve independent owners Copy reads aliases and results``(declarations: string) =
        let bound =
            Helpers.bind ("module Main; " + declarations + " export func Main(): i32 { return 42; }")
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        Hir.lower bound
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get

    [<Theory;
      InlineData("struct Holder { V: OwnedArray[i32]; } func Wrap(take incoming: OwnedArray[i32]): Holder { return Holder { V: take incoming }; }");
      InlineData("union Holder { Some(OwnedArray[i32]), None } func Wrap(take incoming: OwnedArray[i32]): Holder { return Holder.Some(take incoming); }");
      InlineData("union Error { Payload(OwnedArray[i32]) } func Wrap(take incoming: OwnedArray[i32]): i32 fails Error { fail Error.Payload(take incoming); }");
      InlineData("func Wrap(take incoming: OwnedArray[i32]): [OwnedArray[i32]; 1] { return [take incoming]; }");
      InlineData("struct Holder { V: OwnedArray[i32]; } func Consume(take value: Holder) {} func Wrap(take incoming: OwnedArray[i32]) { Consume(Holder { V: take incoming }); }");
      InlineData("struct Holder { V: i32; } func Set(change h: Holder, take incoming: Box[i32]) { h.V = incoming.IntoInner(); }");
      InlineData("func Consume(take incoming: List[i32]) { let iterator = incoming.IntoIter(); }");
      InlineData("func Consume(take incoming: SmallList[OwnedArray[i32], 1]) { let iterator = incoming.IntoIter(); }");
      InlineData("func Consume(take incoming: [OwnedArray[i32]; 1]) { let iterator = incoming.IntoIter(); }");
      Trait("Category", "MIR")>]
    member _.``owning constructors and consuming conversions require constituent transfers``(declarations: string) =
        let bound =
            Helpers.bind ("module Main; " + declarations + " export func Main(): i32 { return 42; }")
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

        for retires in [ None; Some false ] do
            let mutable changed = 0

            let rec rewrite (value: MirValue) =
                let kind =
                    match value.Kind with
                    | MirTransfer(true, cleanup, nested) ->
                        changed <- changed + 1

                        match retires with
                        | None -> nested.Kind
                        | Some flag -> MirTransfer(flag, cleanup, nested)
                    | MirUnary(operation, nested) -> MirUnary(operation, rewrite nested)
                    | MirBinary(left, operation, right) -> MirBinary(rewrite left, operation, rewrite right)
                    | MirProduct(typeId, fields) ->
                        MirProduct(typeId, fields |> List.map (fun (field, nested) -> field, rewrite nested))
                    | MirSumCase(typeId, caseId, values) -> MirSumCase(typeId, caseId, List.map rewrite values)
                    | MirFixedArrayValue values -> MirFixedArrayValue(List.map rewrite values)
                    | MirCall(target, values) -> MirCall(target, List.map rewrite values)
                    | MirPass(index, mode, retires, cleanup, nested) ->
                        MirPass(index, mode, retires, cleanup, rewrite nested)
                    | kind -> kind

                { value with Kind = kind }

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
                                                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                        MirStoreLocal(local, rewrite value)
                                                    | MirStoreField(local, path, value) ->
                                                        MirStoreField(local, path, rewrite value)
                                                    | MirEvaluate value -> MirEvaluate(rewrite value)
                                                    | instruction -> instruction)
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirReturn value -> MirReturn(rewrite value)
                                                    | MirFail value -> MirFail(rewrite value)
                                                    | terminator -> terminator) }) }) }

            let actual = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
            Assert.Equal(1, changed)

            match actual with
            | Error message -> Assert.StartsWith("MIR056", message)
            | Ok _ -> failwith "owning handoff admitted an untransferred constituent"

    [<Fact; Trait("Category", "MIR")>]
    member _.``borrowed view read cannot become an owning field``() =
        let bound =
            Helpers.bind
                "module Main; struct Holder { V: OwnedArray[i32]; } func Set(take incoming: OwnedArray[i32], take replacement: OwnedArray[i32], borrowed: View[OwnedArray[i32]]): usize { var h = Holder { V: take incoming }; let count = borrowed.Count(); h.V = take replacement; return count; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable changed = 0

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match function'.Parameters |> List.tryFind (fun parameter -> parameter.Mode = Look) with
                        | None -> function'
                        | Some borrowed ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirStoreField(local, path, value) ->
                                                        changed <- changed + 1

                                                        let alias =
                                                            { Kind = MirLoadLocal borrowed.LocalId
                                                              Type = borrowed.Type }

                                                        MirStoreField(
                                                            local,
                                                            path,
                                                            { value with
                                                                Kind = MirUnary(MirViewRead, alias) }
                                                        )
                                                    | instruction -> instruction) }) }) }

        let actual = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
        Assert.Equal(1, changed)

        match actual with
        | Error message -> Assert.StartsWith("MIR056", message)
        | Ok _ -> failwith "borrowed view read acquired allocation ownership"

    // A constructor's capture transfer must follow every operand that can exit. A
    // storage-capturing closure is an obligation-free storage owner, so source stores it in a
    // field again (CALLABLE-ENV-DROP-001 retired K37 A20's SEM321 rule); the forged MIR places
    // a call after the closure's Take capture.
    [<Fact; Trait("Category", "MIR")>]
    member _.``constructor capture transfer must follow call operands``() =
        let bound =
            Helpers.bind
                "module Main; struct Output { Action: func take(): usize; Tag: i32; } func Later(divisor: i32): i32 { return 42; } func Invoke(take action: func take(): usize): usize { return action(); } func Make(take incoming: OwnedArray[i32]): usize { let tag = Later(1); let output = Output { Action: [take incoming] || incoming.Count(), Tag: tag }; output.Tag; return Invoke(take output.Action); } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let later =
            hir.Bodies |> List.find (fun body -> body.Name = "Later") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

        for mayExit in [ false; true ] do
            let mutable changed = 0

            let forge (body: UncheckedMir) =
                let output = body.Types |> List.find (fun definition -> definition.Name = "Output")
                let tag = output.Fields |> List.find (fun field -> field.Name = "Tag")

                let rewrite (value: MirValue) =
                    match value.Kind with
                    | MirProduct(typeId, fields) when typeId = output.TypeId ->
                        changed <- changed + 1

                        let rec containsCapture (value: MirValue) =
                            match value.Kind with
                            | MirPass(_, Take, true, _, _) -> true
                            | _ -> MirValue.children value |> List.exists containsCapture

                        Assert.True(fields |> List.exists (snd >> containsCapture))

                        let fields =
                            fields
                            |> List.map (fun (field, child) ->
                                if field <> tag.FieldId then
                                    field, child
                                else
                                    let one =
                                        { Kind = MirInt32Constant 1
                                          Type = builtins.I32 }

                                    let argument =
                                        { one with
                                            Kind = MirPass(0, Look, false, None, one) }

                                    field,
                                    { child with
                                        Kind =
                                            if mayExit then
                                                MirCall(later, [ argument ])
                                            else
                                                MirInt32Constant 42 })

                        { value with
                            Kind = MirProduct(typeId, fields) }
                    | _ -> value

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
                                                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                        MirStoreLocal(local, rewrite value)
                                                    | instruction -> instruction) }) }) }

            let actual = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
            Assert.Equal(1, changed)

            match actual, mayExit with
            | Ok _, false -> ()
            | Error message, true -> Assert.StartsWith("MIR056", message)
            | _ -> failwithf "unexpected ordering verdict: %A" actual

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR")>]
    member _.``borrowed storage aliases reject owned stores and ownership transfers``(transfer: bool) =
        let ready =
            Helpers.codegenReadySource
                "module Main; union Holder { Some(OwnedArray[i32]), None } func Borrow(held: Holder, take owned: OwnedArray[i32]): i32 { if held is .Some(alias) { return 42; } return 0; } export func Main(): i32 { return 42; }"

        let mutable injected = false
        let raw = Pipeline.value ready

        let forged =
            { raw with
                Functions =
                    raw.Functions
                    |> List.map (fun function' ->
                        match function'.Parameters |> List.tryFind (fun p -> p.Mode = Take) with
                        | None -> function'
                        | Some owned ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.collect (fun instruction ->
                                                    match instruction with
                                                    | (MirInitializeLocal(alias,
                                                                          { Kind = MirCasePayload _
                                                                            Type = typeId }) | (MirInitializeLocal(alias,
                                                                                                                   { Kind = MirCasePayload _
                                                                                                                     Type = typeId }) | MirStoreLocal(alias,
                                                                                                                                                      { Kind = MirCasePayload _
                                                                                                                                                        Type = typeId }))) when
                                                        typeId = owned.Type
                                                        ->
                                                        injected <- true

                                                        let moved =
                                                            { Kind =
                                                                MirTransfer(
                                                                    true,
                                                                    None,
                                                                    { Kind =
                                                                        MirLoadLocal(
                                                                            if transfer then alias else owned.LocalId
                                                                        )
                                                                      Type = typeId }
                                                                )
                                                              Type = typeId }

                                                        if transfer then
                                                            let destination =
                                                                LocalId.create (LocalId.value alias + 1000000)

                                                            [ instruction
                                                              MirDeclareLocal(destination, false, typeId)
                                                              MirStoreLocal(destination, moved) ]
                                                        else
                                                            [ instruction; MirStoreLocal(alias, moved) ]
                                                    | _ -> [ instruction ]) }) }) }

        Assert.True injected

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Ok _ -> failwith "admitted ownership transfer or fresh allocation into a borrowed storage alias"
        | Error problem -> Assert.Contains((if transfer then "MIR032" else "MIR056"), problem)

    // BORROW-CLOSEOUT-002 C9 IO-1 (CO-R82 (2)): operand origins are presentation facts. Lowering
    // records one per inline call; a body without them is admitted at SemanticGeneric (no verifier
    // reads them); the declaration digest (the native emission planner's key, which `.bki` and
    // codegen partitions follow) is the same with and without them; and outside the model,
    // lowering, their own module and the borrow diagnostics no source names them, so no fact
    // producer, MIR work count or backend can read them. The body's full structural fingerprint
    // hashes them exactly as it hashes SourcePoints.
    [<Fact; Trait("Category", "MIR")>]
    member _.``operand origins change no verdict input, declaration digest or backend input``() =
        let bound =
            Helpers.bind
                "module Main; func Keep(v: i32): i32 { return v; } func Add(a: i32, b: i32): i32 { return a + b; } export func Main(): i32 { return Add(Keep(40), Keep(2)); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable source: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                source <- Some body
                { body with OperandOrigins = [] })
            generic
        |> Helpers.get

        let source = source.Value
        Assert.NotEmpty(source.OperandOrigins)

        Assert.Equal(
            MirAdmission.declarationDigest { source with OperandOrigins = [] },
            MirAdmission.declarationDigest source
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get
            |> Pipeline.codegenReady
            |> Helpers.get

        Assert.Equal(
            MirAdmission.declarationDigest
                { Pipeline.value ready with
                    OperandOrigins = [] },
            Pipeline.verifiedDeclarationFingerprint ready
        )

        let root = Helpers.repositoryRoot AppContext.BaseDirectory

        let readers =
            Directory.EnumerateFiles(Path.Combine(root, "src"), "*.fs", SearchOption.AllDirectories)
            |> Seq.filter (fun path ->
                not (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                && not (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                && (let text = File.ReadAllText path in
                    text.Contains("MirOperandOrigin") || text.Contains("OperandOrigins")))
            |> Seq.map (fun path -> Path.GetFileName path)
            |> Seq.sort
            |> Seq.toList

        Assert.Equal<string list>(
            [ "BorrowDiagnostics.fs"
              "MirLowering.fs"
              "MirModel.fs"
              "MirOperandOrigins.fs" ],
            readers
        )

    // BORROW-CLOSEOUT-002 C9 bp-r211 (CO-R108): the derived-write origin sites are a
    // diagnostics-only side table. It is recorded beside the recovery walk
    // (BorrowRecovery.OriginSites, kept on the issued loan as ScratchRetentionSites)
    // and read only when BorrowExports names the escape: no other source names it,
    // so forwarding, export authentication, the solver and every work charge are
    // independent of it by construction.
    [<Fact; Trait("Category", "MIR")>]
    member _.``scratch retention sites are read only to name the escape``() =
        let root = Helpers.repositoryRoot AppContext.BaseDirectory

        let readers =
            Directory.EnumerateFiles(Path.Combine(root, "src"), "*.fs", SearchOption.AllDirectories)
            |> Seq.filter (fun path ->
                not (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                && not (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                && (let text = File.ReadAllText path in

                    text.Contains("ScratchRetentionSites")
                    || text.Contains("OriginSites")
                    || text.Contains("recoverAllocationBackingWithSites")))
            |> Seq.map (fun path -> Path.GetFileName path)
            |> Seq.sort
            |> Seq.toList

        Assert.Equal<string list>(
            [ "BorrowExports.fs"
              "BorrowIssue.fs"
              "BorrowModel.fs"
              "BorrowRecovery.fs"
              "MirBorrow.fs" ],
            readers
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``source tables share across phases but every ordered input and current function domain remain guarded``
        ()
        =
        let bound =
            Helpers.bind
                "module Main; func Leaf(value: i32): i32 { let copied: i32 = value; return copied; } export func Main(): i32 { return Leaf(42); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable source: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                source <- Some body
                body)
            generic
        |> Helpers.get

        let source = source.Value
        let tables = MirContracts.sourceMetadata ()
        let original = tables source
        Assert.Same(original, tables source)

        let rebuilt =
            { source with
                SourceBlocks = List.map id source.SourceBlocks
                SourceLocals = List.map id source.SourceLocals
                SourcePatternLocals = List.map id source.SourcePatternLocals
                SourcePoints = List.map id source.SourcePoints
                FunctionOrigins = List.map id source.FunctionOrigins
                LocalOrigins = List.map id source.LocalOrigins }

        Assert.Same(original, tables rebuilt)

        let ready =
            generic
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get
            |> Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.Same(original, tables ready)

        let check provider phase (body: UncheckedMir) =
            MirContracts.invalidSourceMetadata
                (MirFacts.functionStructures ())
                provider
                phase
                body
                (body.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                (body.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList)
                (body.ImportedFunctions
                 |> List.map (fun row -> row.FunctionId, row)
                 |> Map.ofList)

        Assert.Equal(None, check tables SemanticGeneric source)
        Assert.Equal(None, check tables CodegenReady ready)

        let mutations =
            [ { source with
                  SourceBlocks = source.SourceBlocks.Head :: source.SourceBlocks }
              { source with
                  SourceLocals = source.SourceLocals.Head :: source.SourceLocals }
              { source with
                  SourcePatternLocals = [ source.SourceLocals.Head ] }
              { source with
                  SourcePoints = source.SourcePoints.Head :: source.SourcePoints }
              { source with
                  FunctionOrigins = source.FunctionOrigins.Head :: source.FunctionOrigins }
              { source with
                  LocalOrigins = source.LocalOrigins.Head :: source.LocalOrigins }
              { source with
                  SourcePoints = List.rev source.SourcePoints }
              { source with
                  FunctionOrigins = List.rev source.FunctionOrigins } ]

        for forged in mutations do
            let seed = tables source
            Assert.Same(seed, tables source)
            Assert.NotSame(seed, tables forged)

            Assert.Equal(
                check (MirContracts.sourceMetadata ()) SemanticGeneric forged,
                check tables SemanticGeneric forged
            )

            Assert.True((check tables SemanticGeneric forged).IsSome)
            // The bounded last entry can be replaced; warm the unchanged seed again.
            let seed = tables source
            Assert.Same(seed, tables source)

        let patternForgery = mutations[2]
        Assert.Same(source.SourceMapProof, patternForgery.SourceMapProof)
        Assert.Equal(Some "invalid source pattern local", check tables SemanticGeneric patternForgery)

        let noFunctions =
            { source with
                Functions = []
                FunctionTemplates = [] }

        let seed = tables source
        Assert.Same(seed, tables noFunctions)
        Assert.Equal(Some "wrong semantic function origin domain", check tables SemanticGeneric noFunctions)
        Assert.Equal(None, check tables Instantiated noFunctions)

        System.Threading.Tasks.Parallel.For(
            0,
            54,
            fun index ->
                let current = if index % 9 = 8 then source else mutations[index % 9]

                Assert.Equal(
                    check (MirContracts.sourceMetadata ()) SemanticGeneric current,
                    check tables SemanticGeneric current
                )
        )
        |> ignore

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Unsafe")>]
    member _.``shared source facts keep unsafe target classification and origin consumption fresh``() =
        let bound =
            Helpers.bind
                "module Main; unsafe func Secret(): i32 { return 42; } export func Main(): i32 { unsafe \"this caller provides the required authority\" { return Secret(); } }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable source: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                source <- Some body
                body)
            generic
        |> Helpers.get

        let source = source.Value
        let tables = MirContracts.sourceMetadata ()

        let check provider (body: UncheckedMir) =
            MirContracts.invalidSourceMetadata
                (MirFacts.functionStructures ())
                provider
                SemanticGeneric
                body
                (body.Types |> List.map (fun row -> row.TypeId, row) |> Map.ofList)
                (body.Functions |> List.map (fun row -> row.FunctionId, row) |> Map.ofList)
                (body.ImportedFunctions
                 |> List.map (fun row -> row.FunctionId, row)
                 |> Map.ofList)

        Assert.NotEmpty(source.UnsafeCalls)
        Assert.Equal(None, check tables source)
        Assert.Equal(None, check tables source)

        let changed =
            { source with
                Functions =
                    source.Functions
                    |> List.map (fun function' ->
                        { function' with
                            UnsafeCallerObligation = false }) }

        Assert.Same(tables source, tables changed)
        Assert.Equal(Some "unsafe call evidence differs from authenticated source", check tables changed)
        Assert.Equal(check (MirContracts.sourceMetadata ()) changed, check tables changed)
        Assert.Equal(None, check tables source)

    // Constants of the SCALAR-001 widths and Rune fit their exact type in HIR and MIR:
    // i32 alone uses the Int32 form, other signed widths an in-range Int64 form, unsigned
    // widths and Rune an in-range unsigned form (Rune also a Unicode scalar value).
    [<Theory;
      InlineData("i8", "signed", "-128", true);
      InlineData("i8", "signed", "128", false);
      InlineData("i8", "signed", "-129", false);
      InlineData("i16", "signed", "32768", false);
      InlineData("i32", "signed", "1", false);
      InlineData("isize", "signed", "-9223372036854775808", true);
      InlineData("u64", "signed", "1", false);
      InlineData("u64", "unsigned", "18446744073709551615", true);
      InlineData("u8", "unsigned", "256", false);
      InlineData("Rune", "unsigned", "1114111", true);
      InlineData("Rune", "unsigned", "55296", false);
      InlineData("Rune", "unsigned", "1114112", false);
      Trait("Category", "MIR")>]
    member _.``HIR and MIR constants fit their exact scalar type``
        (typeName: string, form: string, value: string, admitted: bool)
        =
        let initial = if typeName = "Rune" then "'a'" else "1"

        let source =
            $"module Main; func Probe(): {typeName} {{ return {initial}; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let lowered = Hir.lower bound

        let probe =
            lowered.Bodies
            |> List.find (fun body -> Some body.FunctionId <> lowered.MainFunctionId)

        let hirKind =
            if form = "signed" then
                HirInt64Constant(System.Int64.Parse value)
            else
                HirUnsignedConstant(System.UInt64.Parse value)

        let forgedHir =
            { lowered with
                Bodies =
                    lowered.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = probe.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, returned, origin) ->
                                            HirReturn(local, { returned with Kind = hirKind }, origin)
                                        | statement -> statement) }
                        else
                            body) }

        Assert.Equal(admitted, Hir.verify builtins forgedHir |> Result.isOk)

        let mirKind =
            if form = "signed" then
                MirInt64Constant(System.Int64.Parse value)
            else
                MirUnsignedConstant(System.UInt64.Parse value)

        let instantiated =
            lowered
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Helpers.get

        let forgedMir =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirReturn returned when
                                                            returned.Type <> builtins.I32 || typeName = "i32"
                                                            ->
                                                            MirReturn { returned with Kind = mirKind }
                                                        | terminator -> terminator) }) }) })
                instantiated

        Assert.Equal(admitted, forgedMir |> Result.isOk)

    // A scalar pattern names its subject type and carries inclusive bounds with that
    // type's signedness, inside its domain (Rune: Unicode scalar values) and in order.
    // The HIR verifier rejects a forged width, carrier, bound or order.
    [<Theory;
      InlineData("u8", "u8", "u", "48", "57", true);
      InlineData("u8", "i8", "s", "48", "57", false);
      InlineData("u8", "u16", "u", "48", "57", false);
      InlineData("u8", "u8", "s", "48", "57", false);
      InlineData("u8", "u8", "u", "48", "256", false);
      InlineData("u8", "u8", "u", "57", "48", false);
      InlineData("i8", "i8", "s", "-128", "127", true);
      InlineData("i8", "i8", "s", "-129", "0", false);
      InlineData("i8", "i8", "u", "0", "1", false);
      InlineData("i32", "i32", "s", "-2147483648", "2147483647", true);
      InlineData("i32", "i32", "s", "0", "2147483648", false);
      InlineData("i32", "i64", "s", "0", "1", false);
      InlineData("i64", "i64", "s", "-9223372036854775808", "9223372036854775807", true);
      InlineData("u64", "u64", "u", "0", "18446744073709551615", true);
      InlineData("Rune", "Rune", "u", "97", "122", true);
      InlineData("Rune", "Rune", "u", "55296", "55296", false);
      InlineData("Rune", "Rune", "u", "0", "1114112", false);
      InlineData("Rune", "u32", "u", "97", "122", false);
      Trait("Category", "MIR")>]
    member _.``HIR scalar patterns name their subject type and fit it``
        (subjectName: string, patternName: string, carrier: string, lower: string, upper: string, admitted: bool)
        =
        let literal = if subjectName = "Rune" then "'a'" else "1"

        let source =
            $"module Main; func Probe(value: {subjectName}): i32 {{ return match value {{ {literal} => 1, _ => 0, }}; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let typeOf name =
            match name with
            | "u8" -> builtins.U8
            | "u16" -> builtins.U16
            | "u32" -> builtins.U32
            | "u64" -> builtins.U64
            | "i8" -> builtins.I8
            | "i32" -> builtins.I32
            | "i64" -> builtins.I64
            | "Rune" -> builtins.Rune
            | _ -> failwithf "unknown type %s" name

        let bound' text =
            if carrier = "s" then
                SignedPatternValue(System.Int64.Parse text)
            else
                UnsignedPatternValue(System.UInt64.Parse text)

        let forged = HirScalarPattern(typeOf patternName, bound' lower, bound' upper)
        let lowered = Hir.lower bound
        let mutable replaced = 0

        let forgedHir =
            { lowered with
                Bodies =
                    lowered.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local,
                                                ({ Kind = HirMatch(subject, subjectLocal, first :: rest, result) } as value),
                                                origin) ->
                                        replaced <- replaced + 1

                                        HirReturn(
                                            local,
                                            { value with
                                                Kind =
                                                    HirMatch(
                                                        subject,
                                                        subjectLocal,
                                                        { first with Pattern = forged } :: rest,
                                                        result
                                                    ) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        Assert.Equal(1, replaced)
        Assert.Equal(admitted, Hir.verify builtins forgedHir |> Result.isOk)

    // MIR has no pattern form: a scalar pattern lowers to comparisons with constants of
    // the subject type, so the MIR verifier owns the width and carrier of every compared
    // constant: another type, a signed carrier on an unsigned type, an out-of-width value
    // or a surrogate Rune is rejected.
    [<Theory;
      InlineData("u8", "u", "48", "u8", true);
      InlineData("u8", "u", "48", "i8", false);
      InlineData("u8", "u", "48", "u16", false);
      InlineData("u8", "i32", "48", "i32", false);
      InlineData("u8", "s", "48", "u8", false);
      InlineData("u8", "u", "256", "u8", false);
      InlineData("i8", "s", "-128", "i8", true);
      InlineData("i8", "s", "128", "i8", false);
      InlineData("i8", "u", "0", "i8", false);
      InlineData("Rune", "u", "97", "Rune", true);
      InlineData("Rune", "u", "55296", "Rune", false);
      InlineData("Rune", "i32", "97", "Rune", false);
      Trait("Category", "MIR")>]
    member _.``MIR scalar pattern comparisons use constants of the subject type``
        (subjectName: string, carrier: string, value: string, constantName: string, admitted: bool)
        =
        let lower, upper =
            match subjectName with
            | "u8" -> "b'0'", "b'9'"
            | "i8" -> "-128", "-1"
            | _ -> "'a'", "'z'"

        let source =
            $"module Main; func Probe(value: {subjectName}): i32 {{ return match value {{ {lower}..={upper} => 1, _ => 0, }}; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let typeOf name =
            match name with
            | "u8" -> builtins.U8
            | "i8" -> builtins.I8
            | "u16" -> builtins.U16
            | "Rune" -> builtins.Rune
            | _ -> builtins.I32

        let subjectType = typeOf subjectName
        let constantType = typeOf constantName

        let constantKind =
            match carrier with
            | "i32" -> MirInt32Constant(System.Int32.Parse value)
            | "s" -> MirInt64Constant(System.Int64.Parse value)
            | _ -> MirUnsignedConstant(System.UInt64.Parse value)

        let instantiated =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Helpers.get

        let mutable replaced = 0

        let rec forge (value: MirValue) =
            match value.Kind with
            | MirBinary(subject, MirGreaterEqual, _) when subject.Type = subjectType ->
                replaced <- replaced + 1

                { value with
                    Kind =
                        MirBinary(
                            subject,
                            MirGreaterEqual,
                            { Kind = constantKind
                              Type = constantType }
                        ) }
            | MirBinary(left, operation, right) ->
                { value with
                    Kind = MirBinary(forge left, operation, forge right) }
            | _ -> value

        let forgedMir =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirBranch(condition, success, failure) ->
                                                            MirBranch(forge condition, success, failure)
                                                        | terminator -> terminator) }) }) })
                instantiated

        Assert.True(replaced >= 1)
        Assert.Equal(admitted, forgedMir |> Result.isOk)

    [<Fact; Trait("Category", "MIR")>]
    member _.``failure-set casts and membership tests reject malformed shapes``() =
        // E = B | Third widens into A | B | Third and is selected back by a typed arm.
        let bound =
            Helpers.bind
                "module Main; export union Never {} enum A { One } enum B { Two } enum Third { Three } func ReadSet(): i32 fails B | Third { fail Third.Three; } func ReadAll(): i32 fails A | B | Third { fail Third.Three; } func Forward[E](func read(): i32 fails E): i32 fails E | A { return try read(); } func Pick[E](error: E): i32 { return 5; } func Wide[E](func read(): i32 fails E | A): i32 { return read() catch { error: A => 1, other: E => Pick[E](other), }; } export func Main(): i32 { let injected = Forward[B | Third](ReadSet) catch { _ => 37, }; return injected + Wide[B | Third](ReadAll); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let instantiated =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Helpers.get

        let rec rewrite (forge: MirValue -> MirValue option) (value: MirValue) =
            match forge value with
            | Some replaced -> replaced
            | None ->
                match value.Kind with
                | MirTransfer(retires, cleanup, nested) ->
                    { value with
                        Kind = MirTransfer(retires, cleanup, rewrite forge nested) }
                | MirUnary(operation, nested) ->
                    { value with
                        Kind = MirUnary(operation, rewrite forge nested) }
                | _ -> value

        let mutable admitted: UncheckedMir option = None

        let admit forge =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    admitted <- Some program

                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirInitializeLocal(local, value) ->
                                                            MirInitializeLocal(local, rewrite forge value)
                                                        | MirStoreLocal(local, value) ->
                                                            MirStoreLocal(local, rewrite forge value)
                                                        | instruction -> instruction)
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirBranch(condition, success, failure) ->
                                                            MirBranch(rewrite forge condition, success, failure)
                                                        | MirFail value -> MirFail(rewrite forge value)
                                                        | MirReturn value -> MirReturn(rewrite forge value)
                                                        | terminator -> terminator) }) }) })
                instantiated

        let rejects (code: string) forge =
            match admit forge with
            | Error problem -> Assert.StartsWith(code, problem)
            | Ok _ -> failwithf "malformed failure-set MIR was admitted (expected %s)" code

        admit (fun _ -> None) |> Helpers.get |> ignore
        let program = admitted.Value

        let rec values (value: MirValue) =
            value :: (MirValue.children value |> List.collect values)

        let all =
            program.Functions
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    (block.Instructions |> List.collect MirInstruction.values)
                    @ (block.Terminator |> Option.toList |> List.collect MirTerminator.values)))
            |> List.collect values

        // The widening injection and the narrowing selection both use the one set cast,
        // and the selection is guarded by a membership test.
        Assert.True(
            (all
             |> List.filter (fun value ->
                 match value.Kind with
                 | MirUnary(MirFailureSetCast, _) -> true
                 | _ -> false)
             |> List.length)
            >= 2
        )

        Assert.Contains(
            all,
            fun value ->
                match value.Kind with
                | MirUnary(MirFailureSetTest _, _) -> true
                | _ -> false
        )

        // The widened set. The pre-C21 stale form put the whole set-valued payload in one of
        // its member cases; the verifier rejects that payload (MIR020).
        let staleCase =
            program.Types
            |> List.pick (fun (definition: MirTypeDefinition) ->
                match definition.Kind with
                | MirFailureSet members when members.Length = 3 ->
                    Some(definition.TypeId, definition.Cases.Head.CaseId)
                | _ -> None)

        // A cast whose target's members do not nest with its source's.
        rejects "MIR084" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetCast, operand) when operand.Type = fst staleCase ->
                Some
                    { value with
                        Kind =
                            MirUnary(
                                MirFailureSetCast,
                                { Kind = MirInt32Constant 1
                                  Type = builtins.I32 }
                            ) }
            | _ -> None)

        // A membership test repeating a member, and one naming nothing.
        rejects "MIR085" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetTest members, operand) ->
                Some
                    { value with
                        Kind = MirUnary(MirFailureSetTest(members.Head :: members), operand) }
            | _ -> None)

        // A test admitting a member outside the narrowed target selects nothing sound.
        rejects "MIR086" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetTest members, operand) ->
                Some
                    { value with
                        Kind = MirUnary(MirFailureSetTest(builtins.I32 :: members), operand) }
            | _ -> None)

        rejects "MIR085" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetTest _, operand) ->
                Some
                    { value with
                        Kind = MirUnary(MirFailureSetTest [], operand) }
            | _ -> None)

        // A narrowing that no membership test selects.
        rejects "MIR086" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetTest _, _) ->
                Some
                    { value with
                        Kind = MirBooleanConstant true }
            | _ -> None)

        rejects "MIR020" (fun value ->
            match value.Kind with
            | MirUnary(MirFailureSetCast, operand) when value.Type = fst staleCase ->
                Some
                    { value with
                        Kind = MirSumCase(fst staleCase, snd staleCase, [ operand ]) }
            | _ -> None)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); HostileTestId("S20-OPAQUE-CHANGE-ROW")>]
    member _.``MIR Change pass requires imported opaque Change operation``(invoking: bool) =
        let source =
            if invoking then
                "module Main; opaque Hidden { Value: i32; } func Bump(change item: i32) [noalloc] { item = 42; return; } func Borrow(change value: MutView[Hidden]): MutView[i32] [borrows(result, value), backed_by(result, value)] { return value.Value; } func Probe(change hidden: Hidden): i32 { let seen = hidden.Value; var local = seen; Bump(change local); return local; } export func Main(): i32 { return 42; }"
            else
                "module Main; opaque Hidden { Value: i32; } func Bump(change item: i32) [noalloc, no_panic, no_trap] { item = 42; return; } func Borrow(change value: MutView[Hidden]): MutView[i32] [borrows(result, value), backed_by(result, value)] { return value.Value; } func Probe(change hidden: Hidden): i32 { let seen = hidden.Value; var local = seen; Bump(change local); return local; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let local = Hir.lower bound
        let hidden = local.Types |> List.find (fun definition -> definition.Name = "Hidden")

        let probeId =
            local.Bodies |> List.find (fun body -> body.Name = "Probe") |> _.FunctionId

        let borrowId =
            local.Bodies |> List.find (fun body -> body.Name = "Borrow") |> _.FunctionId

        let bumpId =
            local.Bodies |> List.find (fun body -> body.Name = "Bump") |> _.FunctionId

        let generic = local |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable sourceBody: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                sourceBody <- Some body
                body)
            generic
        |> Helpers.get
        |> ignore

        let sourceBody = sourceBody.Value

        let imported =
            { sourceBody with
                Types =
                    sourceBody.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = hidden.TypeId then
                            { definition with ModuleOwned = false }
                        else
                            definition) }

        let authority = MirAuthority.captureEventEffectAuthority builtins Map.empty imported

        let admitWith authority candidate =
            MirAuthority.verifyEventEffectAuthority authority candidate
            |> Result.bind (fun _ ->
                MirVerification.verifyUncheckedWithWork
                    ignore
                    SemanticGeneric
                    builtins
                    authority.ConcurrencyPrimitives
                    authority.ConcurrencySignatures
                    authority.ImportedOpaqueBodyIds
                    authority.OpaqueAccessRows
                    authority.ImportedFunctionIds
                    authority.FieldProjectionFunctionIds
                    authority.OpaqueOwnerRows
                    authority.OpaqueOwnedTypes
                    authority.SealedTypes
                    authority.SealedOwnedTypes
                    authority.ContractStates
                    candidate
                |> Result.mapError MirRejection.message)

        let admit = admitWith authority

        admit imported |> Helpers.get |> ignore

        let hiddenField = Assert.Single hidden.Fields
        let borrowed = imported.OpaqueAccessRows[borrowId]
        let mutableChange = hidden.TypeId, hiddenField.FieldId, OpaqueMutView, AccessChange
        Assert.Contains(mutableChange, borrowed.Operations)

        let lookOnlyBorrow =
            { imported with
                OpaqueAccessRows =
                    imported.OpaqueAccessRows
                    |> Map.add
                        borrowId
                        { borrowed with
                            Operations =
                                borrowed.Operations
                                |> Set.remove mutableChange
                                |> Set.add (hidden.TypeId, hiddenField.FieldId, OpaqueMutView, AccessLook) } }

        let lookOnlyAuthority =
            MirAuthority.captureEventEffectAuthority builtins Map.empty lookOnlyBorrow

        match admitWith lookOnlyAuthority lookOnlyBorrow with
        | Error problem -> Assert.StartsWith("MIR018 invalid opaque field authority", problem)
        | Ok _ -> failwith "MIR admitted a mutable opaque field view under a Look-only row"

        let mutable changed = 0

        let forge (body: UncheckedMir) =
            let hidden = body.Types |> List.find (fun definition -> definition.Name = "Hidden")
            let field = Assert.Single hidden.Fields

            let probe =
                body.Functions |> List.find (fun function' -> function'.FunctionId = probeId)

            let hiddenParameter = Assert.Single probe.Parameters
            let access = body.OpaqueAccessRows[probe.FunctionId]
            Assert.Contains((hidden.TypeId, field.FieldId, OpaqueDirect, AccessLook), access.Operations)
            Assert.DoesNotContain((hidden.TypeId, field.FieldId, OpaqueDirect, AccessChange), access.Operations)

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> probe.FunctionId then
                            function'
                        else
                            let replacement: MirValue =
                                { Kind =
                                    MirField(
                                        { Kind = MirLoadLocal hiddenParameter.LocalId
                                          Type = hidden.TypeId },
                                        field.FieldId
                                    )
                                  Type = field.Type }

                            let rewrite (arguments: MirValue list) =
                                arguments
                                |> List.map (fun argument ->
                                    match argument.Kind with
                                    | MirPass(index, Change, retires, cleanup, _) ->
                                        changed <- changed + 1

                                        { argument with
                                            Kind = MirPass(index, Change, retires, cleanup, replacement) }
                                    | _ -> argument)

                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirEvaluate({ Kind = MirCall(target, arguments) } as value) when
                                                        target = bumpId
                                                        ->
                                                        MirEvaluate
                                                            { value with
                                                                Kind = MirCall(target, rewrite arguments) }
                                                    | instruction -> instruction)
                                            Terminator =
                                                block.Terminator
                                                |> Option.map (function
                                                    | MirInvokePanic(target, arguments, success, panic) when
                                                        target = bumpId
                                                        ->
                                                        MirInvokePanic(target, rewrite arguments, success, panic)
                                                    | terminator -> terminator) }) }) }

        match admit (forge imported) with
        | Error problem -> Assert.StartsWith("MIR018 invalid opaque field authority", problem)
        | Ok _ -> failwith "MIR admitted Change through a Look-only opaque row"

        Assert.Equal(1, changed)

        let mutable transfers = 0

        let retiringField =
            { imported with
                Functions =
                    imported.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> probeId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | (MirInitializeLocal(local, ({ Kind = MirField _ } as fieldValue)) | (MirInitializeLocal(local,
                                                                                                                                              ({ Kind = MirField _ } as fieldValue)) | MirStoreLocal(local,
                                                                                                                                                                                                     ({ Kind = MirField _ } as fieldValue)))) ->
                                                        transfers <- transfers + 1

                                                        MirStoreLocal(
                                                            local,
                                                            { fieldValue with
                                                                Kind = MirTransfer(true, None, fieldValue) }
                                                        )
                                                    | instruction -> instruction) }) }) }

        Assert.Equal(1, transfers)

        match admit retiringField with
        | Error problem -> Assert.StartsWith("MIR018 invalid opaque field authority", problem)
        | Ok _ -> failwith "MIR admitted a retiring opaque field under a Look-only row"

    // Exit spills exist only from reclaim insertion on (MirReclaimPlan.spillExit): a body before
    // Primitive that records one would let the borrow solve read a local as an exit value it never
    // checked (MirAuthority.validExitSpills).
    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authority refuses an exit spill recorded before reclaim insertion``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { let value = 42; return value; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable sourceBody: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                sourceBody <- Some body
                body)
            generic
        |> Helpers.get
        |> ignore

        let body = sourceBody.Value
        Assert.Equal(SemanticGeneric, body.Phase)
        let authority = MirAuthority.captureEventEffectAuthority builtins Map.empty body
        MirAuthority.verifyEventEffectAuthority authority body |> Helpers.get |> ignore

        let main =
            body.Functions |> List.find (fun function' -> not function'.Blocks.IsEmpty)

        let spilled =
            main.Blocks
            |> List.collect _.Instructions
            |> List.pick (MirInstruction.declaration >> Option.map (fun (local, _, _) -> local))

        let forged =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = main.FunctionId then
                            { function' with
                                ExitSpills = [ spilled ] }
                        else
                            function') }

        match MirAuthority.verifyEventEffectAuthority authority forged with
        | Error problem -> Assert.StartsWith("MIR063 boundary event effect authority mismatch", problem)
        | Ok _ -> failwith "MIR admitted an exit spill recorded before Primitive"

    [<Fact; Trait("Category", "MIR"); HostileTestId("S20-OPAQUE-TAKE-ROW")>]
    member _.``opaque owner field Take carries its exact operation row``() =
        let source =
            "module Main; @move_only struct Payload { Value: i32; } @move_only opaque Hidden { Value: Payload; } func Extract(take hidden: Hidden): Payload { return take hidden.Value; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let local = Hir.lower bound
        let hidden = local.Types |> List.find (fun definition -> definition.Name = "Hidden")

        let extractId =
            local.Bodies |> List.find (fun body -> body.Name = "Extract") |> _.FunctionId

        let generic = local |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable lowered: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                lowered <- Some body
                body)
            generic
        |> Helpers.get
        |> ignore

        let field = Assert.Single hidden.Fields
        let row = lowered.Value.OpaqueAccessRows[extractId]
        Assert.Contains((hidden.TypeId, field.FieldId, OpaqueDirect, AccessTake), row.Operations)

    [<Fact; Trait("Category", "MIR"); HostileTestId("S20-SEALED-CASE-TAKE-ROW")>]
    member _.``MIR rejects foreign sealed case retirement under a Look-only row``() =
        let source =
            "module Main; sealed union Choice { Some(i32), Empty } func Inspect(value: Choice): i32 { return match value { .Some(item) => item, .Empty => 0, }; } export func Main(): i32 { return Inspect(Choice.Some(42)); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let local = Hir.lower bound
        let choice = local.Types |> List.find (fun definition -> definition.Name = "Choice")

        let inspectId =
            local.Bodies |> List.find (fun body -> body.Name = "Inspect") |> _.FunctionId

        let field = choice.Cases |> List.collect _.Fields |> List.exactlyOne
        let generic = local |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable lowered: UncheckedMir option = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                lowered <- Some body
                body)
            generic
        |> Helpers.get
        |> ignore

        let body = lowered.Value

        let access: MirOpaqueAccess =
            { Construction = Set.empty
              Fields = Set.singleton (choice.TypeId, field.FieldId)
              Operations = Set.singleton (choice.TypeId, field.FieldId, OpaqueDirect, AccessLook) }

        let imported =
            { body with
                Types =
                    body.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = choice.TypeId then
                            { definition with ModuleOwned = false }
                        else
                            definition)
                OpaqueAccessRows = Map.add inspectId access body.OpaqueAccessRows }

        let authority = MirAuthority.captureEventEffectAuthority builtins Map.empty imported

        let admit candidate =
            MirAuthority.verifyEventEffectAuthority authority candidate
            |> Result.bind (fun _ ->
                MirVerification.verifyUncheckedWithWork
                    ignore
                    SemanticGeneric
                    builtins
                    authority.ConcurrencyPrimitives
                    authority.ConcurrencySignatures
                    authority.ImportedOpaqueBodyIds
                    authority.OpaqueAccessRows
                    authority.ImportedFunctionIds
                    authority.FieldProjectionFunctionIds
                    authority.OpaqueOwnerRows
                    authority.OpaqueOwnedTypes
                    authority.SealedTypes
                    authority.SealedOwnedTypes
                    authority.ContractStates
                    candidate
                |> Result.mapError MirRejection.message)

        admit imported |> Helpers.get |> ignore

        let mutable changed = 0

        let forged =
            { imported with
                Functions =
                    imported.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> inspectId then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | (MirInitializeLocal(local,
                                                                          ({ Kind = MirCasePayload _ } as payload)) | (MirInitializeLocal(local,
                                                                                                                                          ({ Kind = MirCasePayload _ } as payload)) | MirStoreLocal(local,
                                                                                                                                                                                                    ({ Kind = MirCasePayload _ } as payload)))) ->
                                                        changed <- changed + 1

                                                        MirStoreLocal(
                                                            local,
                                                            { payload with
                                                                Kind = MirTransfer(true, None, payload) }
                                                        )
                                                    | instruction -> instruction) }) }) }

        Assert.Equal(1, changed)

        match admit forged with
        | Error problem -> Assert.StartsWith("MIR190 sealed payload extraction is module-owned", problem)
        | Ok _ -> failwith "MIR admitted foreign sealed case retirement under a Look-only row"

    [<Fact; Trait("Category", "MIR"); HostileTestId("ASTRA-001-OPAQUE-MIR-OWNER")>]
    member _.``MIR rejects forged external represented opaque construction and projection``() =
        let source =
            "module Main; opaque Hidden: i32 { } func Make(): Hidden { return Hidden { Value: 1 }; } func Read(value: Hidden): i32 { return value.Value; } export func Main(): i32 { return 0; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun (body: UncheckedMir) ->
                    { body with
                        Types =
                            body.Types
                            |> List.map (fun definition ->
                                match definition.Kind with
                                | MirOpaque _ -> { definition with ModuleOwned = false }
                                | _ -> definition) })
                generic
        with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwith "MIR admitted forged external opaque construction or projection"

        let forgeAccessAuthority (body: UncheckedMir) =
            match body.OpaqueAccessRows |> Map.toList with
            | (functionId, access) :: _ ->
                { body with
                    OpaqueAccessRows =
                        body.OpaqueAccessRows
                        |> Map.add
                            functionId
                            { access with
                                Fields = Set.add (TypeId.create 999999, FieldId.create 999999) access.Fields } }
            | [] -> failwith "expected an authenticated opaque access row"

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeAccessAuthority generic with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwith "MIR admitted forged opaque access authority"

    [<Fact; Trait("Category", "MIR")>]
    member _.``SemanticGeneric cleanup facts honor generic Look and Change authority``() =
        let source =
            "module Main; func Observe[T](value: T): T requires T: Copy { return value; } func Edit[T](change value: T): T requires T: Copy { return value; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let concrete =
            Helpers.codegenReadySource
                "module Main; @move_only struct Token { Value: i32; } struct Holder { Item: Token; } func Observe(value: Holder): i32 { let item = value.Item; return item.Value; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let concreteDefinitions =
            concrete.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let concreteArrays =
            concrete.FixedArrays
            |> List.map (fun array -> array.TypeId, array)
            |> Map.ofList

        let holder =
            concrete.Types |> List.find (fun definition -> definition.Name = "Holder")

        let concreteFunction =
            concrete.Functions
            |> List.find (fun function' ->
                function'.Parameters
                |> List.exists (fun parameter -> parameter.Type = holder.TypeId))

        let concreteRoot =
            concreteFunction.Parameters
            |> List.find (fun parameter -> parameter.Type = holder.TypeId)
            |> _.LocalId

        let projectedLocal =
            concreteFunction.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local,
                                      { Kind = MirField({ Kind = MirLoadLocal owner; Type = _ }, _)
                                        Type = _ }) | (MirInitializeLocal(local,
                                                                          { Kind = MirField({ Kind = MirLoadLocal owner
                                                                                              Type = _ },
                                                                                            _)
                                                                            Type = _ }) | MirStoreLocal(local,
                                                                                                        { Kind = MirField({ Kind = MirLoadLocal owner
                                                                                                                            Type = _ },
                                                                                                                          _)
                                                                                                          Type = _ })))
                | MirSnapshotLocal(local,
                                   { Kind = MirField({ Kind = MirLoadLocal owner; Type = _ }, _)
                                     Type = _ }) when owner = concreteRoot -> Some local
                | _ -> None)
            |> List.tryHead

        Assert.True(projectedLocal.IsSome)

        let concreteBorrowed =
            MirReclaimPlan.borrowedLocals
                CodegenReady
                Set.empty
                (MirFacts.copyQueries builtins concreteDefinitions concreteArrays CopyBounds.concrete).Bound
                concreteDefinitions
                Set.empty
                concreteFunction

        Assert.True(concreteBorrowed.Contains concreteRoot)
        Assert.True(concreteBorrowed.Contains projectedLocal.Value)

        let mutable observed = false

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    let genericParameterTypes =
                        body.FunctionTemplates
                        |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                        |> Set.ofList

                    let definitions =
                        body.Types
                        |> List.map (fun definition -> definition.TypeId, definition)
                        |> Map.ofList

                    let arrays =
                        body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

                    Assert.Equal(2, body.FunctionTemplates.Length)

                    let copyBound =
                        body.FunctionTemplates
                        |> Seq.collect _.Constraints
                        |> Seq.map (fun constraint' ->
                            constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments)
                        |> GenericBounds.copyBoundsOf

                    let facts: MirRetirementFacts =
                        { Builtins = builtins
                          Definitions = definitions
                          FixedArrays = arrays
                          ExactCleanupOwners = Set.empty
                          CopyBound = CopyBounds.concrete }

                    for template in body.FunctionTemplates do
                        let parameter = template.Function.Parameters |> List.exactlyOne

                        Assert.True(parameter.Mode = Look || parameter.Mode = Change)

                        let borrowedUnder bound =
                            MirReclaimPlan.borrowedLocals
                                SemanticGeneric
                                genericParameterTypes
                                (MirFacts.copyQueries builtins definitions arrays bound).Bound
                                definitions
                                Set.empty
                                template.Function

                        // Unproven, a Look parameter of a type parameter is borrowed (GC4, D-4);
                        // its `requires T: Copy` bound makes it a copy. A Change root never is.
                        Assert.Equal(
                            (parameter.Mode = Look),
                            (borrowedUnder CopyBounds.concrete).Contains parameter.LocalId
                        )

                        Assert.False((borrowedUnder copyBound).Contains parameter.LocalId)

                        let target = LocalId.create (LocalId.value parameter.LocalId + 1000000)
                        let block = template.Function.Blocks.Head

                        let forgedValue =
                            { Kind =
                                MirField(
                                    { Kind = MirLoadLocal parameter.LocalId
                                      Type = parameter.Type },
                                    FieldId.create 1000000
                                )
                              Type = parameter.Type }

                        let forgedBlock =
                            { block with
                                Instructions =
                                    [ MirDeclareLocal(target, false, parameter.Type)
                                      MirStoreLocal(target, forgedValue) ]
                                Terminator = None }

                        let forgedFunction =
                            { template.Function with
                                Blocks = [ forgedBlock ] }

                        let reject =
                            MirCleanupVerification.invalidTransferPlacement
                                SemanticGeneric
                                builtins
                                body.Types
                                definitions
                                [ forgedFunction ]
                                genericParameterTypes
                                facts
                                (MirFacts.copyQueries builtins definitions arrays facts.CopyBound).Bound

                        let missingAuthorityAccepts =
                            MirCleanupVerification.invalidTransferPlacement
                                SemanticGeneric
                                builtins
                                body.Types
                                definitions
                                [ forgedFunction ]
                                Set.empty
                                facts
                                (MirFacts.copyQueries builtins definitions arrays facts.CopyBound).Bound

                        // A projection out of an unproven Look parameter is its borrowed alias
                        // (D-4); out of a Change parameter of a type parameter it is a move.
                        Assert.Equal(
                            (if parameter.Mode = Change then
                                 Some forgedFunction.FunctionId
                             else
                                 None),
                            reject
                        )

                        Assert.True(missingAuthorityAccepts.IsNone)
                        observed <- true

                    body)
                generic

        Assert.True(observed)
        Assert.Equal(Ok(), result)

    [<Fact; Trait("Category", "MIR")>]
    member _.``empty store paths require exact mutable view payloads``() =
        let bound =
            Helpers.bind
                "module Main; struct Cell { Value: i32; } export func Main(): i32 { var cell = Cell { Value: 0 }; cell.Value = 42; return cell.Value; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirStoreField(local, _, value) ->
                                                            changed <- changed + 1
                                                            MirStoreField(local, [], value)
                                                        | instruction -> instruction) }) }) })
                generic

        Assert.Equal(1, changed)

        match result with
        | Error problem -> Assert.Contains("MIR057", problem)
        | Ok _ -> failwith "MIR admitted an empty store path on a nominal owner"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MutView payload reclaims require an exact adjacent store``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Holder { V: List[i32]; } func Head(values: List[i32]): i32 { return match values.GetChecked(0) { .Some(v) => v, .None => 0, }; } export func Main(in storage: Allocator): i32 { var a = List[i32].Create(1) catch { _ => trap, }; var c: [List[i32]; 1] = [List[i32].Create(1) catch { _ => trap, }]; a.AddReserved(42); c[0] = a; return Head(c[0]); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            source
            |> Helpers.bindKernelFixture context
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let findTarget (program: UncheckedMir) =
            program.Functions
            |> List.tryPick (fun function' ->
                function'.Blocks
                |> List.tryPick (fun block ->
                    block.Instructions
                    |> List.indexed
                    |> List.tryPick (fun (index, instruction) ->
                        match instruction, List.tryItem (index + 1) block.Instructions with
                        | MirStorageReclaim { Root = root
                                              FieldPath = []
                                              Type = payload },
                          Some(MirStoreField(stored, [], value)) when stored = root && value.Type = payload ->
                            let carrier =
                                function'.Blocks
                                |> List.collect _.Instructions
                                |> List.tryPick (function
                                    | MirDeclareLocal(local, _, typeId) when local = root -> Some typeId
                                    | _ -> None)

                            let isMutViewPayload =
                                carrier
                                |> Option.exists (fun carrierType ->
                                    program.Types
                                    |> List.exists (fun definition ->
                                        definition.TypeId = carrierType && definition.Kind = MirMutView payload))

                            if isMutViewPayload then
                                Some(function'.FunctionId, block.Id, index, payload)
                            else
                                None
                        | _ -> None)))
            |> Option.get

        let wrongPayload (program: UncheckedMir) =
            let targetFunction, targetBlock, targetIndex, _ = findTarget program

            { program with
                Functions =
                    program.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    if function'.FunctionId <> targetFunction || block.Id <> targetBlock then
                                        block
                                    else
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.mapi (fun index instruction ->
                                                    if index = targetIndex then
                                                        match instruction with
                                                        | MirStorageReclaim place ->
                                                            MirStorageReclaim { place with Type = builtins.I32 }
                                                        | _ -> instruction
                                                    else
                                                        instruction) }) }) }

        let nonAdjacentStore (program: UncheckedMir) =
            let targetFunction, targetBlock, targetIndex, _ = findTarget program

            { program with
                Functions =
                    program.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    if function'.FunctionId <> targetFunction || block.Id <> targetBlock then
                                        block
                                    else
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.indexed
                                                |> List.collect (fun (index, instruction) ->
                                                    if index = targetIndex then
                                                        [ instruction
                                                          MirEvaluate
                                                              { Kind = MirUnitConstant
                                                                Type = builtins.Unit } ]
                                                    else
                                                        [ instruction ]) }) }) }

        Assert.True(Pipeline.tryAdmitCodegenReadyUnchecked id ready |> Result.isOk)
        Assert.True(Pipeline.tryAdmitCodegenReadyUnchecked wrongPayload ready |> Result.isError)
        Assert.True(Pipeline.tryAdmitCodegenReadyUnchecked nonAdjacentStore ready |> Result.isError)

    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``fixed-array index verifiers independently reject type and place mutations``(place: bool, ready: bool) =
        let bound =
            Helpers.bind
                "module Main; export func Main(): i32 { let values = [42]; let index: usize = 0; return values[index]; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                let statements =
                    body.Statements
                    |> List.map (function
                        | HirReturn(local, ({ Kind = HirBinary(left, HirFixedArrayIndex, right) } as value), origin) ->
                            changed <- changed + 1

                            let left, right =
                                if place then
                                    { left with
                                        Type = builtins.Bool
                                        Kind =
                                            HirFixedArray
                                                [ { Kind = HirInt32Constant 42
                                                    Type = builtins.I32
                                                    Origin = left.Origin } ] },
                                    right
                                else
                                    left,
                                    { right with
                                        Kind = HirBooleanConstant false
                                        Type = builtins.Bool }

                            HirReturn(
                                local,
                                { value with
                                    Kind = HirBinary(left, HirFixedArrayIndex, right) },
                                origin
                            )
                        | statement -> statement)

                { body with Statements = statements })

        Assert.Equal(1, changed)

        match Hir.verify builtins { hir with Bodies = bodies } with
        | Error problem -> Assert.Contains("HIR058", problem)
        | Ok _ -> failwith "HIR admitted a forged fixed-array index"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admit =
            if ready then
                let program =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite program
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        changed <- 0

        let result =
            admit (fun program ->
                let functions =
                    program.Functions
                    |> List.map (fun body ->
                        let blocks =
                            body.Blocks
                            |> List.map (fun block ->
                                let terminator =
                                    match block.Terminator with
                                    | Some(MirCheckedBinary(left,
                                                            MirFixedArrayIndex,
                                                            right,
                                                            resultType,
                                                            success,
                                                            panic)) ->
                                        changed <- changed + 1

                                        let left, right =
                                            if place then
                                                { left with
                                                    Kind =
                                                        MirFixedArrayValue
                                                            [ { Kind = MirInt32Constant 42
                                                                Type = builtins.I32 } ] },
                                                right
                                            else
                                                left,
                                                { right with
                                                    Kind = MirBooleanConstant false
                                                    Type = builtins.Bool }

                                        Some(
                                            MirCheckedBinary(
                                                left,
                                                MirFixedArrayIndex,
                                                right,
                                                resultType,
                                                success,
                                                panic
                                            )
                                        )
                                    | terminator -> terminator

                                { block with Terminator = terminator })

                        { body with Blocks = blocks })

                { program with Functions = functions })

        Assert.Equal(1, changed)

        match result with
        | Error problem -> Assert.Contains("MIR073", problem)
        | Ok _ -> failwith "MIR admitted a forged fixed-array index"

    // Direct Span and MutableSpan receivers share the fixed-array index admission: a
    // forged index type or a forged result token type is rejected by HIR (HIR058, or
    // HIR004 at the return statement for the result type) and by MIR at SemanticGeneric
    // and CodegenReady (MIR073).
    [<Theory; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("AsSpan", false, false); InlineData("AsSpan", true, false)>]
    [<InlineData("AsSpan", false, true); InlineData("AsSpan", true, true)>]
    [<InlineData("AsMutableSpan", false, false); InlineData("AsMutableSpan", true, false)>]
    [<InlineData("AsMutableSpan", false, true); InlineData("AsMutableSpan", true, true)>]
    member _.``direct span index verifiers independently reject index and result type mutations``
        (view: string, result: bool, ready: bool)
        =
        let bound =
            Helpers.bind
                $"module Main; export func Main(): i32 {{ var values: [i32; 1] = [42]; let s = values.{view}(); let index: usize = 0; return s[index]; }}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                let statements =
                    body.Statements
                    |> List.map (function
                        | HirReturn(local, ({ Kind = HirBinary(left, HirFixedArrayIndex, right) } as value), origin) ->
                            changed <- changed + 1

                            let value =
                                if result then
                                    { value with Type = builtins.Bool }
                                else
                                    { value with
                                        Kind =
                                            HirBinary(
                                                left,
                                                HirFixedArrayIndex,
                                                { right with
                                                    Kind = HirBooleanConstant false
                                                    Type = builtins.Bool }
                                            ) }

                            HirReturn(local, value, origin)
                        | statement -> statement)

                { body with Statements = statements })

        Assert.Equal(1, changed)

        // A forged result type no longer matches the returned local, which the statement
        // verifier checks before the index expression (HIR004).
        match Hir.verify builtins { hir with Bodies = bodies } with
        | Error problem -> Assert.Contains((if result then "HIR004" else "HIR058"), problem)
        | Ok _ -> failwith "HIR admitted a forged span index"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admit =
            if ready then
                let program =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite program
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        changed <- 0

        let outcome =
            admit (fun program ->
                { program with
                    Functions =
                        program.Functions
                        |> List.map (fun body ->
                            { body with
                                Blocks =
                                    body.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Terminator =
                                                match block.Terminator with
                                                | Some(MirCheckedBinary(left,
                                                                        MirFixedArrayIndex,
                                                                        right,
                                                                        resultType,
                                                                        success,
                                                                        panic)) ->
                                                    changed <- changed + 1

                                                    if result then
                                                        Some(
                                                            MirCheckedBinary(
                                                                left,
                                                                MirFixedArrayIndex,
                                                                right,
                                                                builtins.Bool,
                                                                success,
                                                                panic
                                                            )
                                                        )
                                                    else
                                                        Some(
                                                            MirCheckedBinary(
                                                                left,
                                                                MirFixedArrayIndex,
                                                                { right with
                                                                    Kind = MirBooleanConstant false
                                                                    Type = builtins.Bool },
                                                                resultType,
                                                                success,
                                                                panic
                                                            )
                                                        )
                                                | terminator -> terminator }) }) })

        Assert.Equal(1, changed)

        match outcome with
        | Error problem -> Assert.Contains("MIR073", problem)
        | Ok _ -> failwith "MIR admitted a forged span index"

    [<Theory; Trait("Category", "MIR"); InlineData("missing"); InlineData("known"); InlineData("arguments")>]
    member _.``unused generic inherent recipe retains its exact declaration origin``(mutation: string) =
        let bound =
            Helpers.bind
                "module Main; interface Reader { func Read[M](self, value: M): i32; } struct Cell[A] { Value: A; func Read[M](self, value: M): i32 { return 42; } } conform Cell[i32] to Reader; export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let missing, _ = SemanticContext.addFunction bound.Module.Context

        let instantiated =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Helpers.get

        Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Helpers.get
        let mutable changed = false

        let result =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    let recipe = Assert.Single program.FunctionApplications
                    Assert.False recipe.Concrete
                    Assert.DoesNotContain(program.Functions, fun body -> body.FunctionId = missing)
                    Assert.NotEqual(recipe.TemplateFunctionId, missing)
                    changed <- true

                    { program with
                        FunctionApplications =
                            [ match mutation with
                              | "missing" ->
                                  { recipe with
                                      TemplateFunctionId = missing }
                              | "known" ->
                                  { recipe with
                                      TemplateFunctionId = program.Functions.Head.FunctionId }
                              | "arguments" ->
                                  { recipe with
                                      Arguments = builtins.Bool :: recipe.Arguments.Tail }
                              | _ -> failwith "unknown mutation" ] })
                instantiated

        Assert.True changed

        match result with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwithf "accepted altered unused recipe %s" mutation

    [<Theory;
      Trait("Category", "MIR");
      InlineData("owner");
      InlineData("missing");
      InlineData("scope");
      InlineData("result")>]
    member _.``generic inherent dispatch authenticates the exact instantiated recipe``(mutation: string) =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct Pair[A,B] { First: A; Second: B; func Read(self): i32 { return 42; } } conform[X,Y] Pair[Y,X] to Reader; func ReadOne[R](value: R): i32 requires R: Reader { return value.Read(); } export func Main(): i32 { let first = Pair[bool,i32] { First: true, Second: 17 }; let second = Pair[i32,bool] { First: 25, Second: false }; if ReadOne(first) != 42 { return 0; } return ReadOne(second); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Helpers.get
        let mutable changed = false

        let result =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    let recipe =
                        program.FunctionApplications
                        |> List.find (fun application -> not application.Concrete)

                    let concrete =
                        program.FunctionApplications
                        |> List.find (fun application ->
                            application.Concrete
                            && application.TemplateFunctionId = recipe.TemplateFunctionId)

                    changed <- true

                    match mutation with
                    | "owner" ->
                        { program with
                            FunctionApplications =
                                program.FunctionApplications
                                |> List.map (fun application ->
                                    if application.FunctionId = recipe.FunctionId then
                                        { application with
                                            Arguments = List.rev application.Arguments }
                                    else
                                        application) }
                    | "missing" ->
                        { program with
                            FunctionApplications =
                                program.FunctionApplications
                                |> List.filter (fun application -> application.FunctionId <> concrete.FunctionId)
                            Functions =
                                program.Functions
                                |> List.filter (fun body -> body.FunctionId <> concrete.FunctionId) }
                    | "scope" ->
                        { program with
                            FunctionApplications =
                                program.FunctionApplications
                                |> List.map (fun application ->
                                    if application.FunctionId = recipe.FunctionId then
                                        { application with
                                            Arguments =
                                                program.Interfaces.Head.SelfTypeId :: application.Arguments.Tail }
                                    else
                                        application) }
                    | "result" ->
                        { program with
                            Functions =
                                program.Functions
                                |> List.map (fun body ->
                                    if body.FunctionId = concrete.FunctionId then
                                        { body with ResultType = builtins.Bool }
                                    else
                                        body) }
                    | _ -> failwith "unknown mutation")
                instantiated

        Assert.True changed

        match result with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwithf "accepted forged generic dispatch %s" mutation

    [<Theory;
      Trait("Category", "MIR");
      InlineData("template");
      InlineData("owner");
      InlineData("method");
      InlineData("missing");
      InlineData("kind");
      InlineData("result")>]
    member _.``generic default dispatch authenticates the exact instantiated recipe``(mutation: string) =
        let source =
            "module Main; interface Echo { type Item; func Generic[T](take value: T): T [pure, noalloc] { return value; } } interface Unused { func Generic[T](take value: T): T [pure, noalloc] { return value; } } struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } struct Other { Value: i32; } conform Other to Echo { type Item = i32; } func GenericOwner[O,T](take value: T): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return number + 22; } return 0; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get
        Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Helpers.get
        let mutable changed = false

        // Instantiation rewrites resolved defaults to MirCall. Instantiated
        // admission re-runs the shared resolver only on remaining interface
        // dispatch, so restore those calls before forging application facts.
        let restoreUnresolvedDispatch (program: UncheckedMir) =
            let echo =
                program.Interfaces
                |> List.find (fun interface' -> not interface'.AssociatedTypes.IsEmpty)

            let genericMethod =
                echo.Methods |> List.find (fun method' -> method'.Parameters.Length = 1)

            let templateId = genericMethod.DefaultImplementation.Value

            let concretes =
                program.FunctionApplications
                |> List.filter (fun application -> application.TemplateFunctionId = templateId && application.Concrete)

            Assert.Equal(2, concretes.Length)

            let prefixLength = 1 + echo.Parameters.Length + echo.AssociatedTypes.Length

            let slotByArguments =
                program.FunctionApplications
                |> List.filter (fun application -> application.TemplateFunctionId = genericMethod.FunctionId)
                |> List.map (fun application -> application.Arguments, application.FunctionId)
                |> Map.ofList

            let targets =
                concretes
                |> List.choose (fun concrete ->
                    if concrete.Arguments.Length < prefixLength then
                        None
                    else
                        match Map.tryFind (concrete.Arguments |> List.skip prefixLength) slotByArguments with
                        | None -> None
                        | Some slot ->
                            Some(concrete.FunctionId, (List.head concrete.Arguments, echo.InterfaceId, slot)))
                |> Map.ofList

            Assert.Equal(2, targets.Count)

            let rec rewriteValue (value: MirValue) =
                match value.Kind with
                | MirCall(target, arguments) ->
                    let arguments = arguments |> List.map rewriteValue

                    match Map.tryFind target targets with
                    | Some(subject, interfaceId, slot) ->
                        { value with
                            Kind = MirInterfaceCall(subject, interfaceId, slot, arguments, []) }
                    | None ->
                        { value with
                            Kind = MirCall(target, arguments) }
                | MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments) ->
                    { value with
                        Kind =
                            MirInterfaceCall(
                                subject,
                                interfaceId,
                                slot,
                                arguments |> List.map rewriteValue,
                                interfaceArguments
                            ) }
                | MirPass(index, mode, retires, disarm, passed) ->
                    { value with
                        Kind = MirPass(index, mode, retires, disarm, rewriteValue passed) }
                | MirTransfer(retires, cleanup, transferred) ->
                    { value with
                        Kind = MirTransfer(retires, cleanup, rewriteValue transferred) }
                | _ -> value

            let rewriteTerminator =
                function
                | MirReturn value -> MirReturn(rewriteValue value)
                | MirFail value -> MirFail(rewriteValue value)
                | MirBranch(value, yes, no) -> MirBranch(rewriteValue value, yes, no)
                | MirTryResult(value, okCase, success, errorCase, failure) ->
                    MirTryResult(rewriteValue value, okCase, success, errorCase, failure)
                | MirInvoke(target, arguments, success, failure) ->
                    let arguments = arguments |> List.map rewriteValue

                    match Map.tryFind target targets with
                    | Some(subject, interfaceId, slot) ->
                        MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure, [])
                    | None -> MirInvoke(target, arguments, success, failure)
                | MirInvokeNoPanic(target, arguments, success) ->
                    let arguments = arguments |> List.map rewriteValue

                    match Map.tryFind target targets with
                    | Some(subject, interfaceId, slot) ->
                        MirInterfaceInvokeNoPanic(subject, interfaceId, slot, arguments, success, [])
                    | None -> MirInvokeNoPanic(target, arguments, success)
                | MirInvokePanic(target, arguments, success, panic) ->
                    let arguments = arguments |> List.map rewriteValue

                    match Map.tryFind target targets with
                    | Some(subject, interfaceId, slot) ->
                        MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic, [])
                    | None -> MirInvokePanic(target, arguments, success, panic)
                | terminator -> terminator

            { program with
                Functions =
                    program.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, rewriteValue value)
                                                | MirSnapshotLocal(local, value) ->
                                                    MirSnapshotLocal(local, rewriteValue value)
                                                | MirEvaluate value -> MirEvaluate(rewriteValue value)
                                                | instruction -> instruction)
                                        Terminator = block.Terminator |> Option.map rewriteTerminator }) }) }

        Pipeline.tryAdmitInstantiatedUnchecked restoreUnresolvedDispatch instantiated
        |> Helpers.get

        let result =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    let echo =
                        program.Interfaces
                        |> List.find (fun interface' -> not interface'.AssociatedTypes.IsEmpty)

                    let unused =
                        program.Interfaces
                        |> List.find (fun interface' ->
                            interface'.AssociatedTypes.IsEmpty
                            && (interface'.Methods
                                |> List.exists (fun method' -> method'.Parameters.Length = 1 && method'.HasDefault)))

                    let genericMethod =
                        echo.Methods |> List.find (fun method' -> method'.Parameters.Length = 1)

                    let templateId = genericMethod.DefaultImplementation.Value
                    let unusedTemplate = unused.Methods.Head.DefaultImplementation.Value
                    let ownerType = program.Types |> List.find (fun value -> value.Name = "Owner")
                    let otherType = program.Types |> List.find (fun value -> value.Name = "Other")

                    let ownerConformance =
                        program.Conformances
                        |> List.find (fun conformance ->
                            conformance.TargetTypeId = ownerType.TypeId
                            && conformance.InterfaceId = echo.InterfaceId)

                    Assert.True(
                        ownerConformance.MethodBindings
                        |> List.exists (fun binding ->
                            binding.Slot = genericMethod.FunctionId
                            && binding.Target = templateId
                            && binding.Kind = DefaultFulfillment)
                    )

                    let concretes =
                        program.FunctionApplications
                        |> List.filter (fun application ->
                            application.TemplateFunctionId = templateId && application.Concrete)

                    Assert.Equal(2, concretes.Length)
                    Assert.NotEqual(templateId, unusedTemplate)
                    let restored = restoreUnresolvedDispatch program
                    changed <- true

                    match mutation with
                    | "template" ->
                        { restored with
                            FunctionApplications =
                                restored.FunctionApplications
                                |> List.map (fun application ->
                                    if application.TemplateFunctionId = templateId && application.Concrete then
                                        { application with
                                            TemplateFunctionId = unusedTemplate }
                                    else
                                        application) }
                    | "owner" ->
                        { restored with
                            FunctionApplications =
                                restored.FunctionApplications
                                |> List.map (fun application ->
                                    if application.FunctionId = concretes.Head.FunctionId then
                                        { application with
                                            Arguments = otherType.TypeId :: application.Arguments.Tail }
                                    else
                                        application) }
                    | "method" ->
                        { restored with
                            FunctionApplications =
                                restored.FunctionApplications
                                |> List.map (fun application ->
                                    if application.FunctionId = concretes.Head.FunctionId then
                                        { application with
                                            Arguments = application.Arguments |> List.rev }
                                    else
                                        application) }
                    | "missing" ->
                        { restored with
                            FunctionApplications =
                                restored.FunctionApplications
                                |> List.filter (fun application -> application.FunctionId <> concretes.Head.FunctionId)
                            Functions =
                                restored.Functions
                                |> List.filter (fun body -> body.FunctionId <> concretes.Head.FunctionId) }
                    | "kind" ->
                        { restored with
                            Conformances =
                                restored.Conformances
                                |> List.map (fun conformance ->
                                    if conformance.ConformanceId = ownerConformance.ConformanceId then
                                        { conformance with
                                            MethodBindings =
                                                conformance.MethodBindings
                                                |> List.map (fun binding ->
                                                    if binding.Slot = genericMethod.FunctionId then
                                                        { binding with
                                                            Kind = InherentFulfillment }
                                                    else
                                                        binding) }
                                    else
                                        conformance) }
                    | "result" ->
                        { restored with
                            Functions =
                                restored.Functions
                                |> List.map (fun body ->
                                    if body.FunctionId = concretes.Head.FunctionId then
                                        { body with ResultType = builtins.Bool }
                                    else
                                        body) }
                    | _ -> failwith "unknown mutation")
                instantiated

        Assert.True changed

        match result with
        | Error problem -> Assert.StartsWith("MIR", problem)
        | Ok _ -> failwithf "accepted forged generic default dispatch %s" mutation

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``interface dispatcher composes block capture disposition``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } interface Dispatcher { func Dispatch(must_drop func take action(): i32 fails i32): i32 fails i32; } enum Policy { Value } conform Policy to Dispatcher { func Dispatch(must_drop func take action(): i32 fails i32): i32 fails i32 { return try action(); } } func Work(take owner: Resource): i32 fails i32 { return try Policy.Dispatch(|| { owner.Close(); return 42; }); } export func Main(): i32 { return Work(Resource { Value: 42 }) catch { error => error, }; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                let policy = body.Types |> List.find (fun value -> value.Name = "Policy")

                let conformance =
                    body.Conformances |> List.find (fun value -> value.TargetTypeId = policy.TypeId)

                let binding = Assert.Single conformance.MethodBindings
                let slot, target = binding.Slot, binding.Target
                let mutable rewritten = 0

                let functions =
                    body.Functions
                    |> List.map (fun function' ->
                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                let terminator =
                                    match block.Terminator with
                                    | Some(MirInvoke(invoked, values, success, failure)) when invoked = target ->
                                        rewritten <- rewritten + 1

                                        Some(
                                            MirInterfaceInvoke(
                                                policy.TypeId,
                                                conformance.InterfaceId,
                                                slot,
                                                values,
                                                success,
                                                failure,
                                                []
                                            )
                                        )
                                    | Some(MirInvokeFailurePanic(invoked, values, success, failure, panic)) when
                                        invoked = target
                                        ->
                                        rewritten <- rewritten + 1

                                        Some(
                                            MirInterfaceInvokeFailurePanic(
                                                policy.TypeId,
                                                conformance.InterfaceId,
                                                slot,
                                                values,
                                                success,
                                                failure,
                                                panic,
                                                []
                                            )
                                        )
                                    | other -> other

                                { block with Terminator = terminator })

                        { function' with Blocks = blocks })

                Assert.Equal(1, rewritten)
                { body with Functions = functions })
            generic
        |> Helpers.get
        |> ignore

        Helpers.codegenReadySource source |> ignore

    [<Theory; InlineData("return 42;"); InlineData("fail 42;"); InlineData("panic;"); Trait("Category", "MIR")>]
    member _.``consuming defer requires execution on each controlled exit``(ending: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Work(take owner: Resource): i32 fails i32 {{ defer {{ owner.Close(); }} {ending} }} export func Main(): i32 {{ return Work(Resource {{ Value: 42 }}) catch {{ value => value, }}; }}"

        let ready = Helpers.codegenReadySource source
        let mutable removed = 0

        let rewrite (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if
                            function'.FailureType.IsNone
                            || not (function'.Parameters |> List.exists (fun parameter -> parameter.Mode = Take))
                        then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.filter (function
                                                    | MirEvaluate { Kind = MirCall(_, arguments) } when
                                                        arguments
                                                        |> List.exists (fun value ->
                                                            match value.Kind with
                                                            | MirPass(_, Take, true, _, _) -> true
                                                            | _ -> false)
                                                        ->
                                                        removed <- removed + 1
                                                        false
                                                    | _ -> true) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.True(removed > 0)
            Assert.True(message.StartsWith("MIR055") || message.StartsWith("MIR057"), message)
        | Ok _ -> failwith "consuming defer without lowered execution was admitted"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``sealed metadata authority covers interface methods and generic applications``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; interface Counter { func Bump(change self) [access change self]; } struct State { Value: i32; } func Touch[T](change value: State, ignored: T) [access change value.Value] { value.Value = value.Value + 1; return; } export func Main(): i32 { var state = State { Value: 41 }; Touch[i32](change state, 0); return state.Value; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Interfaces =
                    hir.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        AccessSummary = AccessSummary.independent }) }) }

        match Hir.extendPrimitiveAuthority forgedHir with
        | Error problem -> Assert.StartsWith("HIR055", problem)
        | Ok _ -> failwith "HIR authority accepted forged interface method metadata"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                { interface' with
                                    Methods =
                                        interface'.Methods
                                        |> List.map (fun method' ->
                                            { method' with
                                                AccessSummary = AccessSummary.independent }) }) })
                generic
        with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "MIR authority accepted forged interface method metadata"

        let ready = Helpers.codegenReadySource source
        let mutable changedApplication = false

        match
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                if not (AccessSummary.accesses function'.AccessSummary).IsEmpty then
                                    changedApplication <- true

                                    { function' with
                                        AccessSummary = AccessSummary.independent }
                                else
                                    function') })
                ready
        with
        | Error problem ->
            Assert.True(changedApplication)
            Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "MIR authority accepted forged application metadata"

    [<Fact;
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      HostileTestId("PROTOCOL-PHASE-FORGERY");
      PrimitiveFamilyEvidence("protocols", "hir-forgery-denial", "PROTOCOL-PHASE-FORGERY");
      PrimitiveFamilyEvidence("protocols", "mir-forgery-denial", "PROTOCOL-PHASE-FORGERY")>]
    member _.``authenticated protocol identity cannot be rebound after binding``() =
        for identity, name in BuiltinProtocolIdentity.all do
            Assert.Equal(Some identity, BuiltinProtocolIdentity.tryParse name)

        let cases =
            [ "Buk.Std.Kernel",
              "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.FromProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(value: S): Self fails NumericConversionError [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.TryFromProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export interface Iterator { func Next(change self): i32; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.IteratorProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; @default_noop export interface Discharge[T] { func Discharge(take value: T) [noalloc, no_panic, no_trap]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.DischargeProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.EqProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export enum Ordering { Less, Equal, Greater } export interface Eq { func Equals(self, other: Self): bool [pure, noalloc]; } export interface Ord requires Self: Eq { func Compare(self, other: Self): Ordering [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.OrdProtocol ]

        for package, source, identity in cases do
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let hir =
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
                |> Helpers.get
                |> fun bound -> Hir.lower { Module = bound; Main = None }

            Assert.True(hir.AuthenticatedProtocols.ContainsKey identity)

            let counterfeit: HirInterface = hir.Interfaces |> List.last

            let forgedHir =
                { hir with
                    AuthenticatedProtocols = hir.AuthenticatedProtocols |> Map.add identity counterfeit.InterfaceId }

            match Hir.verifyLibrary builtins forgedHir with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged protocol identity reached verified HIR"

            match Hir.extendPrimitiveAuthority forgedHir with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged protocol identity re-minted HIR authority"

            let generic =
                hir |> Hir.verifyLibrary builtins |> Helpers.get |> Pipeline.lower builtins

            match
                generic
                |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
                    { body with
                        AuthenticatedProtocols =
                            body.AuthenticatedProtocols |> Map.add identity counterfeit.InterfaceId })
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged protocol identity reached verified MIR"

    [<Fact;
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      HostileTestId("AUTHENTICATED-TYPE-PHASE-FORGERY");
      PrimitiveFamilyEvidence("semantic-support-types", "hir-forgery-denial", "AUTHENTICATED-TYPE-PHASE-FORGERY");
      PrimitiveFamilyEvidence("semantic-support-types", "mir-forgery-denial", "AUTHENTICATED-TYPE-PHASE-FORGERY");
      PrimitiveFamilyEvidence("atomic-support-types", "hir-forgery-denial", "AUTHENTICATED-TYPE-PHASE-FORGERY");
      PrimitiveFamilyEvidence("atomic-support-types", "mir-forgery-denial", "AUTHENTICATED-TYPE-PHASE-FORGERY")>]
    member _.``authenticated source type identities cannot be rebound or resealed``() =
        let render identity =
            let key = AuthenticatedTypeIdentity.stableKey identity
            let parts = key.Split('/')
            let package = parts[0]
            let moduleName = parts[1]
            let name = parts[3]
            let shape = AuthenticatedTypeIdentity.shape identity

            let genericParameters =
                match shape.GenericParameters with
                | [] -> ""
                | values -> "[" + String.concat "," values + "]"

            let typeAt index = shape.GenericParameters[index]

            let fields =
                shape.Fields
                |> List.map (fun (field, fieldType) ->
                    $"{field}: {AuthenticatedTypeIdentity.fieldSourceType shape fieldType};")
                |> String.concat " "

            let cases =
                shape.Cases
                |> List.map (fun (caseName, indices) ->
                    match indices with
                    | [] -> caseName
                    | values -> caseName + "(" + (values |> List.map typeAt |> String.concat ",") + ")")
                |> String.concat ", "

            let declaration =
                match shape.Kind with
                | AuthenticatedStruct -> $"struct {name}{genericParameters} {{ {fields} }}"
                | AuthenticatedUnion -> $"union {name}{genericParameters} {{ {cases} }}"
                | AuthenticatedEnum -> $"enum {name} {{ {cases} }}"
                | AuthenticatedOpaque -> $"opaque {name}: i32;"

            package, $"module {moduleName}; export {declaration} export func Probe(): i32 {{ return 0; }}", identity

        let cases = AuthenticatedTypeIdentity.all |> List.map render

        for package, source, identity in cases do
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let hir =
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None None (Helpers.canonicalStdAuthority package) context
                |> Helpers.get
                |> fun bound -> Hir.lower { Module = bound; Main = None }

            Assert.True(hir.AuthenticatedTypes.ContainsKey identity)

            let forged =
                { hir with
                    AuthenticatedTypes = hir.AuthenticatedTypes |> Map.add identity builtins.I32 }

            match Hir.verifyLibrary builtins forged with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged authenticated type reached verified HIR"

            match Hir.extendPrimitiveAuthority forged with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged authenticated type re-minted HIR authority"

            let generic =
                hir |> Hir.verifyLibrary builtins |> Helpers.get |> Pipeline.lower builtins

            match
                generic
                |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
                    { body with
                        AuthenticatedTypes = body.AuthenticatedTypes |> Map.add identity builtins.I32 })
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged authenticated type reached verified MIR"

    // A call result, callable-call result or projected field may carry the callable
    // contract it was coerced to only when that contract admits its own (G1C2). Forging
    // the scoped target contract to no_panic makes the retype inadmissible to HIR and MIR.
    [<Theory; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("call", "HIR026 invalid call signature", "MIR003");
      InlineData("panicking-call", "HIR026 invalid call signature", "MIR034");
      InlineData("callable-call", "HIR079 invalid callable invocation", "MIR034");
      InlineData("nopanic-callable-call", "HIR079 invalid callable invocation", "MIR079");
      InlineData("field", "HIR010 invalid field projection", "MIR018");
      InlineData("effect-call", "HIR026 invalid call signature", "MIR003");
      InlineData("effect-field", "HIR010 invalid field projection", "MIR018");
      InlineData("bounded", "HIR024 invalid interface call signature", "MIR031")>]
    member _.``callable coercion retypes need an admitting contract in HIR and MIR``
        (shape: string, hirError: string, mirError: string)
        =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let prefix =
            "module Main; func Apply(take body: scoped func take()) { return; } func Wrap(take f: func take()): func take() { return f; } func Risky(take f: func take(), n: i32): func take() { let k = 10 / n; return f; } func Make(): func take() { return || { return; }; } struct Holder { F: func take(); } interface Maker { func Make(self): func take(); } struct Marker { Tag: u8; } conform Marker to Maker { func Make(self): func take() { return || { return; }; } } "
            // The forged contract makes `Through`'s interface call fail too (MIR031), and DS1
            // reports the first failing function in source order; each shape keeps only its own
            // retype, so every row names its own rule.
            + (if shape = "bounded" then
                   "func Through[T](value: T) requires T: Maker { Apply(value.Make()); } "
               else
                   "")

        let main =
            match shape with
            | "call"
            | "effect-call" -> "Apply(Wrap(|| { return; }));"
            | "panicking-call" -> "Apply(Risky(|| { return; }, 2));"
            | "callable-call" -> "let mk: func(): func take() = || Make(); Apply(mk());"
            | "bounded" -> "let m = Marker { Tag: 1 }; Through(m);"
            | "nopanic-callable-call" -> "let mk: no_panic func(): func take() = || || { return; }; Apply(mk());"
            | _ -> "let h = Holder { F: || { return; } }; Apply(take h.F);"

        let hir =
            Helpers.parse (prefix + "export func Main(): i32 { " + main + " return 42; }")
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgeHir (program: HirProgram) =
            { program with
                Types =
                    program.Types
                    |> List.map (fun (definition: HirTypeDefinition) ->
                        match definition.Kind with
                        | HirCallable contract when contract.Scoped ->
                            { definition with
                                Kind =
                                    HirCallable(
                                        if shape.StartsWith("effect-") then
                                            { contract with Effects = Set.empty }
                                        else
                                            { contract with NoPanic = true }
                                    ) }
                        | _ -> definition) }

        Assert.Equal(Error hirError, Hir.verify builtins (forgeHir hir) |> Result.map ignore)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            { body with
                Types =
                    body.Types
                    |> List.map (fun (definition: MirTypeDefinition) ->
                        match definition.Kind with
                        | MirCallable contract when contract.Scoped ->
                            { definition with
                                Kind =
                                    MirCallable(
                                        if shape.StartsWith("effect-") then
                                            { contract with Effects = Set.empty }
                                        else
                                            { contract with NoPanic = true }
                                    ) }
                        | _ -> definition) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic with
        | Error problem -> Assert.Contains(mirError, problem)
        | Ok _ -> failwith "MIR admitted a callable retype its contract does not admit"

    [<Fact; Trait("Category", "Callable")>]
    member _.``callable widening cannot invent noalloc``() =
        match
            Helpers.bind
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32 [noalloc]): i32 { return action(); } export func Main(): i32 { let broad: scoped func(): i32 = Value; return Apply(broad); }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | Ok _ -> failwith "broad callable was strengthened to noalloc"

    [<Fact; Trait("Category", "Callable")>]
    member _.``unsafe callable identity and invocation remain explicit``() =
        let source body =
            "module Main; unsafe func Value(): i32 { return 42; } export func Main(): i32 { "
            + body
            + " }"

        match Helpers.bind (source "let action: scoped func(): i32 = Value; return 0;") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "unsafe target became a safe callable"

        match Helpers.bind (source "let action: unsafe scoped func(): i32 = Value; return action();") with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM240")
        | Ok _ -> failwith "unsafe callable invoked without a reason"

        Helpers.bind (
            source
                "unsafe \"the target contract is accepted by this test\" { let action: unsafe scoped func(): i32 = Value; return action(); }"
        )
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable address effects are authenticated by HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Value(): i32 { if false { panic; } return 42; } export func Main(): i32 { let action: scoped func(): i32 = Value; return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let strengthenHir (program: HirProgram) =
            let mutable changed = false

            let types =
                program.Types
                |> List.map (fun (definition: HirTypeDefinition) ->
                    match definition.Kind with
                    | HirCallable contract ->
                        changed <- true

                        { definition with
                            Kind = HirCallable { contract with NoPanic = true } }
                    | _ -> definition)

            Assert.True(changed)
            { program with Types = types }

        Assert.Equal(Error "HIR060 invalid function-pointer address", Hir.verify builtins (strengthenHir hir))

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let strengthenMir (body: UncheckedMir) =
            let mutable changed = false

            let types =
                body.Types
                |> List.map (fun (definition: MirTypeDefinition) ->
                    match definition.Kind with
                    | MirCallable contract ->
                        changed <- true

                        { definition with
                            Kind = MirCallable { contract with NoPanic = true } }
                    | _ -> definition)

            Assert.True(changed)
            { body with Types = types }

        match Pipeline.tryAdmitSemanticGenericUnchecked strengthenMir generic with
        | Error problem -> Assert.Contains("MIR078", problem)
        | Ok _ -> failwith "MIR callable address exceeded its no_panic contract"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``unsafe callable addresses are authenticated by HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; unsafe func Value(): i32 { return 42; } unsafe func Other(): i32 { return 7; } export func Main(): i32 { unsafe \"the unsafe callable target is intentionally acquired\" { let action: unsafe scoped func(): i32 = Value; return 42; } }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let other =
            hir.Bodies |> List.find (fun body -> body.Name = "Other") |> _.FunctionId

        let rec forgeStatement =
            function
            | HirLocalDeclaration(local, mutable', ({ Kind = HirFunctionAddress _ } as value), origin) ->
                HirLocalDeclaration(
                    local,
                    mutable',
                    { value with
                        Kind = HirFunctionAddress other },
                    origin
                )
            | HirBlock(statements, origin) -> HirBlock(List.map forgeStatement statements, origin)
            | statement -> statement

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.Name = "Main" then
                            { body with
                                Statements = List.map forgeStatement body.Statements }
                        else
                            body) }

        match Hir.verify builtins forgedHir with
        | Error problem -> Assert.Contains("HIR080", problem)
        | Ok _ -> failwith "HIR function-address target changed without matching source evidence"

        let eraseUnsafe (types: HirTypeDefinition list) =
            types
            |> List.map (fun definition ->
                match definition.Kind with
                | HirCallable contract when contract.UnsafeCallerObligation ->
                    { definition with
                        Kind =
                            HirCallable
                                { contract with
                                    UnsafeCallerObligation = false } }
                | _ -> definition)

        Assert.Equal(
            Error "HIR060 invalid function-pointer address",
            Hir.verify
                builtins
                { hir with
                    Types = eraseUnsafe hir.Types }
        )

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMirTarget (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = hir.MainFunctionId.Value then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | (MirInitializeLocal(local,
                                                                          ({ Kind = MirFunctionAddress _ } as value)) | (MirInitializeLocal(local,
                                                                                                                                            ({ Kind = MirFunctionAddress _ } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                        ({ Kind = MirFunctionAddress _ } as value)))) ->
                                                        MirStoreLocal(
                                                            local,
                                                            { value with
                                                                Kind = MirFunctionAddress other }
                                                        )
                                                    | instruction -> instruction) }) }
                        else
                            function') }

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeMirTarget generic with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "MIR function-address target changed without matching source evidence"

        let relocationHir =
            Helpers.parse
                "module Main; export type Work = unsafe scoped func(): i32; unsafe func Value(): i32 { return 42; } func Relocate(input: Work): i32 { unsafe \"the unsafe callable target is intentionally acquired here\" { let action: Work = Value; } let forwarded: Work = input; return 42; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let relocationFunction =
            relocationHir.Bodies
            |> List.find (fun body -> body.Name = "Relocate")
            |> _.FunctionId

        let relocationGeneric =
            relocationHir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let relocateMirCallSite (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> relocationFunction then
                            function'
                        else
                            let instructions = function'.Blocks |> List.collect _.Instructions

                            let address =
                                instructions
                                |> List.pick (function
                                    | (MirInitializeLocal(_, ({ Kind = MirFunctionAddress _ } as value)) | (MirInitializeLocal(_,
                                                                                                                               ({ Kind = MirFunctionAddress _ } as value)) | MirStoreLocal(_,
                                                                                                                                                                                           ({ Kind = MirFunctionAddress _ } as value)))) ->
                                        Some value
                                    | _ -> None)

                            let forwarded =
                                instructions
                                |> List.pick (function
                                    | (MirInitializeLocal(_, ({ Kind = MirLoadLocal _ } as value)) | (MirInitializeLocal(_,
                                                                                                                         ({ Kind = MirLoadLocal _ } as value)) | MirStoreLocal(_,
                                                                                                                                                                               ({ Kind = MirLoadLocal _ } as value)))) when
                                        value.Type = address.Type
                                        ->
                                        Some value
                                    | _ -> None)

                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | (MirInitializeLocal(local, { Kind = MirFunctionAddress _ }) | (MirInitializeLocal(local,
                                                                                                                                        { Kind = MirFunctionAddress _ }) | MirStoreLocal(local,
                                                                                                                                                                                         { Kind = MirFunctionAddress _ }))) ->
                                                        MirStoreLocal(local, forwarded)
                                                    | (MirInitializeLocal(local, ({ Kind = MirLoadLocal _ } as value)) | (MirInitializeLocal(local,
                                                                                                                                             ({ Kind = MirLoadLocal _ } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                   ({ Kind = MirLoadLocal _ } as value)))) when
                                                        value.Type = address.Type
                                                        ->
                                                        MirStoreLocal(local, address)
                                                    | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked relocateMirCallSite relocationGeneric with
        | Error problem -> Assert.Contains("unsafe call evidence", problem)
        | Ok _ -> failwith "MIR unsafe authority moved to a different source site"

        let eraseMirUnsafe (body: UncheckedMir) =
            { body with
                Types =
                    body.Types
                    |> List.map (fun definition ->
                        match definition.Kind with
                        | MirCallable contract when contract.UnsafeCallerObligation ->
                            { definition with
                                Kind =
                                    MirCallable
                                        { contract with
                                            UnsafeCallerObligation = false } }
                        | _ -> definition) }

        match Pipeline.tryAdmitSemanticGenericUnchecked eraseMirUnsafe generic with
        | Error problem -> Assert.Contains("MIR078", problem)
        | Ok _ -> failwith "MIR callable address lost its unsafe caller obligation"

        let ready =
            Helpers.codegenReadyKernelFixture
                "module Main; unsafe func Value(): i32 { return 42; } unsafe func Other(): i32 { return 7; } export func Main(): i32 { unsafe \"the unsafe callable target is intentionally acquired\" { let action: unsafe scoped func(): i32 = Value; return 42; } }"

        let readyOther = other

        let forgeReadyUnsafeTarget (body: UncheckedMir) =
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
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirFunctionAddress _ } as value)) | (MirInitializeLocal(local,
                                                                                                                                        ({ Kind = MirFunctionAddress _ } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                    ({ Kind = MirFunctionAddress _ } as value)))) ->
                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind = MirFunctionAddress readyOther }
                                                    )
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forgeReadyUnsafeTarget ready with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "CodegenReady unsafe-call authority admitted a target substitution"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``Drain Copy capture snapshots and authenticates its nested value``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; @move_only struct Token { Value: i32; } func Consume(seed: i32, take value: i32) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { let token = Token { Value: 0 }; let seed = 21; var items = SmallList[i32, 1].Create(); items.Drain([copy seed] |value| Consume(seed, take value)); return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let declarations = hir.Bodies |> List.collect _.Statements

        let seed =
            declarations
            |> List.pick (function
                | HirLocalDeclaration(local, _, { Kind = HirInt32Constant 21 }, _) -> Some local
                | _ -> None)

        let token, tokenType =
            declarations
            |> List.pick (function
                | HirLocalDeclaration(local, _, ({ Kind = HirProduct _ } as value), _) -> Some(local, value.Type)
                | _ -> None)

        let mutable changed = 0

        let bodies =
            hir.Bodies
            |> List.map (fun body ->
                let statements =
                    body.Statements
                    |> List.map (function
                        | HirExpressionStatement(({ Kind = HirBinary(left,
                                                                     HirSmallListDrain,
                                                                     ({ Kind = HirCall(target,
                                                                                       failure,
                                                                                       disposition,
                                                                                       [ capture ]) } as right)) } as value),
                                                 origin) ->
                            changed <- changed + 1

                            let capture =
                                { capture with
                                    Kind =
                                        HirPass(
                                            0,
                                            Take,
                                            false,
                                            None,
                                            { Kind = HirLocal token
                                              Type = tokenType
                                              Origin = capture.Origin }
                                        ) }

                            let right =
                                { right with
                                    Kind = HirCall(target, failure, disposition, [ capture ]) }

                            HirExpressionStatement(
                                { value with
                                    Kind = HirBinary(left, HirSmallListDrain, right) },
                                origin
                            )
                        | statement -> statement)

                { body with Statements = statements })

        Assert.Equal(1, changed)

        match Hir.verify builtins { hir with Bodies = bodies } with
        | Error problem -> Assert.Contains("HIR058", problem)
        | Ok _ -> failwith "Drain admitted mismatched capture payload"

        changed <- 0
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    let functions =
                        program.Functions
                        |> List.map (fun body ->
                            let blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    let instructions =
                                        block.Instructions
                                        |> List.map (function
                                            | MirEvaluate({ Kind = MirBinary(left,
                                                                             MirSmallListDrain,
                                                                             ({ Kind = MirCall(target, [ capture ]) } as right)) } as value) ->
                                                let captured =
                                                    match capture.Kind with
                                                    | MirPass(0, Take, false, None, { Kind = MirLoadLocal local }) ->
                                                        local
                                                    | _ -> failwith "Copy capture shape changed"

                                                Assert.NotEqual(seed, captured)

                                                Assert.Contains(
                                                    block.Instructions,
                                                    fun instruction ->
                                                        match instruction with
                                                        | MirSnapshotLocal(local, _) -> local = captured
                                                        | _ -> false
                                                )

                                                changed <- changed + 1

                                                let capture =
                                                    { capture with
                                                        Kind =
                                                            MirPass(
                                                                0,
                                                                Take,
                                                                false,
                                                                None,
                                                                { Kind = MirLoadLocal token
                                                                  Type = tokenType }
                                                            ) }

                                                let right =
                                                    { right with
                                                        Kind = MirCall(target, [ capture ]) }

                                                MirEvaluate
                                                    { value with
                                                        Kind = MirBinary(left, MirSmallListDrain, right) }
                                            | instruction -> instruction)

                                    { block with
                                        Instructions = instructions })

                            { body with Blocks = blocks })

                    { program with Functions = functions })
                generic

        Assert.Equal(1, changed)

        match result with
        | Error problem -> Assert.Contains("MIR073", problem)
        | Ok _ -> failwith "Drain admitted mismatched capture payload"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    [<InlineData("noncopy")>]
    [<InlineData("retire")>]
    [<InlineData("cleanup")>]
    member _.``Copy capture authenticates value proof and construction metadata``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Pair { Value: i32; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use owner = Resource { Value: 0 }; let value = Pair { Value: 42 }; let action: func(): i32 = [copy value] || value.Value; return action(); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let pair = hir.Types |> List.find (fun value -> value.Name = "Pair") |> _.TypeId

        let cleanup =
            hir.Bodies
            |> List.collect _.Statements
            |> List.pick (function
                | HirUse(cleanup, _, _, _, _) -> Some cleanup
                | _ -> None)

        let mutable changed = 0

        let rewriteHir (value: HirExpression) =
            match value.Kind with
            | HirClosedThunk(target, captures, result, failure) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | HirPass(index, Take, false, None, nested) ->
                            changed <- changed + 1

                            field,
                            { capture with
                                Kind =
                                    HirPass(
                                        index,
                                        Take,
                                        (mutation = "retire"),
                                        (if mutation = "cleanup" then Some cleanup else None),
                                        nested
                                    ) }
                        | _ -> failwith "expected normalized Copy capture")

                { value with
                    Kind = HirClosedThunk(target, captures, result, failure) }
            | _ -> value

        let forged =
            { hir with
                Types =
                    hir.Types
                    |> List.map (fun value ->
                        if mutation = "noncopy" && value.TypeId = pair then
                            { value with MoveOnlyRoot = true }
                        else
                            value)
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        let statements =
                            body.Statements
                            |> List.map (function
                                | HirLocalDeclaration(local, mutable', value, origin) ->
                                    HirLocalDeclaration(local, mutable', rewriteHir value, origin)
                                | value -> value)

                        { body with Statements = statements }) }

        Assert.Equal(1, changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)
        changed <- 0

        let rewriteMir (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, result, failure, plan) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | MirPass(index, Take, false, None, nested) ->
                            changed <- changed + 1

                            field,
                            { capture with
                                Kind =
                                    MirPass(
                                        index,
                                        Take,
                                        (mutation = "retire"),
                                        (if mutation = "cleanup" then Some cleanup else None),
                                        nested
                                    ) }
                        | _ -> failwith "expected normalized Copy capture")

                { value with
                    Kind = MirClosedThunk(target, captures, result, failure, plan) }
            | _ -> value

        let result =
            hir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun program ->
                { program with
                    Types =
                        program.Types
                        |> List.map (fun value ->
                            if mutation = "noncopy" && value.TypeId = pair then
                                { value with MoveOnlyRoot = true }
                            else
                                value)
                    Functions =
                        program.Functions
                        |> List.map (fun body ->
                            let blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    let instructions =
                                        block.Instructions
                                        |> List.map (function
                                            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                MirStoreLocal(local, rewriteMir value)
                                            | value -> value)

                                    { block with
                                        Instructions = instructions })

                            { body with Blocks = blocks }) })

        Assert.Equal(1, changed)
        Assert.True(Result.isError result)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``callable ownership and closed thunk capture modes are authenticated``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; export func Main(): i32 { let answer = 42; let action: scoped func(): i32 = [answer] || answer; return action(); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(
            Hir.verify
                builtins
                { hir with
                    Types =
                        hir.Types
                        |> List.map (fun definition ->
                            match definition.Kind with
                            | HirCallable _ -> { definition with MoveOnlyRoot = true }
                            | _ -> definition) }
            |> Result.isError
        )

        let mutable hirChanged = false

        let forgeHirCapture (expression: HirExpression) =
            match expression.Kind with
            | HirClosedThunk(target, captures, resultType, failureType) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | HirPass(index, _, _, cleanup, nested) ->
                            hirChanged <- true

                            field,
                            { capture with
                                Kind = HirPass(index, Take, true, cleanup, nested) }
                        | _ -> field, capture)

                { expression with
                    Kind = HirClosedThunk(target, captures, resultType, failureType) }
            | _ -> expression

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, mutable', value, origin) ->
                                        HirLocalDeclaration(local, mutable', forgeHirCapture value, origin)
                                    | statement -> statement) }) }

        Assert.True(hirChanged)
        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Types =
                            body.Types
                            |> List.map (fun definition ->
                                match definition.Kind with
                                | MirCallable _ -> { definition with MoveOnlyRoot = true }
                                | _ -> definition) })
                generic
            |> Result.isError
        )

        let mutable mirChanged = false

        let forgeMirCapture (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                let captures =
                    captures
                    |> List.map (fun (field, capture) ->
                        match capture.Kind with
                        | MirPass(index, _, _, cleanup, nested) ->
                            mirChanged <- true

                            field,
                            { capture with
                                Kind = MirPass(index, Take, true, cleanup, nested) }
                        | _ -> field, capture)

                { value with
                    Kind = MirClosedThunk(target, captures, resultType, failureType, cleanup) }
            | _ -> value

        let forgeMir (body: UncheckedMir) =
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
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, forgeMirCapture value)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)
        Assert.True(mirChanged)

    [<Theory; Trait("Category", "MirVerifier")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``field update verifies its old case and surviving destination``(retireDestination: bool) =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State: State; @cleanup func Close(take self) { Drop(take self.State); return; } } func Noop() { return; } func Drop(take state: State) { return match state { .Empty => Noop(), .Ready(value) => value.Close(), }; } func Retire(take holder: Holder): i32 { holder.Close(); return 42; } func Update(change holder: Holder) { if holder.State is .Empty { holder.State = State.Ready(Resource { Value: 42 }); } return; } export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let update = hir.Bodies |> List.find (fun body -> body.Name = "Update")
        let retire = hir.Bodies |> List.find (fun body -> body.Name = "Retire")
        // Forged after instantiation: at SemanticGeneric the forged Take of `holder` changes
        // the body's access summary, which P6's re-derivation rejects first (MIR062).
        let instantiated =
            Hir.verify builtins hir
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.mapError MirRejection.message
            |> Helpers.get

        let mutable changed = 0

        let result =
            Pipeline.tryAdmitInstantiatedUnchecked
                (fun program ->
                    let state = program.Types |> List.find (fun definition -> definition.Name = "State")
                    let ready = state.Cases |> List.find (fun case -> case.Name = "Ready")

                    let forgeBody (body: MirFunction) =
                        if body.FunctionId <> update.FunctionId then
                            body
                        else
                            let holder = Assert.Single body.Parameters

                            let replacement =
                                { Kind =
                                    MirCall(
                                        retire.FunctionId,
                                        [ { Kind =
                                              MirPass(
                                                  0,
                                                  Take,
                                                  true,
                                                  None,
                                                  { Kind = MirLoadLocal holder.LocalId
                                                    Type = holder.Type }
                                              )
                                            Type = holder.Type } ]
                                    )
                                  Type = builtins.I32 }

                            let rec forgePayload (payload: MirValue) =
                                let kind =
                                    match payload.Kind with
                                    | MirProduct(resource, [ (field, _) ]) ->
                                        changed <- changed + 1
                                        MirProduct(resource, [ field, replacement ])
                                    | MirPass(index, mode, retires, cleanup, nested) ->
                                        MirPass(index, mode, retires, cleanup, forgePayload nested)
                                    | MirTransfer(retires, cleanup, nested) ->
                                        MirTransfer(retires, cleanup, forgePayload nested)
                                    | value -> failwithf "unexpected Resource payload: %A" value

                                { payload with Kind = kind }

                            let rec forgeStoredValue (value: MirValue) =
                                let kind =
                                    match value.Kind with
                                    | MirSumCase(typeId, caseId, [ payload ]) ->
                                        MirSumCase(typeId, caseId, [ forgePayload payload ])
                                    | MirPass(index, mode, retires, cleanup, nested) ->
                                        MirPass(index, mode, retires, cleanup, forgeStoredValue nested)
                                    | MirTransfer(retires, cleanup, nested) ->
                                        MirTransfer(retires, cleanup, forgeStoredValue nested)
                                    | other -> other

                                { value with Kind = kind }

                            let forgeInstruction instruction =
                                match instruction with
                                | MirStoreField(local, path, value) ->
                                    MirStoreField(local, path, forgeStoredValue value)
                                | instruction -> instruction

                            let forgeBlock block =
                                if retireDestination then
                                    { block with
                                        Instructions = block.Instructions |> List.map forgeInstruction }
                                else
                                    match block.Terminator with
                                    | Some(MirBranch(({ Kind = MirCaseTest(receiver, _) } as condition), yes, no)) ->
                                        changed <- changed + 1

                                        { block with
                                            Terminator =
                                                Some(
                                                    MirBranch(
                                                        { condition with
                                                            Kind = MirCaseTest(receiver, ready.CaseId) },
                                                        yes,
                                                        no
                                                    )
                                                ) }
                                    | _ -> block

                            { body with
                                Blocks = body.Blocks |> List.map forgeBlock }

                    { program with
                        Functions = program.Functions |> List.map forgeBody })
                instantiated

        Assert.Equal(1, changed)

        match result with
        | Error problem ->
            Assert.Contains(
                (if retireDestination then
                     "MIR057 field store destination was retired"
                 else
                     "MIR057 invalid field store"),
                problem
            )
        | Ok _ -> failwith "invalid field update crossed MIR admission"

    // A resource-owning closure local is a `must_drop` callable (CALLABLE-ENV-DROP-001): `let`
    // cannot hold it on any terminal path (SEM166), and `use` registers its environment
    // cleanup for every one of them.
    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Cleanup")>]
    member _.``must_drop closure locals require use on every terminal path``() =
        let suffixes =
            [ "return", "return 42;"
              "typed failure", "fail E.Bad;"
              "panic", "panic;"
              "cancellation", "let resumed = await waiter.Wait(); resumed; return 42;" ]

        for description, suffix in suffixes do
            for binding in [ "let"; "use" ] do
                let source =
                    $"module Main; enum E {{ Bad }} type Work = scoped must_drop func take(): i32; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take resource: Resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} interface Waiter {{ func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; }} func Run(waiter: erased Waiter): i32 fails E {{ use resource = Resource {{ Value: 42 }}; {binding} action: Work = [take resource] || Consume(take resource); {suffix} }} export func Main(): i32 {{ return 42; }}"

                let context = Helpers.semanticContext ()

                match Helpers.parse source |> Binding.bindModule context, binding with
                | Error diagnostics, "let" -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM166")
                | Ok _, "use" -> ()
                | Ok _, _ -> failwith $"{description} abandoned a must_drop closure local"
                | Error diagnostics, _ ->
                    failwith $"{description} rejected a use-bound must_drop closure local: %A{diagnostics}"

    // CALLABLE-ENV-DROP-001 (MIR covers `must_drop` callables through isMustDrop): a
    // `must_drop` closure local is a MustDrop owner by its type, so forging away its `use`
    // registration (and every run of it) breaks MIR's MustDrop provenance; the same forgery
    // of an unmarked twin, which owns no obligation, stays admissible.
    [<Theory; InlineData(true); InlineData(false); Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``must_drop callable owners stay MustDrop to MIR verification``(marked: bool) =
        let permission = if marked then "must_drop " else ""

        let source =
            $"module Main; type Work = scoped {permission}func take(): i32; func Run(): i32 {{ use action: Work = || 42; return 7; }} export func Main(): i32 {{ return Run(); }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Result.isOk)
        let mutable removed = Set.empty

        let rewrite (body: UncheckedMir) =
            let withoutRegistration =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        |> List.choose (function
                                            | MirRegisterCleanup(cleanup, MirCallableCleanup _) ->
                                                removed <- Set.add cleanup removed
                                                None
                                            | instruction -> Some instruction) }) })

            { body with
                Functions =
                    withoutRegistration
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.choose (function
                                                | MirRunCleanups cleanups ->
                                                    match cleanups |> List.filter (removed.Contains >> not) with
                                                    | [] -> None
                                                    | kept -> Some(MirRunCleanups kept)
                                                | instruction -> Some instruction) }) }) }

        let admitted = Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic
        Assert.Equal(1, removed.Count)

        match admitted, marked with
        | Error message, true -> Assert.True(message.StartsWith "MIR025" || message.StartsWith "MIR055", message)
        | Ok _, false -> ()
        | Ok _, true -> failwith "an unregistered must_drop callable owner was admitted"
        | Error message, false -> failwithf "an unmarked callable owner needed a registration: %s" message

    // CALLABLE-ENV-DROP-001 (MIR042 over the shared storage-owner reaching set): an aggregate
    // that reaches a storage owner is reclaimed on every controlled exit, not only a root
    // Box/List/OwnedArray local.
    [<Fact; Trait("Category", "MIR")>]
    member _.``an aggregate reaching a storage owner must be reclaimed on every exit``() =
        let source =
            "module Main; struct Holder { Items: Box[i32]; Id: i32; } func Run(in storage: Allocator): i32 { let holder = Holder { Items: Box[i32].Create(5) catch { _ => trap, }, Id: 1 }; return holder.Id + 41; } export func Main(in storage: Allocator): i32 { return Run(); }"

        let ready = Helpers.codegenReadySource source
        let mutable removed = 0

        let rewrite (body: UncheckedMir) =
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
                                            |> List.filter (function
                                                | MirStorageReclaim _ ->
                                                    removed <- removed + 1
                                                    false
                                                | _ -> true) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.True(removed > 0)
            Assert.StartsWith("MIR042", message)
        | Ok _ -> failwith "an unreclaimed storage-owning aggregate was admitted"

    // CALLABLE-ENV-DROP-001 (CE1, spec "Verifier tripwires"): an unmarked `func take` local is a
    // storage owner, and so is a Holder whose field is one (the shared reaching set); forging
    // away the reclaim of either at its controlled exit is MIR042.
    [<Theory;
      InlineData("callable-local");
      InlineData("holder-field");
      Trait("Category", "MIR");
      Trait("Category", "Callable")>]
    member _.``unreclaimed callable storage owners are rejected at a controlled exit``(shape: string) =
        let binding =
            match shape with
            | "callable-local" -> "let w: Work = [take b] || Read(take b); return 42;"
            | _ -> "let h = Holder { W: [take b] || Read(take b), Id: 1 }; return h.Id + 41;"

        let source =
            $"module Main; type Work = func take(): i32; struct Holder {{ W: Work; Id: i32; }} func Read(take b: Box[i32]): i32 {{ return b.IntoInner(); }} func Run(in storage: Allocator): i32 {{ let b = Box[i32].Create(5) catch {{ _ => trap, }}; {binding} }} export func Main(in storage: Allocator): i32 {{ return Run(); }}"

        let ready = Helpers.codegenReadySource source
        let mutable removed = 0

        let rewrite (body: UncheckedMir) =
            let owners =
                body.Types
                |> List.filter (fun definition ->
                    match definition.Kind with
                    | MirCallable contract -> shape = "callable-local" && contract.Invocation = Take
                    | _ -> shape = "holder-field" && definition.Name = "Holder")
                |> List.map _.TypeId
                |> Set.ofList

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
                                            |> List.filter (function
                                                | MirStorageReclaim place when owners.Contains place.Type ->
                                                    removed <- removed + 1
                                                    false
                                                | _ -> true) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.True(removed > 0)
            Assert.StartsWith("MIR042", message)
        | Ok _ -> failwith $"an unreclaimed callable storage owner ({shape}) was admitted"

    // PERF-REDUNDANT-001 (R15, T1.10c): transfer placement rejects a local store that precedes
    // a declaration of that local in its block. The check reads each block's last declaration
    // index instead of rescanning the rest of the block per store; a moved declaration and a
    // duplicate declaration after the store keep the verdicts the rescan gave (pinned from the
    // compiler before the change), and the unforged body is accepted. With the later-declaration
    // test disabled both forgeries surface other problems (MIR006, MIR009), so the pinned MIR056
    // verdicts come from that test.
    [<Fact; Trait("Category", "MIR")>]
    member _.``a store before a later declaration of its local keeps its placement verdict``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Run(): i32 { let first: i32 = 40; let second: i32 = first; return second; } export func Main(): i32 { return Run(); }"

        // Rewrites the block holding the store of the last declared local of Run.
        let forge duplicate (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    let declarations =
                                        block.Instructions
                                        |> List.choose (function
                                            | MirDeclareLocal(local, _, _) as declaration -> Some(local, declaration)
                                            | _ -> None)

                                    let stored local =
                                        block.Instructions
                                        |> List.exists (function
                                            | MirInitializeLocal(target, _) -> target = local
                                            | _ -> false)

                                    match declarations |> List.filter (fst >> stored) |> List.tryLast with
                                    | Some(_, declaration) when declarations.Length >= 2 ->
                                        let kept =
                                            if duplicate then
                                                block.Instructions
                                            else
                                                block.Instructions |> List.filter ((<>) declaration)

                                        { block with
                                            Instructions = kept @ [ declaration ] }
                                    | _ -> block) }) }

        let verdict duplicate =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge duplicate) ready with
            | Ok _ -> "admitted"
            | Error message -> message

        Assert.Equal(
            "admitted",
            match Pipeline.tryAdmitCodegenReadyUnchecked id ready with
            | Ok _ -> "admitted"
            | Error message -> message
        )

        let rejection =
            "MIR056 invalid storage transfer placement in Main, function#1, source offset Some(13)"

        Assert.Equal(rejection, verdict false)
        Assert.Equal(rejection, verdict true)

    // PERF-REDUNDANT-001 (R15, T1.10c): an edge that carries several MustDrop owners its target
    // does not join reports the owner with the lowest LocalId, as the former scan of
    // `available - joined` in set order did. Forging away the consuming call on one branch
    // leaves both Take parameters available on that branch's edge into the join. The text was
    // observed identically with the verifier before the change; scanning the candidates from
    // the back reports owner 5 and fails this test. (A Take parameter protected at a failure
    // or panic exit is pinned by "consuming defer requires execution on each controlled exit":
    // without the protected-owner exclusion its unforged program is rejected with MIR057 or
    // MIR055.)
    [<Fact; Trait("Category", "MIR")>]
    member _.``an edge escape of two MustDrop owners reports the lower local``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Consume(take first: Resource, take second: Resource) { first.Close(); second.Close(); return; } func Run(take a: Resource, take b: Resource, flag: bool): i32 { if flag { Consume(take a, take b); } else { Consume(take b, take a); } return 42; } export func Main(): i32 { return Run(Resource { Value: 1 }, Resource { Value: 2 }, true); }"

        let consumes (instruction: MirInstruction) =
            match instruction with
            | MirEvaluate { Kind = MirCall(_, arguments) } ->
                arguments
                |> List.filter (fun value ->
                    match value.Kind with
                    | MirPass(_, Take, _, _, _) -> true
                    | _ -> false)
                |> List.length = 2
            | _ -> false

        let mutable owners = []

        let forge (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        match
                            function'.Blocks
                            |> List.tryFind (fun block -> block.Instructions |> List.exists consumes)
                        with
                        | Some first when
                            function'.Blocks
                            |> List.filter (fun block -> block.Instructions |> List.exists consumes)
                            |> List.length = 2
                            ->
                            owners <-
                                function'.Parameters
                                |> List.filter (fun parameter -> parameter.Mode = Take)
                                |> List.map (fun parameter -> LocalId.value parameter.LocalId)

                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = first.Id then
                                            { block with
                                                Instructions = block.Instructions |> List.filter (consumes >> not) }
                                        else
                                            block) }
                        | _ -> function') }

        let verdict =
            match Pipeline.tryAdmitCodegenReadyUnchecked forge ready with
            | Ok _ -> "admitted"
            | Error message -> message

        // Locals are numbered per function (PERF-IDENTITY-001 T4.5): Run's parameters are 1 and 2.
        Assert.Equal<int list>([ 1; 2 ], owners)
        Assert.Equal("MIR055 MustDrop owner 1 in function 2 escapes edge 1->3", verdict)

    // PERF-REDUNDANT-001 (R15, T1.10c): flow verification checks each controlled exit against
    // per-function owner candidates instead of scanning the exit's available set. A chain of
    // checked additions gives one panic exit per statement while a storage owner and a
    // MustDrop owner stay available. The program is accepted, and the forged rejections keep
    // the exact text, block and owner the former available-set scans reported (pinned from
    // the compiler before the change).
    [<Fact; Trait("Category", "MIR")>]
    member _.``chained checked statements keep their exit verdicts and first rejections``() =
        let statements = 200

        let chain =
            [ yield "let v0: i32 = 0;"
              for index in 1 .. statements - 1 do
                  yield $"let v{index}: i32 = v{index - 1} + 1;" ]
            |> String.concat " "

        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Run(in storage: Allocator): i32 {{ use owner = Resource {{ Value: 1 }}; let items = Box[i32].Create(5) catch {{ _ => trap, }}; {chain} return v{statements - 1} - {statements - 1} + 42; }} export func Main(in storage: Allocator): i32 {{ return Run(); }}"

        let ready = Helpers.codegenReadySource source

        let forge (keep: MirInstruction -> bool) (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.Blocks.Length < statements then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions = block.Instructions |> List.filter keep }) }) }

        let verdict keep =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge keep) ready with
            | Ok _ -> "admitted"
            | Error message -> message

        Assert.Equal("admitted", verdict (fun _ -> true))

        let reclaim =
            verdict (function
                | MirStorageReclaim _ -> false
                | _ -> true)

        let close =
            verdict (function
                | MirEvaluate { Kind = MirCall(_, arguments) } ->
                    not (
                        arguments
                        |> List.exists (fun value ->
                            match value.Kind with
                            | MirPass(_, Take, _, _, _) -> true
                            | _ -> false)
                    )
                | _ -> true)

        Assert.Equal("MIR042 final storage owner was not reclaimed in function 1 block 10", reclaim)
        Assert.Equal("MIR055 MustDrop owner escapes panic in function 1 block 10: local#2:Resource", close)

    // CALLABLE-ENV-DROP-001 (CE8, spec "Verifier tripwires"): a closure typed as an unmarked
    // callable holds an obligation-free environment, so its cleanup plan may not run a static
    // `@cleanup` action. Forging the `must_drop` permission (and its root) off the type of a
    // Resource-owning closure leaves such an action in an unmarked plan: MIR079.
    [<Fact; Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``an unmarked closure plan cannot run a static cleanup action``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Consume(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } export func Main(): i32 { use first = Resource { Value: 42 }; use action: scoped must_drop func take(): i32 = [take first] || Consume(take first); return action(); }"

        let valid = Pipeline.value ready

        Assert.Contains(
            valid.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            function
            | MirInitializeLocal(_, { Kind = MirClosedThunk(_, _, _, _, cleanup) })
            | MirStoreLocal(_, { Kind = MirClosedThunk(_, _, _, _, cleanup) }) ->
                cleanup.Actions
                |> List.exists (function
                    | MirClosureStaticCleanup _ -> true
                    | _ -> false)
            | _ -> false
        )

        let mutable flipped = 0

        let forged =
            { valid with
                Types =
                    valid.Types
                    |> List.map (fun definition ->
                        match definition.Kind with
                        | MirCallable contract when contract.MustDrop ->
                            flipped <- flipped + 1

                            { definition with
                                Kind = MirCallable { contract with MustDrop = false }
                                MustDropRoot = false }
                        | _ -> definition) }

        Assert.Equal(1, flipped)

        match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "an unmarked closure plan ran a static cleanup action"

    // CALLABLE-ENV-DROP-001: the HIR twin of SEM418. A closed thunk typed as an unmarked
    // callable may not take an obligation-class capture; forging the `must_drop` permission
    // (and its root) off the closure's type is rejected by HIR verification.
    [<Fact; Trait("Category", "HIR"); Trait("Category", "Callable")>]
    member _.``HIR rejects an unmarked closure type over an obligation capture``() =
        let source =
            "module Main; type Job = scoped must_drop func take(): i32; @must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } } func Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; } func Run(take job: Job): i32 { return job(); } export func Main(): i32 { use resource = Resource { Marker: 42 }; return Run([take resource] || Release(take resource)); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins program |> Result.isOk)

        let mutable flipped = 0

        let forged =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        match definition.Kind with
                        | HirCallable contract when contract.MustDrop ->
                            flipped <- flipped + 1

                            { definition with
                                Kind = HirCallable { contract with MustDrop = false }
                                MustDropRoot = false }
                        | _ -> definition) }

        Assert.Equal(1, flipped)

        Assert.Equal(
            Error "HIR079 unmarked callable closure takes an obligation-carrying capture",
            Hir.verify builtins forged
        )

    [<Fact; Trait("Category", "Callable"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``noalloc bodies cannot hide indirect allocation``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; func Value(): i32 { return 42; } func Apply(func action(): i32): i32 { return action(); } export func Main(): i32 { return Apply(Value); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let claimHirNoAlloc =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = hir.MainFunctionId.Value then
                            body
                        else
                            { body with NoAlloc = true }) }

        Assert.True(Hir.verify builtins claimHirNoAlloc |> Result.isError)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = body.MainFunctionId.Value then
                                    function'
                                else
                                    { function' with NoAlloc = true }) })
                generic
        with
        | Error problem -> Assert.Contains("MIR059", problem)
        | Ok _ -> failwith "MIR noalloc body invoked an allocating callable"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged passing modes``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; func Identity(value: i32): i32 { return value; } export func Main(): i32 { return Identity(42); }"
            |> Pipeline.value

        let forged =
            let forgeValue (value: MirValue) =
                match value.Kind with
                | MirCall(target, [ argument ]) ->
                    let passed =
                        match argument.Kind with
                        | MirPass(_, _, _, _, nested) -> nested
                        | _ -> argument

                    { value with
                        Kind =
                            MirCall(
                                target,
                                [ { argument with
                                      Kind = MirPass(0, Take, false, None, passed) } ]
                            ) }
                | _ -> value

            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, forgeValue value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(forgeValue value)
                                                | terminator -> terminator) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Helpers.rejectedBeforeAuthority)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged retirement and mutable authority``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let moved =
            Helpers.codegenReadySource
                "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Pipeline.value

        let retiredLocal =
            moved.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirEvaluate { Kind = MirCall(_,
                                               [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }
                | (MirInitializeLocal(_,
                                      { Kind = MirCall(_,
                                                       [ { Kind = MirPass(_,
                                                                          Take,
                                                                          true,
                                                                          _,
                                                                          { Kind = MirLoadLocal local }) } ]) }) | (MirInitializeLocal(_,
                                                                                                                                       { Kind = MirCall(_,
                                                                                                                                                        [ { Kind = MirPass(_,
                                                                                                                                                                           Take,
                                                                                                                                                                           true,
                                                                                                                                                                           _,
                                                                                                                                                                           { Kind = MirLoadLocal local }) } ]) }) | MirStoreLocal(_,
                                                                                                                                                                                                                                  { Kind = MirCall(_,
                                                                                                                                                                                                                                                   [ { Kind = MirPass(_,
                                                                                                                                                                                                                                                                      Take,
                                                                                                                                                                                                                                                                      true,
                                                                                                                                                                                                                                                                      _,
                                                                                                                                                                                                                                                                      { Kind = MirLoadLocal local }) } ]) }))) ->
                    Some local
                | _ -> None)

        let useAfterTake =
            { moved with
                Functions =
                    moved.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> moved.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                @ [ MirEvaluate
                                                        { Kind = MirLoadLocal retiredLocal
                                                          Type = builtins.I32 } ] }) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins useAfterTake
            |> Helpers.rejectedBeforeAuthority
        )

        let changed =
            Helpers.codegenReadySource
                "module Main; func Edit(change value: i32): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
            |> Pipeline.value

        let immutableChange =
            { changed with
                Functions =
                    changed.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirDeclareLocal(local, true, type') ->
                                                    MirDeclareLocal(local, false, type')
                                                | instruction -> instruction) }) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins immutableChange
            |> Helpers.rejectedBeforeAuthority
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates complete product retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @move_only struct Pair[T] { Left: T; Right: T; } func Add(left: i32, right: i32): i32 { return left + right; } func Consume(take pair: Pair[i32]): i32 { return match pair { Pair { Left: left, Right: right } => Add(left, right), }; } export func Main(): i32 { return Consume(take Pair[i32] { Left: 20, Right: 22 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mapRetirement (change: MirInstruction list -> int -> MirInstruction list) (body: UncheckedMir) =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if changed then
                                    block
                                else
                                    match
                                        block.Instructions
                                        |> List.tryFindIndex (function
                                            | MirRetireLocal _ -> true
                                            | _ -> false)
                                    with
                                    | Some index ->
                                        changed <- true

                                        { block with
                                            Instructions = change block.Instructions index }
                                    | None -> block) })

            Assert.True(changed)
            { body with Functions = functions }

        let retirement (instructions: MirInstruction list) index =
            match instructions[index] with
            | MirRetireLocal(local, typeId) -> local, typeId
            | _ -> failwith "expected product retirement"

        let invalid changes =
            changes
            |> List.iteri (fun index change ->
                let actual =
                    Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement change) generic

                Assert.True(
                    Result.isError actual,
                    sprintf "hostile product-retirement mutation %d returned %A" index actual
                ))

        invalid
            [ fun instructions index ->
                  instructions
                  |> List.mapi (fun current instruction -> current, instruction)
                  |> List.choose (fun (current, instruction) ->
                      if current = index - 2 || current = index - 1 then
                          None
                      else
                          Some instruction)
              fun instructions index ->
                  let duplicate =
                      match instructions[index - 1] with
                      | (MirInitializeLocal(_, value) | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))) ->
                          value
                      | _ -> failwith "expected field move"

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | (MirInitializeLocal(local, _) | (MirInitializeLocal(local, _) | MirStoreLocal(local, _))) ->
                              MirStoreLocal(local, duplicate)
                          | _ -> failwith "expected field move"
                      else
                          instruction)
              fun instructions index -> instructions |> List.insertAt (index - 4) instructions[index - 1]
              fun instructions index ->
                  let local, _ = retirement instructions index
                  instructions |> List.updateAt index (MirRetireLocal(local, builtins.I32))
              fun instructions index ->
                  let marker = instructions[index]
                  marker :: (instructions |> List.removeAt index) ]

        let postRetirementUse (instructions: MirInstruction list) index =
            let local, typeId = retirement instructions index

            instructions
            |> List.insertAt
                (index + 1)
                (MirEvaluate
                    { Kind = MirLoadLocal local
                      Type = typeId })

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement postRetirementUse) generic
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Result.map Pipeline.value
            |> Helpers.get

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            function
            | MirRetireLocal _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR rejects overlapping aggregate retirement projections``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct Token { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Inner { Value: Token; } struct Outer { Nested: Inner; Count: i32; } func DrainToken(take token: Token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func DrainInner(take inner: Inner): i32 [noalloc, no_panic, no_trap] { return match inner { Inner { Value: token } => DrainToken(take token), }; } func Consume(take outer: Outer): i32 { return match outer { Outer { Nested: Inner { Value: token }, Count: count } => DrainToken(take token) + count, }; } export func Main(): i32 { return Consume(take Outer { Nested: Inner { Value: Token { Value: 20 } }, Count: 22 }); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            let outer = body.Types |> List.find (fun type' -> type'.Name = "Outer")
            let inner = body.Types |> List.find (fun type' -> type'.Name = "Inner")
            let nested = outer.Fields |> List.find (fun field -> field.Name = "Nested")

            let consume =
                body.Functions
                |> List.find (fun function' ->
                    function'.ResultType = builtins.I32
                    && (match function'.Parameters with
                        | [ { Mode = Take; Type = typeId } ] -> typeId = outer.TypeId
                        | _ -> false))

            let drainInner =
                body.Functions
                |> List.find (fun function' ->
                    function'.ResultType = builtins.I32
                    && (match function'.Parameters with
                        | [ { Mode = Take; Type = typeId } ] -> typeId = inner.TypeId
                        | _ -> false))

            let alias =
                [ yield!
                      body.Functions
                      |> List.collect (fun function' -> function'.Parameters |> List.map _.LocalId)
                  yield!
                      body.Functions
                      |> List.collect (fun function' -> function'.Blocks)
                      |> List.collect _.Instructions
                      |> List.choose (function
                          | MirDeclareLocal(local, _, _) -> Some local
                          | _ -> None) ]
                |> List.map LocalId.value
                |> List.max
                |> (+) 1
                |> LocalId.create

            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    if function'.FunctionId <> consume.FunctionId then
                        function'
                    else
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    if changed then
                                        block
                                    else
                                        match
                                            block.Instructions
                                            |> List.tryFindIndex (function
                                                | MirRetireLocal(_, typeId) -> typeId = outer.TypeId
                                                | _ -> false)
                                        with
                                        | None -> block
                                        | Some index ->
                                            changed <- true

                                            let owner =
                                                match block.Instructions[index] with
                                                | MirRetireLocal(local, _) -> local
                                                | _ -> failwith "expected retirement"

                                            let aliasValue =
                                                { Kind =
                                                    MirField(
                                                        { Kind = MirLoadLocal owner
                                                          Type = outer.TypeId },
                                                        nested.FieldId
                                                    )
                                                  Type = inner.TypeId }

                                            let consumeAlias =
                                                MirEvaluate
                                                    { Kind =
                                                        MirCall(
                                                            drainInner.FunctionId,
                                                            [ { Kind =
                                                                  MirPass(
                                                                      0,
                                                                      Take,
                                                                      true,
                                                                      None,
                                                                      { Kind = MirLoadLocal alias
                                                                        Type = inner.TypeId }
                                                                  )
                                                                Type = inner.TypeId } ]
                                                        )
                                                      Type = builtins.I32 }

                                            { block with
                                                Instructions =
                                                    (block.Instructions |> List.take index)
                                                    @ [ MirDeclareLocal(alias, false, inner.TypeId)
                                                        MirStoreLocal(alias, aliasValue)
                                                        block.Instructions[index]
                                                        consumeAlias ]
                                                    @ (block.Instructions |> List.skip (index + 1)) }) })

            Assert.True(changed)
            { body with Functions = functions }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forge generic |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates cleanup owner and complete field coverage for with-update products``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic: MirBody<SemanticGenericState> =
            Helpers.parse
                "module Main; @must_drop struct Handle { Value: i32; N: i32; @cleanup func Close(take self) { return; } } export func Main(): i32 { use h = Handle { Value: 0, N: 2 }; use other = Handle { Value: 1, N: 3 }; use k = take h with { Value: 40 }; return k.Value + k.N + other.Value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked (fun body -> body) generic
            |> Result.isOk
        )

        let isCarrier (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, Some _, { Kind = MirField({ Kind = MirLoadLocal _ }, _) }) -> true
            | _ -> false

        let mutable carrierInfo: (FunctionId * int * LocalId * FieldId * CleanupId) option =
            None

        let mutable alternateCleanup: CleanupId option = None

        let inspect (body: UncheckedMir) =
            body.Functions
            |> List.iter (fun function' ->
                let instructions = function'.Blocks |> List.collect _.Instructions

                instructions
                |> List.iteri (fun index instruction ->
                    match instruction with
                    | (MirInitializeLocal(_, { Kind = MirProduct(_, fields) }) | (MirInitializeLocal(_,
                                                                                                     { Kind = MirProduct(_,
                                                                                                                         fields) }) | MirStoreLocal(_,
                                                                                                                                                    { Kind = MirProduct(_,
                                                                                                                                                                        fields) }))) ->
                        fields
                        |> List.tryPick (fun (field, value) ->
                            match value.Kind with
                            | MirTransfer(true, Some cleanup, { Kind = MirField({ Kind = MirLoadLocal owner }, _) }) ->
                                Some(owner, field, cleanup)
                            | _ -> None)
                        |> Option.iter (fun (owner, field, cleanup) ->
                            carrierInfo <- Some(function'.FunctionId, index, owner, field, cleanup)

                            alternateCleanup <-
                                instructions
                                |> List.take index
                                |> List.tryPick (function
                                    | MirRegisterCleanup(registeredCleanup, MirStaticCleanup(otherOwner, _, _)) when
                                        otherOwner <> owner && registeredCleanup <> cleanup
                                        ->
                                        Some registeredCleanup
                                    | MirRegisterCleanup(registeredCleanup, MirIntrinsicCleanup(otherOwner, _, _)) when
                                        otherOwner <> owner && registeredCleanup <> cleanup
                                        ->
                                        Some registeredCleanup
                                    | MirRegisterCleanup(registeredCleanup, MirCallableCleanup(otherOwner, _)) when
                                        otherOwner <> owner && registeredCleanup <> cleanup
                                        ->
                                        Some registeredCleanup
                                    | _ -> None))
                    | _ -> ()))

            body

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked inspect generic |> Result.isOk)

        let functionId, _, _, carrierField, _ = carrierInfo |> Option.get
        let otherCleanup = alternateCleanup |> Option.get

        let tryMutation (rewriteFields: (FieldId * MirValue) list -> (FieldId * MirValue) list) =
            let mutable changed = 0

            let forge (body: UncheckedMir) =
                { body with
                    Functions =
                        body.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> functionId then
                                function'
                            else
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | (MirInitializeLocal(local,
                                                                              ({ Kind = MirProduct(typeId, fields) } as value)) | (MirInitializeLocal(local,
                                                                                                                                                      ({ Kind = MirProduct(typeId,
                                                                                                                                                                           fields) } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                                ({ Kind = MirProduct(typeId,
                                                                                                                                                                                                                                     fields) } as value)))) when
                                                            fields |> List.exists (snd >> isCarrier)
                                                            ->
                                                            changed <- changed + 1

                                                            MirStoreLocal(
                                                                local,
                                                                { value with
                                                                    Kind = MirProduct(typeId, rewriteFields fields) }
                                                            )
                                                        | instruction -> instruction) }) }) }

            let result = Pipeline.tryAdmitSemanticGenericUnchecked forge generic
            Assert.Equal(1, changed)
            result

        let withCleanup cleanup =
            tryMutation (fun fields ->
                fields
                |> List.map (fun (field, value) ->
                    match value.Kind with
                    | MirTransfer(true, Some _, source) when field = carrierField ->
                        field,
                        { value with
                            Kind = MirTransfer(true, Some cleanup, source) }
                    | _ -> field, value))

        for result in [ withCleanup (CleanupId.create 999); withCleanup otherCleanup ] do
            match result with
            | Error problem -> Assert.Contains("MIR052", problem)
            | Ok _ -> failwith "MIR accepted a cleanup ID that belongs to no carried owner"

        let incompleteCoverage =
            tryMutation (fun fields -> fields |> List.filter (fun (field, _) -> field = carrierField))

        Assert.True(incompleteCoverage |> Result.isError)

        let mismatchedCoverage =
            tryMutation (fun fields ->
                fields
                |> List.map (fun (field, value) ->
                    if field = carrierField then
                        field, value
                    else
                        carrierField, value))

        Assert.True(mismatchedCoverage |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates complete sum retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct Token { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union Packet { Pair(i32, Token), Other(i32, Token) } func Drain(take token: Token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Add(left: i32, right: i32): i32 { return left + right; } func Touch(change packet: Packet) [noalloc, no_panic, no_trap] { return; } func Make(): Packet { return Packet.Pair(20, Token { Value: 22 }); } func Consume(take packet: Packet): i32 { return match packet { .Pair(left, right) => Add(left, Drain(take right)), .Other(left, right) => Add(left, Drain(take right)), }; } export func Main(): i32 { return Consume(take Make()); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rec hasCasePayload (value: MirValue) =
            match value.Kind with
            | MirCasePayload _ -> true
            | MirTransfer(_, _, nested) -> hasCasePayload nested
            | _ -> false

        let mapRetirement
            (change: UncheckedMir -> MirInstruction list -> int -> MirInstruction list)
            (body: UncheckedMir)
            =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if changed then
                                    block
                                else
                                    match
                                        block.Instructions
                                        |> List.tryFindIndexBack (function
                                            | MirRetireLocal _ -> true
                                            | _ -> false)
                                    with
                                    | Some index when
                                        index > 0
                                        && (match block.Instructions[index - 1] with
                                            | (MirInitializeLocal(_, value) | (MirInitializeLocal(_, value) | MirStoreLocal(_,
                                                                                                                            value))) ->
                                                hasCasePayload value
                                            | _ -> false)
                                        ->
                                        changed <- true

                                        { block with
                                            Instructions = change body block.Instructions index }
                                    | _ -> block) })

            Assert.True(changed)
            { body with Functions = functions }

        let casePayload (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, ({ Kind = MirCasePayload _ } as payload)) -> payload
            | MirCasePayload _ -> value
            | _ -> failwith "expected case payload move"

        let invalid changes =
            changes
            |> List.iter (fun change ->
                Assert.True(
                    Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement change) generic
                    |> Result.isError
                ))

        invalid
            [ fun _ instructions index -> instructions |> List.removeAt (index - 1) |> List.removeAt (index - 2)
              fun _ instructions index ->
                  let duplicate =
                      match instructions[index - 1] with
                      | (MirInitializeLocal(_, value) | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))) ->
                          value
                      | _ -> failwith "expected case payload move"

                  let duplicate = casePayload duplicate

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | (MirInitializeLocal(local, _) | (MirInitializeLocal(local, _) | MirStoreLocal(local, _))) ->
                              MirStoreLocal(local, duplicate)
                          | _ -> failwith "expected case payload move"
                      else
                          instruction)
              fun _ instructions index ->
                  instructions
                  |> List.updateAt
                      (index - 1)
                      (match instructions[index - 1] with
                       | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                           match casePayload value with
                           | { Kind = MirCasePayload(receiver, caseId, fieldId, consuming)
                               Type = typeId } ->
                               MirStoreLocal(
                                   local,
                                   { Kind =
                                       MirCasePayload(
                                           receiver,
                                           CaseId.create (CaseId.value caseId + 1000000),
                                           fieldId,
                                           consuming
                                       )
                                     Type = typeId }
                               )
                           | _ -> failwith "expected case payload move"
                       | _ -> failwith "expected case payload move")
              fun _ instructions index ->
                  let marker = instructions[index]
                  marker :: (instructions |> List.removeAt index)
              fun body instructions index ->
                  match instructions[index] with
                  | MirRetireLocal(local, typeId) ->
                      let touch =
                          body.Functions
                          |> List.find (fun (function': MirFunction) ->
                              function'.ResultType = builtins.Unit
                              && (match function'.Parameters with
                                  | [ { Role = Ordinary
                                        Mode = Change
                                        Type = parameterType } ] -> parameterType = typeId
                                  | _ -> false))

                      instructions
                      |> List.insertAt
                          index
                          (MirEvaluate
                              { Kind =
                                  MirCall(
                                      touch.FunctionId,
                                      [ { Kind =
                                            MirPass(
                                                0,
                                                Change,
                                                false,
                                                None,
                                                { Kind = MirLoadLocal local
                                                  Type = typeId }
                                            )
                                          Type = typeId } ]
                                  )
                                Type = builtins.Unit })
                  | _ -> failwith "expected sum retirement" ]

        let postRetirementUse _ (instructions: MirInstruction list) index =
            match instructions[index] with
            | MirRetireLocal(local, typeId) ->
                instructions
                |> List.insertAt
                    (index + 1)
                    (MirEvaluate
                        { Kind = MirLoadLocal local
                          Type = typeId })
            | _ -> failwith "expected sum retirement"

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked (mapRetirement postRetirementUse) generic
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            function
            | MirRetireLocal _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier requires case proof before payload projection``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let valid =
            Helpers.codegenReadySource
                "module Main; union Maybe { None, Some(i32) } export func Main(): i32 { let input = Maybe.Some(42); return match input { .None => 0, .Some(value) => value, }; }"
            |> Pipeline.value

        let definition = valid.Types |> List.exactlyOne
        let case = definition.Cases |> List.find (fun value -> not value.Fields.IsEmpty)
        let field = case.Fields |> List.exactlyOne
        let function' = valid.Functions |> List.exactlyOne
        let entry = function'.Blocks.Head

        let subjectLocal =
            entry.Instructions
            |> List.choose (function
                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when value.Type = definition.TypeId ->
                    Some local
                | _ -> None)
            |> List.head

        let forgedPayload =
            { Kind =
                MirCasePayload(
                    { Kind = MirLoadLocal subjectLocal
                      Type = definition.TypeId },
                    case.CaseId,
                    field.FieldId,
                    false
                )
              Type = field.Type }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              { entry with
                                  Instructions = entry.Instructions @ [ MirEvaluate forgedPayload ] }
                              :: function'.Blocks.Tail } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Helpers.rejectedBeforeAuthority)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates typed failure successors and edge values``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { fail E.Bad; } export func Main(): i32 { return F() catch { .Bad => 42, }; }"
            |> Pipeline.value

        let main =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = valid.MainFunctionId.Value)

        let invokeBlock, target, success, failure =
            main.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirInvoke(target, _, success, failure)) -> Some(block, target, success, failure)
                | _ -> None)

        let missingFailureTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, BlockId.create 999)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins missingFailureTarget
            |> Helpers.rejectedBeforeAuthority
        )

        let sharedOutcomeTarget =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = invokeBlock.Id then
                                            { block with
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirInvoke(target, arguments, success, _) ->
                                                            MirInvoke(target, arguments, success, success)
                                                        | terminator -> terminator) }
                                        else
                                            block) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins sharedOutcomeTarget
            |> Helpers.rejectedBeforeAuthority
        )

        let failureType =
            valid.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.FailureType
            |> Option.get

        let wrongEdgeValue =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> valid.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = success then
                                            { block with
                                                Instructions =
                                                    MirEvaluate
                                                        { Kind = MirInvokeFailure invokeBlock.Id
                                                          Type = failureType }
                                                    :: block.Instructions }
                                        else
                                            block) }) }

        match Pipeline.tryAdmitUnchecked builtins wrongEdgeValue with
        | Error message -> Assert.StartsWith("MIR035 invalid invoke failure edge value", message)
        | Ok _ -> failwith $"forged failure value crossed success edge to bb{BlockId.value failure}"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged typed disjoint failure identity``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let validReady =
            Helpers.bindKernelFixture
                context
                """module Main;
export enum DisjointIndexError { OutOfBounds, Duplicate }
struct Cell { Value: i32; }
export func GetDisjointMut(): i32 fails DisjointIndexError {
    var values: [Cell; 3] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }];
    var span = values.AsMutableSpan();
    let indices: [usize; 2] = [0, 1];
    if indices[0] >= span.Count() { fail DisjointIndexError.OutOfBounds; }
    if indices[0] == indices[1] { fail DisjointIndexError.Duplicate; }
    let selected = try span.GetDisjointMut(indices);
    return 7;
}
func Ordinary(): i32 fails DisjointIndexError { return 0; }
export func Main(): i32 { return GetDisjointMut() catch { _ => 0, }; }"""
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let valid = Pipeline.value validReady

        let block, left, operation, right, resultType, failureType, outOfBounds, duplicate, success, failure =
            valid.Functions
            |> List.collect (fun function' -> function'.Blocks)
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinaryFailure(left,
                                               operation,
                                               right,
                                               resultType,
                                               failureType,
                                               outOfBounds,
                                               duplicate,
                                               success,
                                               failure,
                                               _,
                                               _)) ->
                    Some(
                        block,
                        left,
                        operation,
                        right,
                        resultType,
                        failureType,
                        outOfBounds,
                        duplicate,
                        success,
                        failure
                    )
                | _ -> None)

        let forged =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun candidate ->
                                    if candidate.Id = block.Id then
                                        { candidate with
                                            Terminator =
                                                Some(
                                                    MirCheckedBinaryFailure(
                                                        left,
                                                        operation,
                                                        right,
                                                        resultType,
                                                        failureType,
                                                        CaseId.create 999,
                                                        duplicate,
                                                        success,
                                                        failure,
                                                        None,
                                                        None
                                                    )
                                                ) }
                                    else
                                        candidate) }) }

        Assert.True(
            Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> forged) validReady
            |> Result.isError
        )

        let forgedPredicates =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun candidate ->
                                    if candidate.Id = block.Id then
                                        { candidate with
                                            Terminator =
                                                Some(
                                                    MirCheckedBinaryFailure(
                                                        left,
                                                        operation,
                                                        right,
                                                        resultType,
                                                        failureType,
                                                        outOfBounds,
                                                        duplicate,
                                                        success,
                                                        failure,
                                                        Some
                                                            { Kind = MirBooleanConstant true
                                                              Type = builtins.Bool },
                                                        Some
                                                            { Kind = MirBooleanConstant true
                                                              Type = builtins.Bool }
                                                    )
                                                ) }
                                    else
                                        candidate) }) }

        Assert.True(
            Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> forgedPredicates) validReady
            |> Result.isError
        )

        let canonicalFunction =
            valid.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedBinaryFailure(_, MirMutableSpanGetDisjointMut, _, _, _, _, _, _, _, _, _)) ->
                        true
                    | _ -> false))

        let deletedValidation =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = canonicalFunction.FunctionId then
                            { function' with
                                Blocks = function'.Blocks |> List.filter (fun candidate -> candidate.Id = block.Id) }
                        else
                            function') }

        Assert.True(
            Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> deletedValidation) validReady
            |> Result.isError
        )

        let ordinaryFunction =
            valid.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> canonicalFunction.FunctionId
                && function'.FailureType = Some failureType)

        let relocated =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = ordinaryFunction.FunctionId then
                            { canonicalFunction with
                                FunctionId = ordinaryFunction.FunctionId
                                BodyId = ordinaryFunction.BodyId }
                        else
                            function') }

        Assert.True(
            Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> relocated) validReady
            |> Result.isError
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates nominal Result try edges``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadyKernelFixture
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): Result[i32,E] { return Result[i32,E].Ok(42); } func G(): i32 fails E { return try F(); } export func Main(): i32 { return G() catch { .Bad => 0, }; }"
            |> Pipeline.value

        let forgeFieldIds (body: UncheckedMir) =
            { body with
                TypeApplications =
                    body.TypeApplications
                    |> List.map (fun application ->
                        match application.FieldIds with
                        | (source, _) :: rest ->
                            { application with
                                FieldIds = (source, FieldId.create 999) :: rest }
                        | [] -> application) }

        // SemanticGeneric is Production's one admission (VC1); CodegenReady's structural check
        // trusts the transforms and does not re-check payload field IDs (BP-R130 (d)).
        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): Result[i32,E] { return Result[i32,E].Ok(42); } func G(): i32 fails E { return try F(); } export func Main(): i32 { return G() catch { .Bad => 0, }; }"
            |> Helpers.get
            |> Helpers.lowerHir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked id generic)

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeFieldIds generic
            |> Helpers.refusedWith "MIR022 invalid case payload projection"
        )

        let duplicateParameters =
            { valid with
                TypeTemplates =
                    valid.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "Result" then
                            { template with
                                Parameters =
                                    [ template.Parameters[0]
                                      { template.Parameters[1] with
                                          TypeId = template.Parameters[0].TypeId } ] }
                        else
                            template) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins duplicateParameters
            |> Helpers.rejectedBeforeAuthority
        )

        let application = valid.TypeApplications |> List.head

        let builtinApplication =
            { valid with
                TypeApplications =
                    { application with
                        TypeId = builtins.Bool
                        Arguments = builtins.Bool :: application.Arguments.Tail
                        Concrete = false }
                    :: valid.TypeApplications }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins builtinApplication
            |> Helpers.rejectedBeforeAuthority
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates Panic call continuations``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let panicking =
            Helpers.codegenReadySource "module Main; func F(): i32 { panic; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let main =
            panicking.Functions
            |> List.find (fun function' -> function'.FunctionId = panicking.MainFunctionId.Value)

        let missingEdge =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let invoke =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, arguments, _, _)) -> Some(block, target, arguments)
                                    | _ -> None)

                            let block, target, arguments = invoke

                            { main with
                                Blocks =
                                    [ { block with
                                          Terminator =
                                              Some(
                                                  MirReturn
                                                      { Kind = MirCall(target, arguments)
                                                        Type = main.ResultType }
                                              ) } ] }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins missingEdge
            |> Helpers.rejectedBeforeAuthority
        )

        let swallowed =
            { panicking with
                Functions =
                    panicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> main.FunctionId then
                            function'
                        else
                            let panic =
                                main.Blocks
                                |> List.pick (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(_, _, _, panic)) -> Some panic
                                    | _ -> None)

                            { main with
                                Blocks =
                                    main.Blocks
                                    |> List.map (fun block ->
                                        if block.Id = panic then
                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirReturn
                                                            { Kind = MirInt32Constant 42
                                                              Type = main.ResultType }
                                                    ) }
                                        else
                                            block) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins swallowed |> Helpers.rejectedBeforeAuthority)

        let nestedCall =
            Helpers.codegenReadySource
                "module Main; func F(value: i32): i32 { panic; } export func Main(): i32 { return F(42); }"
            |> Pipeline.value

        let nestedForgery =
            { nestedCall with
                Functions =
                    nestedCall.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nestedCall.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match block.Terminator with
                                        | Some(MirInvokePanic(target, arguments, success, panic)) ->
                                            let nested =
                                                { Kind = MirCall(target, arguments)
                                                  Type = function'.ResultType }

                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirInvokePanic(
                                                            target,
                                                            [ { Kind = MirPass(0, Look, false, None, nested)
                                                                Type = nested.Type } ],
                                                            success,
                                                            panic
                                                        )
                                                    ) }
                                        | _ -> block) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins nestedForgery
            |> Helpers.rejectedBeforeAuthority
        )

        let nonPanicking =
            Helpers.codegenReadySource
                "module Main; func F(): i32 { return 42; } export func Main(): i32 { return F(); }"
            |> Pipeline.value

        let target =
            nonPanicking.Functions
            |> List.find (fun function' -> function'.FunctionId <> nonPanicking.MainFunctionId.Value)

        let forgedEdge =
            { nonPanicking with
                Functions =
                    nonPanicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nonPanicking.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    [ { Id = BlockId.create 0
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirInvokePanic(target.FunctionId, [], BlockId.create 1, BlockId.create 2)
                                          ) }
                                      { Id = BlockId.create 1
                                        Instructions = []
                                        Terminator =
                                          Some(
                                              MirReturn
                                                  { Kind = MirInvokeSuccess(BlockId.create 0)
                                                    Type = function'.ResultType }
                                          ) }
                                      { Id = BlockId.create 2
                                        Instructions = []
                                        Terminator = Some MirPanic } ] }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins forgedEdge
            |> Helpers.rejectedBeforeAuthority
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier intersects definite assignment at joins``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let local = LocalId.create 999

        let load =
            { Kind = MirLoadLocal local
              Type = builtins.I32 }

        let forged =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { Id = BlockId.create 0
                                  Instructions = []
                                  Terminator =
                                    Some(
                                        MirBranch(
                                            { Kind = MirBooleanConstant true
                                              Type = builtins.Bool },
                                            BlockId.create 1,
                                            BlockId.create 2
                                        )
                                    ) }
                                { Id = BlockId.create 1
                                  Instructions =
                                    [ MirDeclareLocal(local, false, builtins.I32)
                                      MirStoreLocal(
                                          local,
                                          { Kind = MirInt32Constant 1
                                            Type = builtins.I32 }
                                      ) ]
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 2
                                  Instructions = []
                                  Terminator = Some(MirGoto(BlockId.create 3)) }
                                { Id = BlockId.create 3
                                  Instructions = []
                                  Terminator = Some(MirReturn load) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Helpers.rejectedBeforeAuthority)

    [<Fact; Trait("Category", "MIR")>]
    member _.``all five MIR states verify into CodegenReady``() =
        let ready = Helpers.codegenReady 42
        Assert.Contains("mir CodegenReady", Pipeline.dump ready)
        Assert.Contains("MirLoadLocal", Pipeline.dump ready)

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer MIR enforces LIFO and erases before CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; export func Main(): i32 { var value = 0; { defer { value = 1; } defer { value = 2; } } return value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let wrongOrder (body: UncheckedMir) =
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
                                                | MirRunCleanups cleanupIds -> MirRunCleanups(List.rev cleanupIds)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked wrongOrder generic |> Result.isError)

        let forgedCall (body: UncheckedMir) =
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
                                                | MirRegisterCleanup(cleanupId, MirDeferredThunk(_, captures)) ->
                                                    MirRegisterCleanup(
                                                        cleanupId,
                                                        MirDeferredThunk(body.MainFunctionId.Value, captures)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgedCall generic |> Result.isError)

        let unreachable (body: UncheckedMir) =
            let function' =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId.Value)

            let action =
                function'.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | MirRegisterCleanup(_, action) -> Some action
                    | _ -> None)

            { body with
                Functions =
                    [ { function' with
                          Blocks =
                              function'.Blocks
                              @ [ { Id = BlockId.create 999
                                    Instructions = [ MirRegisterCleanup(CleanupId.create 999, action) ]
                                    Terminator =
                                      Some(
                                          MirReturn
                                              { Kind = MirInt32Constant 42
                                                Type = builtins.I32 }
                                      ) } ] } ] }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked unreachable generic |> Result.isError)

        let livenessGeneric =
            Helpers.parse
                "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let retireDeferredLocal (body: UncheckedMir) =
            let consume =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId.Value)

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> body.MainFunctionId.Value then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.collect (function
                                                    | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) as registration when
                                                        captures |> List.exists (fun (_, mode, _, _) -> mode = Look)
                                                        ->
                                                        let source, _, typeId, _ =
                                                            captures |> List.find (fun (_, mode, _, _) -> mode = Look)

                                                        let argument =
                                                            { Kind =
                                                                MirPass(
                                                                    0,
                                                                    Take,
                                                                    true,
                                                                    None,
                                                                    { Kind = MirLoadLocal source
                                                                      Type = typeId }
                                                                )
                                                              Type = typeId }

                                                        [ registration
                                                          MirEvaluate
                                                              { Kind = MirCall(consume.FunctionId, [ argument ])
                                                                Type = typeId } ]
                                                    | instruction -> [ instruction ]) }) }) }

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked retireDeferredLocal livenessGeneric
            |> Result.isError
        )

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Pipeline.value

        Assert.DoesNotContain(
            ready.Functions |> List.collect _.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirRegisterCleanup _
                | MirRunCleanups _ -> true
                | _ -> false
        )

        let phaseEscape =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.mapi (fun index block ->
                                    if index = 0 then
                                        { block with
                                            Instructions =
                                                MirRunCleanups [ CleanupId.create 999 ] :: block.Instructions }
                                    else
                                        block) }) }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins phaseEscape
            |> Helpers.rejectedBeforeAuthority
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``defer runs for Fail and Panic but bypasses Trap``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; union E { Bad } func F(): i32 fails E { var marker = 0; defer { marker = 7; } fail E.Bad; } func P(): i32 { var marker = 0; defer { marker = 8; } panic; } func T(): i32 { var marker = 0; defer { marker = 9; } trap; } func Maybe(): i32 { if false { panic; } return 1; } func Across(): i32 { var marker = 0; defer { marker = 6; } return Maybe(); } export func Main(): i32 { return Across() + 41; }"
            |> Pipeline.value

        let thunk value =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.collect _.Instructions
                |> List.exists (function
                    | (MirInitializeLocal(_, { Kind = MirInt32Constant candidate }) | (MirInitializeLocal(_,
                                                                                                          { Kind = MirInt32Constant candidate }) | MirStoreLocal(_,
                                                                                                                                                                 { Kind = MirInt32Constant candidate }))) ->
                        candidate = value
                    | _ -> false))
            |> _.FunctionId

        let terminalCalls predicate value =
            let target = thunk value

            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> predicate block.Terminator)
            |> List.collect _.Instructions
            |> List.exists (function
                | MirEvaluate { Kind = MirCall(candidate, _) } -> candidate = target
                | _ -> false)

        Assert.True(
            terminalCalls
                (function
                | Some(MirFail _) -> true
                | _ -> false)
                7
        )

        Assert.True(terminalCalls ((=) (Some MirPanic)) 8)
        Assert.True(terminalCalls ((=) (Some MirPanic)) 6)
        Assert.False(terminalCalls ((=) (Some MirTrap)) 9)

    [<Fact; Trait("Category", "MIR")>]
    member _.``CodegenReady requires final Box storage reclaim``() =
        let ownerSource =
            "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"

        let ready = Helpers.codegenReadySource ownerSource |> Pipeline.value

        let builtins = Helpers.builtins (Helpers.semanticContext ())

        let forged =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.filter (function
                                                | MirStorageReclaim _ -> false
                                                | _ -> true) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Helpers.rejectedBeforeAuthority)

        let mutable duplicated = false

        let doubleReclaim =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | MirStorageReclaim _ when not duplicated ->
                                                    duplicated <- true
                                                    [ instruction; instruction ]
                                                | _ -> [ instruction ]) }) }) }

        Assert.True duplicated

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins doubleReclaim
            |> Helpers.rejectedBeforeAuthority
        )

    // FR2 R2-5: the empty-case update exception is one decision. A union that reaches a Box
    // through a MustDrop payload is eligible on its DECLARED roots; the HIR verifier used to
    // read its MoveOnlyRoot closure and failed the valid update with HIR004, and MIR read the
    // same closure (MIR057). HIR lowering now records the binder's answer as a type fact that
    // both verifiers read, HIR rechecks it against the declared roots, MIR rechecks its shape,
    // and each verifier still requires its own empty-case evidence at the update.
    [<Fact; Trait("Category", "MIR")>]
    member _.``the empty-case update fact is one decision and each verifier still needs evidence``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; @must_drop struct Handle { F: Box[i32]; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union State { Empty, Ready(Handle) } struct Holder { State: State; @cleanup func Close(take self) { Drop(take self.State); return; } } func Noop() { return; } func Drop(take state: State) { return match state { .Empty => Noop(), .Ready(value) => value.Close(), }; } func Fill(change holder: Holder) { if holder.State is .Empty { holder.State = State.Empty; } } export func Main(): i32 { use h = Holder { State: State.Empty }; Fill(change h); return 42; }"

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let named name =
            hir.Types |> List.find (fun definition -> definition.Name = name)

        let state = named "State"
        Assert.True state.EmptyCaseUpdateEligible
        Assert.False (named "Holder").EmptyCaseUpdateEligible
        Assert.False (named "Handle").EmptyCaseUpdateEligible
        Assert.True(Hir.verify builtins hir |> Result.isOk)

        let withState (definition: HirTypeDefinition) =
            { hir with
                Types =
                    hir.Types
                    |> List.map (fun value -> if value.TypeId = state.TypeId then definition else value) }

        let rejectedBy (prefix: string) program =
            match Hir.verify builtins program with
            | Error message -> Assert.StartsWith(prefix, message)
            | Ok _ -> failwithf "forged HIR was admitted; expected %s" prefix

        // A fact that disagrees with the declared roots never reaches a body: withdrawn from an
        // eligible union, or claimed for a declared MustDrop one.
        rejectedBy
            "HIR012"
            (withState
                { state with
                    EmptyCaseUpdateEligible = false })

        rejectedBy "HIR012" (withState { state with MustDropRoot = true })

        // A consistent "not eligible" (State declared move_only) leaves the update malformed.
        rejectedBy
            "HIR004"
            (withState
                { state with
                    MoveOnlyRoot = true
                    EmptyCaseUpdateEligible = false })

        // An eligible update without its `is` test has no evidence.
        let fill = hir.Bodies |> List.find (fun body -> body.Name = "Fill")

        rejectedBy
            "HIR044"
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = fill.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.collect (function
                                        | HirIf(_, yes, _, _) -> yes
                                        | statement -> [ statement ]) }
                        else
                            body) }

        let admitted = Helpers.codegenReadySource source
        let ready = admitted |> Pipeline.value

        let mirState =
            ready.Types |> List.find (fun definition -> definition.Name = "State")

        let mirHolder =
            ready.Types |> List.find (fun definition -> definition.Name = "Holder")

        Assert.True mirState.EmptyCaseUpdateEligible
        Assert.Equal(Ok(), Pipeline.tryAdmitCodegenReadyUnchecked id admitted)

        let withMirType (definition: MirTypeDefinition) (body: UncheckedMir) =
            { body with
                Types =
                    body.Types
                    |> List.map (fun value ->
                        if value.TypeId = definition.TypeId then
                            definition
                        else
                            value) }

        let mirRejectedBy (code: string) forge =
            match Pipeline.tryAdmitCodegenReadyUnchecked forge admitted with
            | Error message -> Assert.Contains(code, message)
            | Ok() -> failwithf "forged MIR was admitted; expected %s" code

        // The flow verifier reads the fact: withdrawn, the update is an invalid field store.
        mirRejectedBy
            "MIR057"
            (withMirType
                { mirState with
                    EmptyCaseUpdateEligible = false })
        // A fact claimed for a struct is an invalid type definition.
        mirRejectedBy
            "MIR019"
            (withMirType
                { mirHolder with
                    EmptyCaseUpdateEligible = true })

        // The update's evidence is the `is` branch: with a constant condition it has none.
        let storesState (function': MirFunction) =
            function'.Blocks
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | MirStoreField(_, _, value) -> value.Type = mirState.TypeId
                    | _ -> false))

        let mutable unguarded = false

        mirRejectedBy "MIR057" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if storesState function' then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match block.Terminator with
                                        | Some(MirBranch(condition, yes, no)) ->
                                            unguarded <- true

                                            { block with
                                                Terminator =
                                                    Some(
                                                        MirBranch(
                                                            { condition with
                                                                Kind = MirBooleanConstant true },
                                                            yes,
                                                            no
                                                        )
                                                    ) }
                                        | _ -> block) }
                        else
                            function') })

        Assert.True unguarded

    // MIR043 checks storage agreement at a join from the Primitive phase on, after the
    // primitive transform's reclaim insertion (EDGE-RECLAIM-001 part 1). A catch whose
    // failure edge still owns a moved Box is admitted only because that edge reclaims
    // it; the same join without the reclaim is a real disagreement and still fails.
    [<Fact; Trait("Category", "MIR")>]
    member _.``Primitive MIR043 rejects a catch join whose failure-edge reclaim is removed``() =
        let source =
            "module Main; union Oops { Bad } func Fallible(n: i32): i32 fails Oops { if n > 100 { fail Oops.Bad; } return n; } func Count(take value: Box[i32]): i32 { return 40; } func Run(take value: Box[i32], n: i32): i32 { var t = 0; t = (Fallible(n) + Count(take value)) catch { _ => 7, }; return t; } func Make(in storage: Allocator): i32 fails AllocError { let first = try Box[i32].Create(1); return Run(take first, 2); } export func Main(in storage: Allocator): i32 { return Make() catch { _ => 1, }; }"

        let admitted = Helpers.codegenReadySource source
        let mutable removed = false

        let withoutEdgeReclaims (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    match block.Terminator with
                                    | Some(MirGoto _) ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.filter (function
                                                    | MirStorageReclaim _ ->
                                                        removed <- true
                                                        false
                                                    | _ -> true) }
                                    | _ -> block) }) }

        Assert.Equal(Ok(), Pipeline.tryAdmitCodegenReadyUnchecked id admitted)

        match Pipeline.tryAdmitCodegenReadyUnchecked withoutEdgeReclaims admitted with
        | Ok() -> failwith "a join that still owns a Box on one edge was admitted"
        | Error message -> Assert.Contains("MIR043", message)

        Assert.True removed

    [<Fact;
      Trait("Category", "MIR");
      HostileTestId("HIR-BUILTIN-OWNER-FORGERY");
      HostileTestId("MIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("scalar-types", "hir-forgery-denial", "HIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("storage-types", "hir-forgery-denial", "HIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("ffi-types", "hir-forgery-denial", "HIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("scalar-types", "mir-forgery-denial", "MIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("storage-types", "mir-forgery-denial", "MIR-BUILTIN-OWNER-FORGERY");
      PrimitiveFamilyEvidence("ffi-types", "mir-forgery-denial", "MIR-BUILTIN-OWNER-FORGERY")>]
    member _.``MIR verifier rejects forged Box aliases and composites``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHirScalar: HirTypeDefinition =
            { TypeId = builtins.I32
              Name = "ForgedI32"
              Kind = HirStruct
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        for identity, _ in BuiltinTypeIdentity.all do
            let forged =
                { forgedHirScalar with
                    TypeId = BuiltinTypes.id builtins identity
                    Name = "Forged" + BuiltinTypeIdentity.name identity }

            match
                Hir.verify
                    builtins
                    { hir with
                        Types = hir.Types @ [ forged ] }
            with
            | Error _ -> ()
            | Ok _ -> failwithf "forged builtin %A reached verified HIR" identity

        match
            Hir.verify
                builtins
                { hir with
                    Types = hir.Types @ [ forgedHirScalar ] }
        with
        | Error message -> Assert.StartsWith("HIR011", message)
        | Ok _ -> failwith "forged scalar identity reached verified HIR"

        let forgedHirBox =
            { forgedHirScalar with
                TypeId = builtins.Box
                Name = "ForgedBox" }

        match
            Hir.verify
                builtins
                { hir with
                    Types = hir.Types @ [ forgedHirBox ] }
        with
        | Error message -> Assert.StartsWith("HIR011", message)
        | Ok _ -> failwith "forged Box identity reached verified HIR"

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let holder: MirTypeDefinition =
            { TypeId = TypeId.create 999
              Name = "Holder"
              Kind = MirStruct
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = []
              FiniteScalar = None }

        let forgedMirScalar: MirTypeDefinition =
            { TypeId = builtins.I32
              Name = "ForgedI32"
              Kind = MirStruct
              Representation = None
              Sealed = false
              InlineOpaque = false
              ModuleOwned = false
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              EmptyCaseUpdateEligible = false
              Fields = []
              Cases = []
              FiniteScalar = None }

        for identity, _ in BuiltinTypeIdentity.all do
            let forged =
                { forgedMirScalar with
                    TypeId = BuiltinTypes.id builtins identity
                    Name = "Forged" + BuiltinTypeIdentity.name identity }

            Assert.True(
                Pipeline.tryAdmitUnchecked
                    builtins
                    { ready with
                        Types = ready.Types @ [ forged ] }
                |> Helpers.refusedWith
                    $"MIR019 type definition {forged.Name} (type#{TypeId.value forged.TypeId}) carries the builtin type identity {BuiltinTypeIdentity.name identity}",
                $"forged builtin {identity} reached verified MIR"
            )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { ready with
                    Types = ready.Types @ [ forgedMirScalar ] }
            |> Helpers.refusedWith
                $"MIR019 type definition ForgedI32 (type#{TypeId.value builtins.I32}) carries the builtin type identity i32",
            "forged scalar identity reached verified MIR"
        )

        // This proves only CodegenReady fingerprint authentication: under VC1 CodegenReady trusts
        // the transforms, and its structural check accepts the holder (BP-R130 (e)).
        Assert.True(
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun body ->
                    { body with
                        Types = body.Types @ [ holder ] })
                (Helpers.codegenReadySource
                    "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }")
            |> Result.map ignore
            |> Helpers.refusedWith "MIR064 CodegenReady body differs from authenticated content",
            "forged Box holder passed CodegenReady fingerprint authentication"
        )

        let duplicate = LocalId.create 999
        let mutable injected = false

        let aliased =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | (MirInitializeLocal(source, value) | (MirInitializeLocal(source,
                                                                                                           value) | MirStoreLocal(source,
                                                                                                                                  value))) when
                                                    not injected && value.Type = boxType
                                                    ->
                                                    injected <- true

                                                    [ instruction
                                                      MirDeclareLocal(duplicate, false, boxType)
                                                      MirStoreLocal(
                                                          duplicate,
                                                          { Kind = MirLoadLocal source
                                                            Type = boxType }
                                                      ) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins aliased with
        | Error message -> Assert.Contains("MIR056", message)
        | Ok _ -> failwith "forged Box alias reached code generation"

        let forgedFailure =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.Parameters |> List.exists (fun parameter -> parameter.Type = boxType) then
                            { function' with
                                FailureType = Some boxType }
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedFailure with
        | Error message -> Assert.Contains("MIR036", message)
        | Ok _ -> failwith "forged Box failure type reached code generation"

        let authorityContext = Helpers.semanticContext ()
        let authorityBuiltins = Helpers.builtins authorityContext

        let authorityGeneric =
            Helpers.parse
                "module Main; union E { Bad } func Release(take box: Box[i32]) { } interface Owner { func Observe(value: Self, take box: Box[i32]): i32 fails E; } struct Cell { Value: i32; func Observe(value: Self, take box: Box[i32]): i32 fails E { Release(take box); fail E.Bad; } } conform Cell to Owner { } export func Main(): i32 { return 42; }"
            |> Binding.bindModule authorityContext
            |> Result.bind (EntryPoint.validateExecutable authorityBuiltins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify authorityBuiltins
            |> Helpers.get
            |> Pipeline.lower authorityBuiltins

        let forgeAuthority (authority: UncheckedMir) =
            { authority with
                Interfaces =
                    authority.Interfaces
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

        // Look and Change Box parameters are ordinary since D19, so the forged Look slot is
        // rejected by its sealed fallible Take disposition, which no longer names a Take.
        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked id authorityGeneric |> Result.isOk,
            "the unforged interface was rejected"
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeAuthority authorityGeneric
            |> Result.isError,
            "forged interface Take mode reached verified MIR"
        )

        let secondOwner = LocalId.create 995
        let mutable duplicatedInvoke = false

        let duplicateInvoke =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.collect (fun instruction ->
                                                match instruction with
                                                | (MirInitializeLocal(_, ({ Kind = MirInvokeSuccess _ } as value)) | (MirInitializeLocal(_,
                                                                                                                                         ({ Kind = MirInvokeSuccess _ } as value)) | MirStoreLocal(_,
                                                                                                                                                                                                   ({ Kind = MirInvokeSuccess _ } as value)))) when
                                                    not duplicatedInvoke && value.Type = boxType
                                                    ->
                                                    duplicatedInvoke <- true

                                                    [ instruction
                                                      MirDeclareLocal(secondOwner, false, boxType)
                                                      MirStoreLocal(secondOwner, value) ]
                                                | _ -> [ instruction ]) }) }) }

        match Pipeline.tryAdmitUnchecked builtins duplicateInvoke with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "duplicate Box invoke result reached code generation"

        let returning =
            Helpers.codegenReadySource
                "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Make(in storage: Allocator): Box[i32] fails AllocError { let box = try Box[i32].Create(42); return box; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Make(); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let returningBoxType =
            returning.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let mutable reusedAtReturn = false

        let danglingReturn =
            { returning with
                Functions =
                    returning.Functions
                    |> List.map (fun function' ->
                        if function'.ResultType <> returningBoxType then
                            function'
                        else
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        match
                                            block.Instructions
                                            |> List.tryPick (function
                                                | (MirInitializeLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) | (MirInitializeLocal(local,
                                                                                                                                             ({ Kind = MirInvokeSuccess _ } as value)) | MirStoreLocal(local,
                                                                                                                                                                                                       ({ Kind = MirInvokeSuccess _ } as value)))) when
                                                    value.Type = returningBoxType
                                                    ->
                                                    Some(local, value)
                                                | _ -> None)
                                        with
                                        | Some(local, value) when not reusedAtReturn ->
                                            reusedAtReturn <- true

                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    @ [ MirStorageReclaim
                                                            { Root = local
                                                              FieldPath = []
                                                              Type = returningBoxType } ]
                                                Terminator = Some(MirReturn value) }
                                        | _ -> block) }) }

        match Pipeline.tryAdmitUnchecked builtins danglingReturn with
        | Error message -> Assert.Contains("MIR046", message)
        | Ok _ -> failwith "reused Box invoke result escaped through return"

    [<Fact; Trait("Category", "MIR")>]
    member _.``Box Take cannot forge nonretiring Copy metadata``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Consume(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let boxType =
            ready.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | MirBox _ -> true
                | _ -> false)
            |> _.TypeId

        let rec unretire (value: MirValue) =
            let kind =
                match value.Kind with
                | MirPass(index, Take, true, disarm, passed) when value.Type = boxType ->
                    MirPass(index, Take, false, disarm, passed)
                | MirCall(target, arguments) -> MirCall(target, arguments |> List.map unretire)
                | other -> other

            { value with Kind = kind }

        let forged =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, unretire value)
                                                | MirEvaluate value -> MirEvaluate(unretire value)
                                                | other -> other)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(unretire value)
                                                | MirInvokeNoPanic(target, arguments, success) ->
                                                    MirInvokeNoPanic(target, arguments |> List.map unretire, success)
                                                | other -> other) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Helpers.rejectedBeforeAuthority)

    [<Fact; Trait("Category", "MIR")>]
    member _.``Trap never runs StorageReclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Stop(take box: Box[i32]): i32 { trap; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); return Stop(take box); } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let stop =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks |> List.exists (fun block -> block.Terminator = Some MirTrap))

        Assert.DoesNotContain(
            stop.Blocks |> List.collect _.Instructions,
            fun instruction ->
                match instruction with
                | MirStorageReclaim _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "MIR")>]
    member _.``Panic continuation reclaims a live Box``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func MaybePanic(): i32 { if false { panic; } return 0; } func Consume(take box: Box[i32]): i32 { return 42; } func Run(in storage: Allocator): i32 fails AllocError { let box = try Box[i32].Create(42); let ignored = MaybePanic(); return Consume(take box) + ignored; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

        let cleanupPanic =
            ready.Functions
            |> List.collect _.Blocks
            |> List.filter (fun block -> block.Terminator = Some MirPanic)
            |> List.exists (fun block ->
                block.Instructions
                |> List.exists (function
                    | MirStorageReclaim _ -> true
                    | _ -> false))

        Assert.True cleanupPanic

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects phase CFG and result errors``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins
        let valid = Helpers.codegenReady 1 |> Pipeline.value
        let function' = valid.Functions |> List.exactlyOne
        let block = function'.Blocks |> List.exactlyOne

        let badTarget =
            { valid with
                Functions =
                    [ { function' with
                          Blocks =
                              [ { block with
                                    Terminator = Some(MirGoto(BlockId.create 99)) } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins badTarget |> Helpers.rejectedBeforeAuthority)

        Assert.True(
            match Pipeline.tryAdmitUnchecked builtins valid with
            | Error problem -> problem = "MIR064 unchecked CodegenReady admission requires verified authority"
            | Ok() -> false
        )

        let missingTerminator =
            { valid with
                Functions =
                    [ { function' with
                          Blocks = [ { block with Terminator = None } ] } ] }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins missingTerminator
            |> Helpers.rejectedBeforeAuthority
        )

        let invalidResult =
            { valid with
                Functions =
                    [ { function' with
                          ResultType = TypeId.create 0 } ] }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins invalidResult
            |> Helpers.rejectedBeforeAuthority
        )

        let invalidMainParameter =
            { valid with
                Functions =
                    [ { function' with
                          Parameters =
                              [ { LocalId = LocalId.create 999
                                  Role = Ordinary
                                  Mode = Look
                                  Type = builtins.Allocator } ] } ] }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins invalidMainParameter
            |> Helpers.rejectedBeforeAuthority
        )

        let allocatorReady =
            Helpers.codegenReadySource "module Main; export func Main(in storage: Allocator): i32 { return 42; }"
            |> Pipeline.value

        let allocatorFunction = allocatorReady.Functions |> List.exactlyOne
        let allocatorBlock = allocatorFunction.Blocks |> List.exactlyOne
        let allocatorParameter = allocatorFunction.Parameters |> List.exactlyOne

        let invalidAllocatorLocal =
            { allocatorReady with
                Functions =
                    [ { allocatorFunction with
                          Blocks =
                              [ { allocatorBlock with
                                    Instructions =
                                        [ MirDeclareLocal(LocalId.create 998, false, builtins.Allocator)
                                          MirStoreLocal(
                                              LocalId.create 998,
                                              { Kind = MirLoadLocal allocatorParameter.LocalId
                                                Type = builtins.Allocator }
                                          ) ] } ] } ] }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins invalidAllocatorLocal
            |> Helpers.rejectedBeforeAuthority
        )

        let transportedAllocatorReady =
            Helpers.codegenReadySource
                "module Main; func Inspect(in storage: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(in: storage); }"
            |> Pipeline.value

        let inspectFunction =
            transportedAllocatorReady.Functions
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorReady.MainFunctionId.Value)

        let replaceInspect replacement =
            { transportedAllocatorReady with
                Functions =
                    transportedAllocatorReady.Functions
                    |> List.map (fun candidate ->
                        if candidate.FunctionId = inspectFunction.FunctionId then
                            replacement
                        else
                            candidate) }

        // The Role relabel of an allocator parameter is refused by the authority seal:
        // ``an allocator parameter relabelled Ordinary is refused by the authority seal``.

        let invalidAllocatorFailure =
            replaceInspect
                { inspectFunction with
                    FailureType = Some builtins.Allocator }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins invalidAllocatorFailure
            |> Helpers.rejectedBeforeAuthority
        )

        let recursiveTypeId = TypeId.create 999

        let invalidRecursive =
            { valid with
                Types =
                    [ { TypeId = recursiveTypeId
                        Name = "Recursive"
                        Kind = MirStruct
                        Representation = None
                        Sealed = false
                        InlineOpaque = false
                        ModuleOwned = false
                        MoveOnlyRoot = false
                        MustDropRoot = false
                        NoSendRoot = false
                        NoSuspendRoot = false
                        EmptyCaseUpdateEligible = false
                        Fields =
                          [ { FieldId = FieldId.create 999
                              Name = "Self"
                              Type = recursiveTypeId } ]
                        Cases = []
                        FiniteScalar = None } ] }

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins invalidRecursive
            |> Helpers.rejectedBeforeAuthority
        )

    // VERIFIER-CONFORMANCE-EMPTY-SLOT-001 tripwire: the verifier's conformance invariant reads
    // an empty slot (a Self result) with CONFREF1's one member rule. A member whose relations
    // were forged past P6 to back its result by the receiver is MIR027; an Owned fact is the
    // carve-out every route admits, and the genuine member stays admitted.
    [<Theory; InlineData("genuine"); InlineData("owned"); InlineData("backed"); Trait("Category", "MIR")>]
    member _.``MIR conformance invariant compares an empty slot reading with the Owned carve-out``(scenario: string) =
        let source =
            "module Main; struct Cell { State: i32; } interface Duplicate { func Again(self): Self; } conform Cell to Duplicate { func Again(self): Cell { return Cell { State: self.State }; } } export func Main(): i32 { return Cell { State: 42 }.Again().State; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let forge (body: UncheckedMir) =
            let conformance = Assert.Single(body.Conformances)
            let slot = Assert.Single(conformance.MethodBindings)

            let method' =
                body.Interfaces
                |> List.collect _.Methods
                |> List.find (fun method' -> method'.FunctionId = slot.Slot)

            Assert.Empty(RelationDescriptor.relations method'.Relations)

            let result = { Root = ResultRoot; Path = [] }

            let relations =
                match scenario with
                | "owned" -> Some [ Owned result ]
                | "backed" ->
                    Some
                        [ BackedBy(
                              { result with Path = [ "State" ] },
                              [ { Root = ReceiverRoot
                                  Path = [ "State" ] } ]
                          ) ]
                | _ -> None

            match relations with
            | None -> body
            | Some relations ->
                let forged = RelationDescriptor.create relations |> Helpers.get

                { body with
                    Functions =
                        body.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId = slot.Target then
                                { function' with Relations = forged }
                            else
                                function') }

        // The structural verifier alone (P6 is bypassed): the body as admission received it.
        let mutable captured = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                captured <- Some body
                body)
            (Pipeline.lower builtins verified)
        |> Helpers.get

        match
            MirVerification.verifyUnchecked SemanticGeneric builtins Map.empty Map.empty (forge captured.Value),
            scenario
        with
        | Ok _, ("genuine" | "owned") -> ()
        | Error problem, ("genuine" | "owned") ->
            failwith $"{scenario} empty-slot member was rejected: {MirRejection.message problem}"
        | Error problem, _ -> Assert.Contains("MIR027", MirRejection.message problem)
        | Ok _, _ -> failwith "a member backing its result by the receiver refined an empty slot"

    // A conformance member of a generic interface method is a template whose
    // parameters are the conformance parameters followed by the member's own
    // method parameters. The verifier maps the slot's method parameters onto
    // that suffix; another arity, kind or prefix is not a fulfillment.
    [<Theory;
      InlineData("valid");
      InlineData("extra");
      InlineData("missing");
      InlineData("kind");
      InlineData("prefix");
      Trait("Category", "MIR")>]
    member _.``MIR conformance of a generic interface method maps the member's own parameters``(scenario: string) =
        let source =
            "module Main; interface Show { func Pick[W](self, take value: W): W; } struct Pair { Left: i32; } conform Pair to Show { func Pick[W](self, take value: W): W { return take value; } } export func Main(): i32 { return Pair { Left: 1 }.Pick(42); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let verified = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let forge (body: UncheckedMir) =
            let conformance = Assert.Single(body.Conformances)
            let target = (Assert.Single(conformance.MethodBindings)).Target

            let extra: MirGenericParameter =
                { TypeId = builtins.I32
                  Kind = ConcreteTypeKind }

            let forgeTemplate (template: MirFunctionTemplate) =
                if template.Function.FunctionId <> target then
                    template
                else
                    match scenario with
                    | "extra" ->
                        { template with
                            Parameters = template.Parameters @ [ extra ] }
                    | "missing" -> { template with Parameters = [] }
                    | "kind" ->
                        { template with
                            Parameters =
                                template.Parameters
                                |> List.map (fun parameter ->
                                    { parameter with
                                        Kind = ConstKind builtins.USize }) }
                    | _ -> template

            { body with
                FunctionTemplates = body.FunctionTemplates |> List.map forgeTemplate
                Conformances =
                    if scenario = "prefix" then
                        [ { conformance with
                              Parameters = [ extra ] } ]
                    else
                        body.Conformances }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge (Pipeline.lower builtins verified), scenario with
        | Ok _, "valid" -> ()
        | Error message, "valid" -> failwith $"valid generic method conformance was rejected: {message}"
        // A member template or conformance with another arity, kind or prefix
        // also no longer matches its own applications; whichever of the
        // conformance (MIR027) and application (MIR030) checks runs first
        // reports it.
        | Error message, _ -> Assert.True(message.Contains "MIR027" || message.Contains "MIR030", message)
        | Ok _, _ -> failwith $"forged generic method conformance ({scenario}) was admitted"

    // A scope end names a declared, assigned local, and no use of the local may
    // follow it until the local is declared again.
    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects a use after a scope end and a scope end of an unknown local``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; export func Main(): i32 { var total: i32 = 0; var flag = true; if flag { let local: i32 = 42; total = local; } return total; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable scopeEnds = []

        let forge forgery =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.collect forgery }) }) })
                generic

        forge (fun instruction ->
            match instruction with
            | MirStorageDead local -> scopeEnds <- local :: scopeEnds
            | _ -> ()

            [ instruction ])
        |> Helpers.get
        |> ignore

        Assert.NotEmpty scopeEnds
        let local = List.head scopeEnds

        let useAfterEnd =
            forge (function
                | MirStorageDead scoped as scopeEnd ->
                    [ scopeEnd
                      MirEvaluate
                          { Kind = MirLoadLocal scoped
                            Type = builtins.I32 } ]
                | instruction -> [ instruction ])

        let unknownLocal =
            forge (function
                | MirStorageDead _ -> [ MirStorageDead(LocalId.create (LocalId.value local + 1000000)) ]
                | instruction -> [ instruction ])

        match useAfterEnd, unknownLocal with
        // A load after the scope end reads an unassigned local (MIR006); a scope end
        // of an undeclared local is not a local instruction MIR admits (MIR013).
        | Error afterEnd, Error unknown ->
            Assert.StartsWith("MIR006 malformed value MirLoadLocal", afterEnd)
            Assert.StartsWith("MIR013 invalid local instruction", unknown)
        | _ -> Assert.True(false, "a forged scope end was admitted")

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Callable");
      Trait("Category", "HIR");
      Trait("Category", "MIR")>]
    member _.``Change callable field slots require bidirectional admission through aliases``(alias: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let body =
            if alias then
                "func Probe(value: MutView[Holder]): i32 { return Apply(change value.F); } export func Main(): i32 { return 42; }"
            else
                "export func Main(): i32 { var h = Holder { F: || 1 }; return Apply(change h.F); }"

        let hir =
            Helpers.parse (
                "module Main; struct Holder { F: noalloc no_panic func change(): i32; } func Apply(change f: scoped noalloc no_panic func change(): i32): i32 { return 42; } "
                + body
            )
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let verified = Hir.verify builtins hir |> Helpers.get

        let forged =
            { hir with
                Types =
                    hir.Types
                    |> List.map (fun (definition: HirTypeDefinition) ->
                        match definition.Kind with
                        | HirCallable contract when contract.Scoped ->
                            { definition with
                                Kind = HirCallable { contract with NoPanic = false } }
                        | _ -> definition) }

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("HIR010 invalid callable Change slot refinement", problem)
        | Ok _ -> failwith "HIR admitted a broader writer into a stricter callable field"

        let forge (body: UncheckedMir) =
            { body with
                Types =
                    body.Types
                    |> List.map (fun (definition: MirTypeDefinition) ->
                        match definition.Kind with
                        | MirCallable contract when contract.Scoped ->
                            { definition with
                                Kind = MirCallable { contract with NoPanic = false } }
                        | _ -> definition) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge (Pipeline.lower builtins verified) with
        | Error problem -> Assert.Contains("MIR018 invalid callable Change slot refinement", problem)
        | Ok _ -> failwith "MIR admitted a broader writer into a stricter callable field"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR initializer facts require fresh local storage``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { var value: i32 = 42; value = 43; return value; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable initializers = 0

        let rewrite instruction =
            match instruction with
            | MirInitializeLocal _ ->
                initializers <- initializers + 1
                [ instruction ]
            | MirStoreLocal(local, value) -> [ MirInitializeLocal(local, value) ]
            | _ -> [ instruction ]

        let forged =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun raw ->
                    { raw with
                        Functions =
                            raw.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.collect rewrite }) }) })
                generic

        Assert.True(initializers > 0)

        match forged with
        | Error error -> Assert.StartsWith("MIR015 initialization requires fresh local storage", error)
        | Ok _ -> failwith "an overwrite marked as an initializer was admitted"

    // PERF-REDUNDANT-001 T1.3: the closure-capture walk is MIR verification's one value
    // walk. Its callback order is the former recipe walk's: each function in list order,
    // its block values pushed in order and popped depth first, one charge per value.
    [<Fact; Trait("Category", "MIR")>]
    member _.``the closure-capture walk visits each value once in the former recipe-walk order``() =
        let bound =
            Helpers.bind
                "module Main; func Apply(f: func(i32): i32, value: i32): i32 { return f(value); } func Twice(value: i32): i32 { let offset = value; return Apply(|x| x + offset, value); } export func Main(): i32 { return Twice(21); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let body =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> MirLowering.lower builtins

        let functions = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        let expected =
            [ for function' in functions do
                  yield Choice1Of2 function'.FunctionId
                  let pending = System.Collections.Generic.Stack<MirValue>()

                  for block in function'.Blocks do
                      block.Instructions
                      |> List.collect MirInstruction.values
                      |> List.iter pending.Push

                      MirTerminator.blockValues block.Terminator |> List.iter pending.Push

                  while pending.Count > 0 do
                      let value = pending.Pop()
                      yield Choice2Of2 value
                      MirValue.children value |> List.iter pending.Push ]

        let visited = ResizeArray<Choice<FunctionId, MirValue>>()
        let mutable charges = 0

        let captures =
            MirFacts.closureCaptureParameters
                (fun () -> charges <- charges + 1)
                (fun function' ->
                    visited.Add(Choice1Of2 function'.FunctionId)
                    fun value -> visited.Add(Choice2Of2 value))
                body
                functions

        Assert.True((expected = List.ofSeq visited), "the walk order differs from the former recipe walk")
        Assert.Equal(expected.Length - functions.Length, charges)

        // The capture map does not depend on the callback: each closure body receives the
        // captured fields in its leading parameters.
        Assert.Equal<Map<FunctionId, Set<LocalId>>>(
            captures,
            MirFacts.closureCaptureParameters ignore (fun _ _ -> ()) body functions
        )

        let closures =
            expected
            |> List.choose (function
                | Choice2Of2 { Kind = MirClosedThunk(target, fields, _, _, _) } -> Some(target, fields.Length)
                | _ -> None)

        Assert.NotEmpty closures

        let pinned =
            closures
            |> List.map (fun (target, count) ->
                let closure =
                    functions |> List.find (fun function' -> function'.FunctionId = target)

                target, closure.Parameters |> List.take count |> List.map _.LocalId |> Set.ofList)
            |> Map.ofList

        Assert.Equal<Map<FunctionId, Set<LocalId>>>(pinned, captures)

    // PERF-REDUNDANT-001 T1.3: recipe failures are reported in walk order and only when
    // no function problem is reported first. The expected texts were observed before the
    // two value walks were fused.
    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR recipe failures keep their order behind a function problem``() =
        let bound =
            Helpers.bind
                "module Main; func A(): i32 { var value: i32 = 1; value = 2; return value; } func B(): i32 { return 3; } export func Main(): i32 { return A() + B(); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let recipe (value: MirValue) =
            { value with
                Kind =
                    MirScalarConstantRecipe
                        { ValueType = value.Type
                          Expression = ScalarParameter(TypeId.create 99999) } }

        let forge initializer (raw: UncheckedMir) =
            { raw with
                Functions =
                    raw.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local, value) when initializer ->
                                                    MirInitializeLocal(local, value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value when value.Type = builtins.I32 ->
                                                    MirReturn(recipe value)
                                                | terminator -> terminator) }) }) }

        let outcome initializer =
            match Pipeline.tryAdmitSemanticGenericUnchecked (forge initializer) generic with
            | Error error -> error
            | Ok _ -> failwith "a forged recipe was admitted"

        // One failure per forged return (A, B, Main), each value visited once.
        let missing =
            "MIR015 scalar recipe lacks its owning parameter or associated constraint evidence"

        Assert.Equal(String.concat "\n" [ missing; missing; missing ], outcome false)
        Assert.Equal("MIR015 initialization requires fresh local storage", outcome true)

    [<Fact; Trait("Category", "MIR"); Trait("Category", "MemorySafety")>]
    member _.``MIR initializer rejects storage initialized on one incoming path``() =
        let bound =
            Helpers.bind
                "module Main; func Probe(flag: bool): i32 { var value: i32 = 0; if flag { value = 1; } value = 2; return value; } export func Main(): i32 { return Probe(true); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable changed = 0

        let rewrite instruction =
            match instruction with
            | MirInitializeLocal(_, ({ Kind = MirInt32Constant 0 } as value)) ->
                changed <- changed + 1
                MirEvaluate value
            | MirStoreLocal(local, value) ->
                changed <- changed + 1
                MirInitializeLocal(local, value)
            | _ -> instruction

        let forged =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun raw ->
                    { raw with
                        Functions =
                            raw.Functions
                            |> List.map (fun fn ->
                                { fn with
                                    Blocks =
                                        fn.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.map rewrite }) }) })
                generic

        Assert.Equal(3, changed)

        match forged with
        | Error error -> Assert.StartsWith("MIR015 initialization requires fresh local storage", error)
        | Ok _ -> failwith "an initializer overwrote storage initialized on one predecessor"

    [<Theory;
      InlineData("unknown", false);
      InlineData("before", false);
      InlineData("twice", false);
      InlineData("read", false);
      InlineData("inactive", true);
      InlineData("reset", true);
      Trait("Category", "MIR");
      Trait("Category", "MemorySafety")>]
    member _.``MIR scope ends authenticate possibly active storage``(scenario: string, admitted: bool) =
        let bound =
            Helpers.bind
                "module Main; func Probe(flag: bool): i32 { var value: i32 = 0; if flag { value = 1; } return 42; } export func Main(): i32 { return Probe(true); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable rewritten = false

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun raw ->
                    { raw with
                        Functions =
                            raw.Functions
                            |> List.map (fun fn ->
                                if fn.Parameters.Length <> 1 then
                                    fn
                                else
                                    let local, initial =
                                        fn.Blocks
                                        |> List.collect _.Instructions
                                        |> List.pick (function
                                            | MirInitializeLocal(local, ({ Kind = MirInt32Constant 0 } as value)) ->
                                                Some(local, value)
                                            | _ -> None)

                                    rewritten <- true

                                    let load =
                                        { Kind = MirLoadLocal local
                                          Type = initial.Type }

                                    { fn with
                                        Blocks =
                                            fn.Blocks
                                            |> List.map (fun block ->
                                                let instructions =
                                                    block.Instructions
                                                    |> List.map (fun instruction ->
                                                        match scenario, instruction with
                                                        | "inactive", MirInitializeLocal(stored, value) when
                                                            stored = local
                                                            ->
                                                            MirEvaluate value
                                                        | "inactive", MirStoreLocal(stored, value) when
                                                            stored = local
                                                            ->
                                                            MirInitializeLocal(stored, value)
                                                        | "before", MirInitializeLocal(stored, _) when
                                                            stored = local
                                                            ->
                                                            MirStorageDead local
                                                        | _ -> instruction)

                                                let ending =
                                                    match block.Terminator with
                                                    | Some(MirReturn _) ->
                                                        match scenario with
                                                        | "unknown" -> [ MirStorageDead(LocalId.create 1000000) ]
                                                        | "twice" -> [ MirStorageDead local; MirStorageDead local ]
                                                        | "read" -> [ MirStorageDead local; MirEvaluate load ]
                                                        | "inactive" -> [ MirStorageDead local ]
                                                        | "reset" ->
                                                            [ MirStorageDead local
                                                              MirInitializeLocal(local, initial) ]
                                                        | _ -> []
                                                    | _ -> []

                                                { block with
                                                    Instructions = instructions @ ending }) }) })
                generic

        Assert.True(rewritten)

        match admitted, result with
        | true, Ok _ -> ()
        | false, Error problem -> Assert.StartsWith((if scenario = "read" then "MIR006" else "MIR013"), problem)
        | _ -> failwithf "scope-end %s expected admitted=%b, got %A" scenario admitted result

    [<Fact; Trait("Category", "MIR"); Trait("Category", "MemorySafety")>]
    member _.``MIR rejects an obligation bearing MutView payload store independently``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } func Probe(slot: MutView[Resource], take incoming: Resource) { use old = slot.Replace(take incoming); old.Close(); } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable exchanges = 0

        let rec exchange (value: MirValue) =
            match value.Kind with
            | MirBinary({ Kind = MirLoadLocal local }, MirViewReplace, incoming) -> Some(local, incoming)
            | _ -> MirValue.children value |> List.tryPick exchange

        let rewrite (block: MirBlock) =
            match
                block.Instructions
                |> List.collect MirInstruction.values
                |> List.tryPick exchange
            with
            | Some(local, incoming) ->
                exchanges <- exchanges + 1

                { block with
                    Instructions = block.Instructions @ [ MirStoreField(local, [], incoming) ] }
            | None -> block

        let forged =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun raw ->
                    { raw with
                        Functions =
                            raw.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = (rewrite block).Instructions }) }) })
                generic

        Assert.Equal(1, exchanges)

        match forged with
        | Error error -> Assert.Contains("MIR057 invalid field store", error)
        | Ok _ -> failwith "an obligation-bearing payload was silently retired"

    [<Theory; Trait("Category", "MIR"); Trait("Category", "MemorySafety")>]
    [<InlineData("if value is not .Some(item) { result = 0; }")>]
    [<InlineData("if value is .Some(item) or flag { result = 0; }")>]
    [<InlineData("let selected = flag and value is .Some(item) and item == 42;")>]
    [<InlineData("let selected = match flag { true if value is .Some(item) => item, _ => 0, };")>]
    [<InlineData("let selected = match flag { true if value is .Some(item) and item == 42 => item, _ => 0, };")>]
    [<InlineData("let selected = match flag { true if value is .Some(item) and (flag or item == 42) => item, _ => 0, };")>]
    member _.``condition pattern bindings have authenticated storage ends``(statement: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union Maybe { None, Some(i32) } func Probe(value: Maybe, flag: bool): i32 { var result = 42; { "
            + statement
            + " } return result; } export func Main(): i32 { return 42; }"

        let generic =
            source
            |> Helpers.bindKernelFixture context
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable ended = Set.empty
        let mutable patterns = Set.empty

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun raw ->
            patterns <- raw.SourcePatternLocals |> Set.ofList

            ended <-
                raw.Functions
                |> List.collect (fun f ->
                    f.Blocks
                    |> List.collect (fun b ->
                        b.Instructions
                        |> List.choose (function
                            | MirStorageDead local -> Some(f.FunctionId, local)
                            | _ -> None)))
                |> Set.ofList

            raw)
        |> Helpers.get
        |> ignore

        Assert.NotEmpty patterns

        for binding in patterns do
            Assert.Contains(binding, ended)

    [<Theory; Trait("Category", "MIR"); Trait("Category", "MemorySafety")>]
    [<InlineData("Set", "index")>]
    [<InlineData("Set", "mode")>]
    [<InlineData("Set", "retirement")>]
    [<InlineData("Set", "missing")>]
    [<InlineData("Replace", "index")>]
    [<InlineData("Replace", "mode")>]
    [<InlineData("Replace", "retirement")>]
    [<InlineData("Replace", "missing")>]
    member _.``HIR view updates authenticate their Take argument``(methodName: string, mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            $"module Main; func Probe(slot: MutView[u8]) {{ slot.{methodName}(1); }} export func Main(): i32 {{ return 42; }}"

        let hir = Helpers.bindKernelFixture context source |> Helpers.get |> Hir.lower
        let mutable updates = 0

        let rewrite (expression: HirExpression) =
            match expression.Kind with
            | HirBinary(receiver,
                        (HirViewSet | HirViewReplace as operation),
                        ({ Kind = HirPass(index, mode, retires, cleanup, passed) } as incoming)) ->
                updates <- updates + 1

                let incoming =
                    match mutation with
                    | "index" ->
                        { incoming with
                            Kind = HirPass(index + 1, mode, retires, cleanup, passed) }
                    | "mode" ->
                        { incoming with
                            Kind = HirPass(index, Look, retires, cleanup, passed) }
                    | "retirement" ->
                        { incoming with
                            Kind = HirPass(index, mode, true, cleanup, passed) }
                    | "missing" -> passed
                    | _ -> failwith "unknown Take mutation"

                { expression with
                    Kind = HirBinary(receiver, operation, incoming) }
            | _ -> expression

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(expression, origin) ->
                                        HirExpressionStatement(rewrite expression, origin)
                                    | statement -> statement) }) }

        Assert.Equal(1, updates)

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("HIR060 invalid authenticated view update", problem)
        | Ok _ -> failwith "an unauthenticated Take argument was admitted"

    [<Theory; Trait("Category", "MIR"); Trait("Category", "MemorySafety")>]
    [<InlineData(true)>]
    [<InlineData(false)>]
    member _.``MIR view exchange authenticates receiver and payload types``(wrongReceiver: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; func Probe(slot: MutView[i32], value: i32): i32 { return slot.Replace(value); } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable exchanges = 0

        let rewrite instruction =
            match instruction with
            | MirInitializeLocal(local, ({ Kind = MirBinary(receiver, MirViewReplace, incoming) } as value)) ->
                exchanges <- exchanges + 1

                let receiver, incoming =
                    if wrongReceiver then
                        ({ Kind = MirInt32Constant 0
                           Type = builtins.I32 }
                        : MirValue),
                        incoming
                    else
                        receiver,
                        ({ Kind = MirBooleanConstant false
                           Type = builtins.Bool }
                        : MirValue)

                MirInitializeLocal(
                    local,
                    { value with
                        Kind = MirBinary(receiver, MirViewReplace, incoming) }
                )
            | _ -> instruction

        let forged =
            generic
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun raw ->
                { raw with
                    Functions =
                        raw.Functions
                        |> List.map (fun function' ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions = block.Instructions |> List.map rewrite }) }) })

        Assert.Equal(1, exchanges)

        match forged with
        | Error error -> Assert.Contains("MIR079 invalid authenticated view update", error)
        | Ok _ -> failwith "a view exchange with unauthenticated types was admitted"

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore"); Trait("Category", "MemorySafety")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``terminal view exchange cannot retain local backing``(branch: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let body =
            if branch then
                "if slot.Get().Count() == 0 { return 0; } return 1;"
            else
                "return slot.Get().Count();"

        let hir =
            Helpers.bindKernelFixture
                context
                $"module Main; func Probe(slot: MutView[Span[u8]]): usize {{ let bytes: [u8; 1] = [42; 1]; {body} }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get
            |> Hir.lower

        let probe = hir.Bodies |> List.find (fun body -> body.Name = "Probe")
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        let mutable exchanges = 0

        let forged =
            generic
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun raw ->
                let rewriteFunction (function': MirFunction) =
                    if function'.FunctionId <> probe.FunctionId then
                        function'
                    else
                        let slot = function'.Parameters.Head

                        let spanType =
                            raw.TypeApplications
                            |> List.find (fun application -> application.TypeId = slot.Type)
                            |> _.Arguments
                            |> List.exactlyOne

                        let bytes =
                            function'.Blocks
                            |> List.collect _.Instructions
                            |> List.pick (function
                                | MirDeclareLocal(local, _, typeId) when
                                    raw.FixedArrays
                                    |> List.exists (fun array ->
                                        array.TypeId = typeId && array.ElementTypeId = builtins.U8)
                                    ->
                                    Some(local, typeId)
                                | _ -> None)

                        let exchange: MirValue =
                            { Type = spanType
                              Kind =
                                MirBinary(
                                    { Kind = MirLoadLocal slot.LocalId
                                      Type = slot.Type },
                                    MirViewReplace,
                                    { Kind =
                                        MirUnary(
                                            MirFixedArrayAsSpan,
                                            { Kind = MirLoadLocal(fst bytes)
                                              Type = snd bytes }
                                        )
                                      Type = spanType }
                                ) }

                        let count: MirValue =
                            { Kind = MirUnary(MirSpanCount, exchange)
                              Type = function'.ResultType }

                        let rewriteBlock (block: MirBlock) =
                            let terminator =
                                match block.Terminator with
                                | Some(MirBranch(_, yes, no)) when branch ->
                                    exchanges <- exchanges + 1

                                    Some(
                                        MirBranch(
                                            { Kind =
                                                MirBinary(
                                                    count,
                                                    MirEqual,
                                                    { Kind = MirUnsignedConstant 0UL
                                                      Type = function'.ResultType }
                                                )
                                              Type = builtins.Bool },
                                            yes,
                                            no
                                        )
                                    )
                                | Some(MirReturn _) when not branch ->
                                    exchanges <- exchanges + 1
                                    Some(MirReturn count)
                                | unchanged -> unchanged

                            { block with
                                Terminator = terminator
                                Instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | MirStorageDead local when local = fst bytes ->
                                            MirEvaluate
                                                { Kind = MirUnitConstant
                                                  Type = builtins.Unit }
                                        | instruction -> instruction) }

                        { function' with
                            Blocks = function'.Blocks |> List.map rewriteBlock }

                { raw with
                    Functions = raw.Functions |> List.map rewriteFunction })

        Assert.Equal(1, exchanges)

        match forged with
        | Error error -> Assert.Contains("MIR061 borrowed result cannot escape into Change storage", error)
        | Ok _ -> failwith "a terminal exchange retained local backing in caller storage"

    // Census row verifier-gap/allocator-role-relabel (BP-R130 (c), closed under BP-R170): the
    // phase authority seals each function's and template's parameter roles as trusted lowering
    // copied them from verified HIR, so an `in storage: Allocator` parameter of a local function
    // relabelled Ordinary is MIR063 at SemanticGeneric, while the unforged body is admitted.
    [<Fact; Trait("Category", "MIR")>]
    member _.``an allocator parameter relabelled Ordinary is refused by the authority seal``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; func Inspect(in storage: Allocator): i32 { return 42; } export func Main(in storage: Allocator): i32 { return Inspect(in: storage); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Helpers.lowerHir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let relabel (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if Some function'.FunctionId = body.MainFunctionId then
                            function'
                        else
                            { function' with
                                Parameters =
                                    function'.Parameters
                                    |> List.map (fun parameter ->
                                        if parameter.Role = StorageDestination then
                                            { parameter with Role = Ordinary }
                                        else
                                            parameter) }) }

        let mutable relabelled = 0

        let counted (body: UncheckedMir) =
            let forged = relabel body

            relabelled <-
                List.zip body.Functions forged.Functions
                |> List.sumBy (fun (before, after) ->
                    List.zip before.Parameters after.Parameters
                    |> List.filter (fun (parameter, forgedParameter) ->
                        parameter.Type = builtins.Allocator
                        && parameter.Role = StorageDestination
                        && forgedParameter.Role = Ordinary)
                    |> List.length)

            forged

        Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked id generic)

        Assert.Equal(
            Error "MIR063 boundary event effect authority mismatch",
            Pipeline.tryAdmitSemanticGenericUnchecked counted generic
        )

        Assert.Equal(1, relabelled)

    // rev-final-s3 F5: the parameter-role seal in its other cells. An Ordinary parameter relabelled
    // StorageDestination, and a template's allocator parameter relabelled Ordinary, are MIR063 at
    // SemanticGeneric; an application's allocator parameter relabelled Ordinary after
    // instantiation is MIR063 at Instantiated (the seal is extended by
    // MirAuthority.afterInstantiation). Each forge relabels exactly one parameter, and the unforged
    // bodies are admitted at both stages.
    [<Fact; Trait("Category", "MIR")>]
    member _.``a parameter role relabelled in either direction, in a template or an application, is refused by the authority seal``
        ()
        =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; func Inspect(n: i32, in storage: Allocator): i32 { return n; } func Choose[T](marker: T, in storage: Allocator): i32 { return 41; } export func Main(in storage: Allocator): i32 { return Inspect(1, in: storage) + Choose[bool](true, in: storage); }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Helpers.lowerHir
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        // Relabels the parameters `selected` picks to `role` and counts them.
        let relabel (selected: MirFunction -> MirParameter -> bool) role (functions: MirFunction list) =
            let mutable count = 0

            let forged =
                functions
                |> List.map (fun function' ->
                    { function' with
                        Parameters =
                            function'.Parameters
                            |> List.map (fun parameter ->
                                if selected function' parameter then
                                    count <- count + 1
                                    { parameter with Role = role }
                                else
                                    parameter) })

            forged, count

        let mutable relabelled = []

        let allocator _ (parameter: MirParameter) =
            parameter.Type = builtins.Allocator && parameter.Role = StorageDestination

        // Inspect's `n` is the one Ordinary i32 parameter outside Main.
        let reverse (body: UncheckedMir) =
            let forged, count =
                relabel
                    (fun function' parameter ->
                        Some function'.FunctionId <> body.MainFunctionId
                        && parameter.Type = builtins.I32
                        && parameter.Role = Ordinary)
                    StorageDestination
                    body.Functions

            relabelled <- ("reverse", count) :: relabelled
            { body with Functions = forged }

        let template (body: UncheckedMir) =
            let forged, count =
                relabel allocator Ordinary (body.FunctionTemplates |> List.map _.Function)

            relabelled <- ("template", count) :: relabelled

            { body with
                FunctionTemplates =
                    List.map2
                        (fun template function' -> { template with Function = function' })
                        body.FunctionTemplates
                        forged }

        // Choose[bool] is the one function with a bool parameter after instantiation.
        let application (body: UncheckedMir) =
            let forged, count =
                relabel
                    (fun function' parameter ->
                        function'.Parameters
                        |> List.exists (fun candidate -> candidate.Type = builtins.Bool)
                        && allocator function' parameter)
                    Ordinary
                    body.Functions

            relabelled <- ("application", count) :: relabelled
            { body with Functions = forged }

        Assert.Equal(Ok(), Pipeline.tryAdmitSemanticGenericUnchecked id generic)

        Assert.Equal(
            Error "MIR063 boundary event effect authority mismatch",
            Pipeline.tryAdmitSemanticGenericUnchecked reverse generic
        )

        Assert.Equal(
            Error "MIR063 boundary event effect authority mismatch",
            Pipeline.tryAdmitSemanticGenericUnchecked template generic
        )

        let instantiated = generic |> Pipeline.instantiate |> Helpers.get

        Assert.Equal(Ok(), Pipeline.tryAdmitInstantiatedUnchecked id instantiated |> Result.map ignore)

        Assert.Equal(
            Error "MIR063 boundary event effect authority mismatch",
            Pipeline.tryAdmitInstantiatedUnchecked application instantiated
            |> Result.map ignore
        )

        Assert.Equal<(string * int) list>([ "reverse", 1; "template", 1; "application", 1 ], List.rev relabelled)
