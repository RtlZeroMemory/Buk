namespace Buk.Tests

open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Xunit

type MirTests() =
    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``indexed mutation independently requires mutable backing in HIR and MIR``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { var values = [0]; values[0] = 42; return values[0]; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let immutable =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, _, value, origin) ->
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        match Hir.verify builtins immutable with
        | Error _ -> ()
        | Ok _ -> failwith "HIR admitted indexed mutation of immutable backing"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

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
                                                        | MirDeclareLocal(local, _, typeId) ->
                                                            MirDeclareLocal(local, false, typeId)
                                                        | instruction -> instruction) }) }) })
                generic

        match result with
        | Error _ -> ()
        | Ok _ -> failwith "MIR admitted indexed mutation of immutable backing"

    [<Fact; Trait("Category", "MIR")>]
    member _.``empty store paths require exact mutable view payloads``() =
        let bound =
            Helpers.bind
                "module Main; struct Cell { i32 Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; cell.Value = 42; return cell.Value; }"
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

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``callback return expressions preserve stored parameter origins``(ready: bool) =
        let bound =
            Helpers.bind
                "module Main; view struct Holder { Span[u8] Saved; usize Count; } func Apply(func change action(): usize [noalloc, no_panic, no_trap]): usize [noalloc, no_panic, no_trap] { return action(); } func Save(change Holder destination, Span[u8] borrowed): Span[u8] { var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); }); destination = local; return borrowed; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let applyId =
            hir.Bodies |> List.find (fun body -> body.Name = "Apply") |> _.FunctionId

        let saveId =
            hir.Bodies |> List.find (fun body -> body.Name = "Save") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admit =
            if ready then
                let body =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite body
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let mutable embedded = 0
        let mutable retained = 0

        let rewrite retain (program: UncheckedMir) =
            let holder =
                program.Types |> List.find (fun definition -> definition.Name = "Holder")

            let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")

            let rewriteBody (body: MirFunction) =
                let rewriteInstruction =
                    function
                    | MirStoreLocal(local, ({ Kind = MirProduct(owner, fields) } as value)) when
                        retain && owner = holder.TypeId && body.FunctionId <> saveId
                        ->
                        let borrowed =
                            body.Parameters |> List.find (fun parameter -> parameter.Type = saved.Type)

                        retained <- retained + 1

                        let fields =
                            fields
                            |> List.map (fun (field, value) ->
                                let replacement =
                                    if field = saved.FieldId then
                                        { Kind = MirLoadLocal borrowed.LocalId
                                          Type = borrowed.Type }
                                    else
                                        value

                                field, replacement)

                        MirStoreLocal(
                            local,
                            { value with
                                Kind = MirProduct(owner, fields) }
                        )
                    | instruction -> instruction

                let blocks =
                    body.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions = block.Instructions |> List.map rewriteInstruction })

                let terminalCall =
                    if body.FunctionId = saveId then
                        None
                    else
                        blocks
                        |> List.tryPick (fun block ->
                            match block.Terminator with
                            | Some(MirInvokeNoPanic(target, arguments, _))
                            | Some(MirInvokePanic(target, arguments, _, _)) when target = applyId ->
                                Some(
                                    block,
                                    { Kind = MirCall(target, arguments)
                                      Type = body.ResultType }
                                )
                            | Some(MirReturn _) ->
                                block.Instructions
                                |> List.tryPick (function
                                    | MirEvaluate({ Kind = MirCall(target, _) } as value)
                                    | MirSnapshotLocal(_, ({ Kind = MirCall(target, _) } as value))
                                    | MirStoreLocal(_, ({ Kind = MirCall(target, _) } as value)) when target = applyId ->
                                        Some(block, value)
                                    | _ -> None)
                            | _ -> None)

                match terminalCall with
                | Some(block, value) ->
                    embedded <- embedded + 1

                    let instructions =
                        block.Instructions
                        |> List.filter (function
                            | MirEvaluate candidate
                            | MirSnapshotLocal(_, candidate)
                            | MirStoreLocal(_, candidate) when candidate = value -> false
                            | _ -> true)

                    { body with
                        Blocks =
                            [ { block with
                                  Instructions = instructions
                                  Terminator = Some(MirReturn value) } ] }
                | None -> { body with Blocks = blocks }

            { program with
                Functions = program.Functions |> List.map rewriteBody }

        admit (rewrite false) |> Helpers.get
        Assert.Equal(1, embedded)
        Assert.Equal(0, retained)
        embedded <- 0
        let result = admit (rewrite true)
        Assert.Equal(1, embedded)
        Assert.Equal(1, retained)

        match result with
        | Error problem -> Assert.Contains("MIR061", problem)
        | Ok _ -> failwith "callback return expression lost retaining mutation"

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "MIR");
      Trait("Category", "BorrowCore")>]
    member _.``returned relation and narrow access summary cannot hide a parameter store``
        (ready: bool, retarget: bool)
        =
        let source =
            "module Main; view struct Holder { Span[u8] Saved; usize Count; } func Echo(change Holder destination, Span[u8] borrowed): Span[u8] { destination.Count = 1; return borrowed; } export func Main(): i32 { var kept: [u8; 1] = [3]; var bytes: [u8; 1] = [42]; var holder = Holder { Saved: kept.AsSpan(), Count: 0 }; let echoed = Echo(change holder, bytes.AsSpan()); let count = echoed.Count(); bytes = [7]; if count == 1 and holder.Count == 1 { return 42; } return 0; }"

        let source =
            source
            + " func Unused(change Holder holder, Span[u8] source) { let unused: func change(): Span[u8] = || { holder.Count = 1; return source; }; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let echoId =
            hir.Bodies |> List.find (fun body -> body.Name = "Echo") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

        let admit =
            if ready then
                let body =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite body
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let mutable changed = 0
        let mutable retargeted = 0

        let rewrite retain (program: UncheckedMir) =
            let holder =
                program.Types |> List.find (fun definition -> definition.Name = "Holder")

            let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
            let count = holder.Fields |> List.find (fun field -> field.Name = "Count")
            let echo = program.Functions |> List.find (fun body -> body.FunctionId = echoId)

            { program with
                Functions =
                    program.Functions
                    |> List.map (fun body ->
                        { body with
                            Blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreField(target, [ (owner, field) ], _) when
                                                    retain
                                                    && body.FunctionId = echo.FunctionId
                                                    && owner = holder.TypeId
                                                    && field = count.FieldId
                                                    ->
                                                    let borrowed =
                                                        body.Parameters
                                                        |> List.find (fun parameter -> parameter.Type = saved.Type)

                                                    Assert.Contains(
                                                        RelationDescriptor.relations body.Relations,
                                                        function
                                                        | SharedBorrow({ Root = ResultRoot }, _) -> true
                                                        | _ -> false
                                                    )

                                                    changed <- changed + 1

                                                    MirStoreField(
                                                        target,
                                                        [ holder.TypeId, saved.FieldId ],
                                                        { Kind = MirLoadLocal borrowed.LocalId
                                                          Type = borrowed.Type }
                                                    )
                                                | MirSnapshotLocal(local,
                                                                   ({ Kind = MirClosedThunk(_,
                                                                                            captures,
                                                                                            resultType,
                                                                                            failureType,
                                                                                            cleanup) } as value)) when
                                                    retarget
                                                    ->
                                                    retargeted <- retargeted + 1

                                                    MirSnapshotLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    echo.FunctionId,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    cleanup
                                                                ) }
                                                    )
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(_,
                                                                                         captures,
                                                                                         resultType,
                                                                                         failureType,
                                                                                         cleanup) } as value)) when
                                                    retarget
                                                    ->
                                                    retargeted <- retargeted + 1

                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    echo.FunctionId,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    cleanup
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        admit (rewrite false) |> Helpers.get
        Assert.Equal(0, changed)
        Assert.Equal((if retarget then 1 else 0), retargeted)
        retargeted <- 0
        let result = admit (rewrite true)
        Assert.Equal(1, changed)
        Assert.Equal((if retarget then 1 else 0), retargeted)

        match result with
        | Error problem -> Assert.Contains("MIR061 borrowed result cannot escape into field storage", problem)
        | Ok _ -> failwith "valid returned relation hid the retaining store"

    [<Theory; Trait("Category", "MIR"); InlineData("missing"); InlineData("known"); InlineData("arguments")>]
    member _.``unused generic inherent recipe retains its exact declaration origin``(mutation: string) =
        let bound =
            Helpers.bind
                "module Main; interface Reader { func Read[M](self, M value): i32; } struct Cell[A] { A Value; func Read[M](self, M value): i32 { return 42; } } conform Cell[i32] to Reader; export func Main(): i32 { return 42; }"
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
            "module Main; interface Reader { func Read(self): i32; } struct Pair[A,B] { A First; B Second; func Read(self): i32 { return 42; } } conform[X,Y] Pair[Y,X] to Reader; func ReadOne[R](R value): i32 requires R: Reader { return value.Read(); } export func Main(): i32 { let first = Pair[bool,i32] { First: true, Second: 17 }; let second = Pair[i32,bool] { First: 25, Second: false }; if ReadOne(first) != 42 { return 0; } return ReadOne(second); }"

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
            "module Main; interface Echo { type Item; func Generic[T](take T value): T [pure, noalloc] { return value; } } interface Unused { func Generic[T](take T value): T [pure, noalloc] { return value; } } struct Owner { i32 Value; } conform Owner to Echo { type Item = i32; } struct Other { i32 Value; } conform Other to Echo { type Item = i32; } func GenericOwner[O,T](take T value): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return number + 22; } return 0; }"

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
                                                | MirStoreLocal(local, value) ->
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

    [<Fact; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``callback retention checks actual body despite a stale narrow access summary``() =
        let source =
            "module Main; view struct Holder { Span[u8] Saved; usize Count; } func Apply(func change action(): usize): usize { return action(); } func Probe(change Holder holder, change MutableSpan[u8] buffer) { var replacement = Holder { Saved: holder.Saved, Count: 0 }; let borrowed = Holder { Saved: buffer.AsSpan(), Count: 1 }; let independent = Holder { Saved: holder.Saved, Count: 1 }; Apply(|| { replacement = Holder { Saved: independent.Saved, Count: borrowed.Count }; return 0; }); holder = replacement; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    let holder = program.Types |> List.find (fun value -> value.Name = "Holder")
                    let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
                    let count = holder.Fields |> List.find (fun field -> field.Name = "Count")

                    let functions =
                        program.Functions
                        |> List.map (fun body ->
                            let rewrite =
                                function
                                | MirStoreLocal(target, ({ Kind = MirProduct(typeId, fields) } as value)) when
                                    typeId = holder.TypeId
                                    && (body.Parameters
                                        |> List.exists (fun parameter ->
                                            parameter.LocalId = target && parameter.Mode = Change))
                                    ->
                                    match fields |> List.tryFind (fst >> (=) count.FieldId) with
                                    | Some(_, { Kind = MirField(borrowed, _) }) ->
                                        changed <- changed + 1

                                        let fields =
                                            fields
                                            |> List.map (fun (field, child) ->
                                                if field = saved.FieldId then
                                                    field,
                                                    { Kind = MirField(borrowed, saved.FieldId)
                                                      Type = saved.Type }
                                                else
                                                    field, child)

                                        MirStoreLocal(
                                            target,
                                            { value with
                                                Kind = MirProduct(typeId, fields) }
                                        )
                                    | _ -> MirStoreLocal(target, value)
                                | instruction -> instruction

                            let blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions = List.map rewrite block.Instructions })

                            { body with Blocks = blocks })

                    { program with Functions = functions })
                generic

        Assert.Equal(1, changed)

        match result with
        | Error problem -> Assert.Contains("MIR061 borrowed result cannot escape into whole Change storage", problem)
        | Ok _ -> failwith "a stale access summary hid callback retention"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "Cleanup")>]
    member _.``outgoing failure preserves unrelated and armed cleanup obligations``(armed: bool) =
        let body =
            if armed then
                "use owner = Resource { Value: 42 }; fail Envelope.Owned(take owner);"
            else
                "use owner = Resource { Value: 23 }; owner.Close(); fail Envelope.Owned(Resource { Value: 42 });"

        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} union Envelope {{ Owned(Resource) }} func Run(): i32 fails Envelope {{ {body} }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")
        let cleanup = hir.Bodies |> List.find (fun body -> body.IsCleanup)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let mutable changed = 0

        let admit =
            if armed then
                fun forge -> Pipeline.tryAdmitSemanticGenericUnchecked forge generic
            else
                fun forge -> Pipeline.tryAdmitCodegenReadyUnchecked forge ready

        let result =
            admit (fun program ->
                { program with
                    Functions =
                        program.Functions
                        |> List.map (fun body ->
                            if body.FunctionId <> run.FunctionId then
                                body
                            else
                                let blocks =
                                    body.Blocks
                                    |> List.map (fun block ->
                                        let instructions =
                                            block.Instructions
                                            |> List.choose (fun instruction ->
                                                match instruction with
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirSumCase(owner,
                                                                                     case,
                                                                                     [ { Kind = MirTransfer(true,
                                                                                                            Some _,
                                                                                                            value) } ]) } as stored)) when
                                                    armed
                                                    ->
                                                    changed <- changed + 1

                                                    Some(
                                                        MirStoreLocal(
                                                            local,
                                                            { stored with
                                                                Kind =
                                                                    MirSumCase(
                                                                        owner,
                                                                        case,
                                                                        [ { Kind = MirTransfer(true, None, value)
                                                                            Type = value.Type } ]
                                                                    ) }
                                                        )
                                                    )
                                                | MirEvaluate { Kind = MirCall(target, _) } when
                                                    not armed && target = cleanup.FunctionId
                                                    ->
                                                    changed <- changed + 1
                                                    None
                                                | _ -> Some instruction)

                                        let terminator =
                                            match block.Terminator with
                                            | Some(MirInvokeNoPanic(target, _, success)) when
                                                not armed && target = cleanup.FunctionId
                                                ->
                                                changed <- changed + 1
                                                Some(MirGoto success)
                                            | value -> value

                                        { block with
                                            Instructions = instructions
                                            Terminator = terminator })

                                { body with Blocks = blocks }) })

        Assert.Equal(1, changed)

        match result with
        | Error problem ->
            Assert.Contains(
                (if armed then
                     "MIR052 active cleanup owner is retired"
                 else
                     "MIR057 fallible Take owner escapes failure"),
                problem
            )
        | Ok _ -> failwith "outgoing failure hid an independent cleanup obligation"

    [<Theory;
      InlineData(false, false, false);
      InlineData(false, false, true);
      InlineData(false, true, false);
      InlineData(false, true, true);
      InlineData(true, false, false);
      InlineData(true, false, true);
      InlineData(true, true, false);
      InlineData(true, true, true);
      Trait("Category", "MIR");
      Trait("Category", "SemanticCore")>]
    member _.``outgoing return and failure cannot claim borrowed ownership``
        (change: bool, failure: bool, wrapped: bool)
        =
        let mode = if change then "change " else ""
        let signature = if failure then ": i32 fails Resource" else ": Resource"
        let exit = if failure then "fail" else "return"

        let source =
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Run({mode}Resource borrowed){signature} {{ {exit} Resource {{ Value: 42 }}; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId <> run.FunctionId then
                                    body
                                else
                                    let parameter = Assert.Single body.Parameters

                                    let loaded =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let outgoing =
                                        if wrapped then
                                            { loaded with
                                                Kind = MirTransfer(false, None, loaded) }
                                        else
                                            loaded

                                    let blocks =
                                        body.Blocks
                                        |> List.map (fun block ->
                                            match block.Terminator with
                                            | Some(MirReturn _) when not failure ->
                                                changed <- changed + 1

                                                { block with
                                                    Terminator = Some(MirReturn outgoing) }
                                            | Some(MirFail _) when failure ->
                                                changed <- changed + 1

                                                { block with
                                                    Terminator = Some(MirFail outgoing) }
                                            | _ -> block)

                                    { body with Blocks = blocks }) })
                generic

        Assert.Equal(1, changed)

        match result with
        | Error problem ->
            Assert.Contains(
                (if not failure then
                     "MIR056 invalid storage transfer placement"
                 else
                     "MIR032 borrowed non-Copy parameter"),
                problem
            )
        | Ok _ -> failwith "outgoing borrowed value acquired ownership"

    [<Theory;
      InlineData("direct", true);
      InlineData("transfer", true);
      InlineData("product-borrowed", true);
      InlineData("product-independent", false);
      InlineData("whole-borrowed", true);
      InlineData("whole-independent", false);
      InlineData("whole-ready-borrowed", true);
      InlineData("whole-ready-independent", false);
      InlineData("sum-borrowed", true);
      InlineData("sum-independent", false);
      Trait("Category", "MIR");
      Trait("Category", "BorrowCore")>]
    member _.``compiler borrowed field stores follow selected result paths``(shape: string, reject: bool) =
        let source =
            "module Main; view struct Holder { Span[u8] Saved; usize Count; } view struct Pair { Span[u8] Borrowed; Span[u8] Independent; } union Choice { Pair(Span[u8], Span[u8]) } func Probe(change Holder holder, change MutableSpan[u8] buffer) { let borrowed = buffer.AsSpan(); let pair = Pair { Borrowed: borrowed, Independent: holder.Saved }; let choice = Choice.Pair(borrowed, holder.Saved); let counts = match choice { .Pair(a, b) => a.Count() + b.Count(), }; holder.Count = counts; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable rewritten = 0

        let admit =
            if shape.StartsWith("whole-ready-") then
                let ready =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let result =
            admit (fun body ->
                let holder = body.Types |> List.find (fun value -> value.Name = "Holder")
                let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
                let count = holder.Fields |> List.find (fun field -> field.Name = "Count")
                let pair = body.Types |> List.find (fun value -> value.Name = "Pair")
                let borrowedField = pair.Fields |> List.find (fun field -> field.Name = "Borrowed")

                let independentField =
                    pair.Fields |> List.find (fun field -> field.Name = "Independent")

                let choice = body.Types |> List.find (fun value -> value.Name = "Choice")
                let case = Assert.Single choice.Cases

                let functions =
                    body.Functions
                    |> List.map (fun function' ->
                        let borrowed =
                            function'.Blocks
                            |> List.collect _.Instructions
                            |> List.tryPick (function
                                | MirSnapshotLocal(_, ({ Kind = MirUnary(MirMutableSpanAsSpan, _) } as value))
                                | MirStoreLocal(_, ({ Kind = MirUnary(MirMutableSpanAsSpan, _) } as value)) ->
                                    Some value
                                | _ -> None)

                        match borrowed with
                        | None -> function'
                        | Some borrowed ->
                            let receiver =
                                function'.Parameters
                                |> List.find (fun parameter -> parameter.Type = holder.TypeId)

                            let blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    let instructions =
                                        block.Instructions
                                        |> List.collect (fun instruction ->
                                            match instruction with
                                            | MirSnapshotLocal(_,
                                                               ({ Kind = MirCasePayload(_, caseId, field) } as value))
                                            | MirStoreLocal(_,
                                                            ({ Kind = MirCasePayload(_, caseId, field) } as value)) when
                                                shape.StartsWith("sum-")
                                                && caseId = case.CaseId
                                                && field = case.Fields[if reject then 0 else 1].FieldId
                                                ->
                                                rewritten <- rewritten + 1

                                                [ instruction
                                                  MirStoreField(
                                                      receiver.LocalId,
                                                      [ holder.TypeId, saved.FieldId ],
                                                      value
                                                  ) ]
                                            | _ -> [ instruction ])
                                        |> List.map (function
                                            | MirStoreField(local, [ (typeId, field) ], _) when
                                                typeId = holder.TypeId
                                                && field = count.FieldId
                                                && not (shape.StartsWith("sum-"))
                                                ->
                                                let independent =
                                                    { Kind =
                                                        MirField(
                                                            { Kind = MirLoadLocal local
                                                              Type = holder.TypeId },
                                                            saved.FieldId
                                                        )
                                                      Type = saved.Type }

                                                let value =
                                                    match shape with
                                                    | "transfer" ->
                                                        { borrowed with
                                                            Kind = MirTransfer(false, None, borrowed) }
                                                    | "product-borrowed"
                                                    | "product-independent"
                                                    | "whole-borrowed"
                                                    | "whole-independent"
                                                    | "whole-ready-borrowed"
                                                    | "whole-ready-independent" ->
                                                        let product =
                                                            { Kind =
                                                                MirProduct(
                                                                    pair.TypeId,
                                                                    [ borrowedField.FieldId, borrowed
                                                                      independentField.FieldId, independent ]
                                                                )
                                                              Type = pair.TypeId }

                                                        { Kind =
                                                            MirField(
                                                                product,
                                                                (if reject then
                                                                     borrowedField.FieldId
                                                                 else
                                                                     independentField.FieldId)
                                                            )
                                                          Type = saved.Type }
                                                    | _ -> borrowed

                                                rewritten <- rewritten + 1

                                                if shape.StartsWith("whole-") then
                                                    MirStoreLocal(
                                                        local,
                                                        { Kind =
                                                            MirProduct(
                                                                holder.TypeId,
                                                                [ saved.FieldId, value
                                                                  count.FieldId,
                                                                  { Kind = MirUnsignedConstant 1UL
                                                                    Type = count.Type } ]
                                                            )
                                                          Type = holder.TypeId }
                                                    )
                                                else
                                                    MirStoreField(local, [ holder.TypeId, saved.FieldId ], value)
                                            | instruction -> instruction)

                                    { block with
                                        Instructions = instructions })

                            { function' with Blocks = blocks })

                { body with Functions = functions })

        Assert.Equal(1, rewritten)

        if reject then
            match result with
            | Error problem ->
                Assert.Contains(
                    (if shape = "transfer" then
                         "MIR056 invalid storage transfer placement"
                     elif shape.StartsWith("whole-") then
                         "MIR061 borrowed result cannot escape into whole Change storage"
                     else
                         "MIR061 borrowed result cannot escape into field storage"),
                    problem
                )
            | Ok _ -> failwith "borrowed selected result escaped into field storage"
        else
            result |> Helpers.get

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``interface dispatcher composes block capture disposition``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } interface Dispatcher { func Dispatch(func take action(): i32 fails i32): i32 fails i32; } enum Policy { Value } conform Policy to Dispatcher { func Dispatch(func take action(): i32 fails i32): i32 fails i32 { return action(); } } func Work(take Resource owner): i32 fails i32 { return Policy.Dispatch(|| { owner.Close(); return 42; }); } export func Main(): i32 { return Work(Resource { Value: 42 }) catch { error => error, }; }"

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
            $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Work(take Resource owner): i32 fails i32 {{ defer {{ owner.Close(); }} {ending} }} export func Main(): i32 {{ return Work(Resource {{ Value: 42 }}) catch {{ value => value, }}; }}"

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

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``lowered fallible use requires cleanup on every controlled exit``(removeAll: bool) =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Work(take Resource resource, bool stop): i32 fails i32 { use owned = take resource; if stop { panic; } return 42; } export func Main(): i32 { use resource = Resource { Value: 1 }; return Work(take resource, false) catch { _ => 0, }; }"

        let body = Pipeline.value ready

        let resource =
            body.Types
            |> List.find (fun definition -> definition.Name = "Resource")
            |> _.TypeId

        let cleanup =
            body.Functions
            |> List.find (fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some resource)
            |> _.FunctionId

        let work =
            body.Functions
            |> List.find (fun function' ->
                function'.FailureType.IsSome
                && function'.Parameters
                   |> List.exists (fun parameter -> parameter.Mode = Take && parameter.Type = resource))

        let parameter =
            work.Parameters
            |> List.find (fun parameter -> parameter.Mode = Take && parameter.Type = resource)
            |> _.LocalId

        let owned =
            work.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(local, { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) when
                    source = parameter
                    ->
                    Some local
                | _ -> None)

        let mutable removed = 0

        let rewrite (body: UncheckedMir) =
            let functions =
                body.Functions
                |> List.map (fun function' ->
                    if function'.FunctionId <> work.FunctionId then
                        function'
                    else
                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if not removeAll && block.Terminator <> Some MirPanic then
                                    block
                                else
                                    let instructions =
                                        block.Instructions
                                        |> List.filter (function
                                            | MirEvaluate { Kind = MirCall(target,
                                                                           [ { Kind = MirPass(0,
                                                                                              Take,
                                                                                              true,
                                                                                              _,
                                                                                              { Kind = MirLoadLocal local }) } ]) } when
                                                target = cleanup && local = owned
                                                ->
                                                removed <- removed + 1
                                                false
                                            | _ -> true)

                                    { block with
                                        Instructions = instructions })

                        { function' with Blocks = blocks })

            { body with Functions = functions }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.Equal((if removeAll then 2 else 1), removed)
            Assert.Contains((if removeAll then "MIR057" else "MIR055"), message)
        | Ok _ -> failwith "missing lowered cleanup was admitted"

    [<Theory;
      InlineData("holder");
      InlineData("orphan");
      InlineData("generic-holder");
      InlineData("mapping");
      Trait("Category", "Callable");
      Trait("Category", "HIR")>]
    member _.``HIR scoped environment exemption requires an actual closure owner``(mutation: string) =
        let bound =
            Helpers.bind
                "module Main; struct Holder { i32 Value; } struct GenericHolder[T] { T Value; } func Ignore(GenericHolder[i32] value): i32 { return 42; } func Value(): i32 { return 42; } func Invoke(func action(): i32): i32 { return action(); } func Compose(func action(): i32): i32 { return Invoke(|| action()); } export func Main(): i32 { return Compose(Value); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        hir |> Hir.verify builtins |> Helpers.get |> ignore

        let callable =
            hir.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | HirCallable contract -> contract.Scoped
                | _ -> false)

        let changed =
            if mutation = "orphan" then
                let bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.Name = "Compose" then
                            let statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, range) ->
                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirInt32Constant 42 },
                                            range
                                        )
                                    | statement -> statement)

                            { body with Statements = statements }
                        else
                            body)

                { hir with Bodies = bodies }
            elif mutation = "generic-holder" then
                let templates =
                    hir.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "GenericHolder" then
                            let fields =
                                template.Definition.Fields
                                |> List.map (fun field -> { field with Type = callable.TypeId })

                            { template with
                                Definition =
                                    { template.Definition with
                                        Fields = fields } }
                        else
                            template)

                { hir with TypeTemplates = templates }
            elif mutation = "mapping" then
                let holderField =
                    (hir.Types |> List.find (fun definition -> definition.Name = "Holder")).Fields.Head.FieldId

                let applications =
                    hir.TypeApplications
                    |> List.map (fun application ->
                        let fields = application.FieldIds |> List.map (fun (_, field) -> holderField, field)
                        { application with FieldIds = fields })

                { hir with
                    TypeApplications = applications }
            else
                let types =
                    hir.Types
                    |> List.map (fun definition ->
                        if definition.Name = "Holder" then
                            let fields =
                                definition.Fields
                                |> List.map (fun field -> { field with Type = callable.TypeId })

                            { definition with Fields = fields }
                        else
                            definition)

                { hir with Types = types }

        match Hir.verify builtins changed with
        | Error problem -> Assert.Contains((if mutation = "mapping" then "HIR023" else "HIR084"), problem)
        | Ok _ -> failwith "scoped storage acquired an unauthenticated closure exemption"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``sealed metadata authority covers interface methods and generic applications``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; interface Counter { func Bump(change self) [access change self]; } struct State { i32 Value; } func Touch[T](change State value, T ignored) [access change value.Value] { value.Value = value.Value + 1; return; } export func Main(): i32 { var state = State { Value: 41 }; Touch[i32](change state, 0); return state.Value; }"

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
              "module Std.Kernel; export interface From[S] { func From(take S value): Self [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.FromProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(S value): Self fails NumericConversionError [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.TryFromProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export interface Iterator { func Next(change self): i32; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.IteratorProtocol
              "Buk.Std.Memory",
              "module Std.Memory; @default_noop export interface Discharge[T] { func Discharge(take T value) [noalloc, no_panic, no_trap]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.DischargeProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export interface Eq { func Equals(self, Self other): bool [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
              AuthenticatedProtocolIdentity.EqProtocol
              "Buk.Std.Kernel",
              "module Std.Kernel; export enum Ordering { Less, Equal, Greater } export interface Eq { func Equals(self, Self other): bool [pure, noalloc]; } export interface Ord requires Self: Eq { func Compare(self, Self other): Ordering [pure, noalloc]; } interface Counterfeit { func Value(self): i32; } export func Probe(): i32 { return 0; }",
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
                |> List.map (fun (field, index) -> $"{typeAt index} {field};")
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

    [<Fact;
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      HostileTestId("MIR-SUSPEND-FORGERY");
      HostileTestId("MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("suspend-execution", "hir-forgery-denial", "MIR-SUSPEND-FORGERY");
      PrimitiveFamilyEvidence("suspend-execution", "mir-forgery-denial", "MIR-SUSPEND-FORGERY");
      PrimitiveFamilyEvidence("runtime-host-entry", "hir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("runtime-host-entry", "mir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "hir-forgery-denial", "MIR-TRUSTED-FORGERY");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "mir-forgery-denial", "MIR-TRUSTED-FORGERY")>]
    member _.``compiler suspension primitive authority cannot be forged``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse "module Main; export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            CompilerPrimitive = Some SuspendExecution }) }

        let assertPrimitiveAuthorityRejected result =
            match result with
            | Error message -> Assert.StartsWith("HIR055", message)
            | Ok _ -> failwith "forged compiler primitive authority reached verified HIR"

        Hir.verify builtins forgedHir |> assertPrimitiveAuthorityRejected

        let assertSemanticAuthorityRejected (result: Result<VerifiedHir, string>) =
            match result with
            | Error message -> Assert.True(message.StartsWith("HIR080") || message.StartsWith("HIR081"), message)
            | Ok _ -> failwith "forged semantic authority reached verified HIR"

        let concurrencyPrimitives =
            [ RuntimeHostEntry
              RuntimeScopeSpawn
              MutexAcquire
              MutexScopedAcquire
              RwLockReadAcquire
              RwLockWriteAcquire
              RwLockScopedReadAcquire
              RwLockScopedWriteAcquire
              LockGuardRelease
              RetainedCallbackStart
              RetainedCallbackFinish
              StructuredChildStart ]

        for primitive in concurrencyPrimitives do
            Hir.verify
                builtins
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                ConcurrencyPrimitive = Some primitive }) }
            |> assertSemanticAuthorityRejected

        for role in [ ForeignThreadStartSupport; ForeignThreadJoinSupport ] do
            Hir.verify
                builtins
                { hir with
                    Bodies =
                        hir.Bodies
                        |> List.map (fun body ->
                            { body with
                                RuntimeLinkRole = Some role }) }
            |> assertSemanticAuthorityRejected

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        for primitive in concurrencyPrimitives do
            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        { body with
                            Functions =
                                body.Functions
                                |> List.map (fun function' ->
                                    { function' with
                                        ConcurrencyPrimitive = Some primitive }) })
                    generic
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged concurrency primitive reached specialization"

        for role in [ ForeignThreadStartSupport; ForeignThreadJoinSupport ] do
            match
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        { body with
                            Functions =
                                body.Functions
                                |> List.map (fun function' ->
                                    { function' with
                                        RuntimeLinkRole = Some role }) })
                    generic
            with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "forged runtime link reached specialization"

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    CompilerPrimitive = Some SuspendExecution }) })
                generic
        with
        | Error message -> Assert.Contains("MIR063", message)
        | Ok _ -> failwith "forged compiler primitive reached specialization"

        let package = "trusted_runtime"

        let declaration =
            Ffi.trustedFunctionKey package "Trusted.Runtime" "SuspendExecutionOnce"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedSuspendExecution ]) "test receipt"
            |> Helpers.get

        let trustedHir =
            Helpers.parse
                "module Trusted.Runtime; export trusted func SuspendExecutionOnce(i32 value): i32 { return value; }"
            |> Binding.bindPackageModule package None (Some authority) None context
            |> Helpers.get
            |> fun bound -> Hir.lower { Module = bound; Main = None }

        let trustedBody = trustedHir.Bodies |> List.exactlyOne

        Hir.verifyLibrary
            builtins
            { trustedHir with
                Bodies =
                    [ { trustedBody with
                          OwnerTypeId = Some builtins.I32 } ] }
        |> assertPrimitiveAuthorityRejected

        Hir.verifyLibrary
            builtins
            { trustedHir with
                CExports = [ trustedBody.FunctionId, "park" ] }
        |> assertPrimitiveAuthorityRejected

        let rejectHir transform =
            Hir.verifyLibrary
                builtins
                { trustedHir with
                    Bodies = [ transform trustedBody ] }
            |> assertPrimitiveAuthorityRejected

        rejectHir (fun body -> { body with Parameters = [] })

        rejectHir (fun body ->
            { body with
                Parameters = body.Parameters |> List.map (fun parameter -> { parameter with Mode = Take }) })

        rejectHir (fun body -> { body with ResultType = builtins.U32 })

        rejectHir (fun body ->
            { body with
                FailureType = Some builtins.I32 })

        rejectHir (fun body -> { body with Pure = false })

        rejectHir (fun body ->
            { body with
                Effects = Set.singleton EffectDomain.Io })

        rejectHir (fun body -> { body with Statements = [] })

        let trustedGeneric =
            trustedHir
            |> Hir.verifyLibrary builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let rejected transform =
            match Pipeline.tryAdmitSemanticGenericUnchecked transform trustedGeneric with
            | Error message -> Assert.Contains("MIR063", message)
            | Ok _ -> failwith "invalid compiler primitive shape reached specialization"

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            OwnerTypeId = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                CExports = [ trustedBody.FunctionId, "park" ] })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Parameters = [] }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            ResultType = builtins.U32 }) })

        rejected (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            FailureType = Some builtins.I32 }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with NoAlloc = false }) })

        rejected (fun body ->
            { body with
                Functions = body.Functions |> List.map (fun function' -> { function' with Blocks = [] }) })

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
                                                    | MirStoreLocal(local, ({ Kind = MirFunctionAddress _ } as value)) ->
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
                "module Main; export type Work = unsafe scoped func(): i32; unsafe func Value(): i32 { return 42; } func Relocate(Work input): i32 { unsafe \"the unsafe callable target is intentionally acquired here\" { let action: Work = Value; } let forwarded: Work = input; return 42; } export func Main(): i32 { return 42; }"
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
                                    | MirStoreLocal(_, ({ Kind = MirFunctionAddress _ } as value)) -> Some value
                                    | _ -> None)

                            let forwarded =
                                instructions
                                |> List.pick (function
                                    | MirStoreLocal(_, ({ Kind = MirLoadLocal _ } as value)) when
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
                                                    | MirStoreLocal(local, { Kind = MirFunctionAddress _ }) ->
                                                        MirStoreLocal(local, forwarded)
                                                    | MirStoreLocal(local, ({ Kind = MirLoadLocal _ } as value)) when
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
            Helpers.codegenReadySource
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
                                                | MirStoreLocal(local, ({ Kind = MirFunctionAddress _ } as value)) ->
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
                "module Main; @move_only struct Token { i32 Value; } func Consume(i32 seed, take i32 value) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { let token = Token { Value: 0 }; let seed = 21; var items = SmallList[i32, 1].Create(); items.Drain([copy seed] |value| Consume(seed, take value)); return 42; }"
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
                "module Main; struct Pair { i32 Value; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export func Main(): i32 { use owner = Resource { Value: 0 }; let value = Pair { Value: 42 }; let action: func(): i32 = [copy value] || value.Value; return action(); }"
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
                                            | MirStoreLocal(local, value) -> MirStoreLocal(local, rewriteMir value)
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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeMirCapture value)
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)
        Assert.True(mirChanged)

    [<Theory; Trait("Category", "MirVerifier")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``field update verifies its old case and surviving destination``(retireDestination: bool) =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State State; @cleanup func Close(take self) { Drop(take self.State); return; } } func Noop() { return; } func Drop(take State state) { return match state { .Empty => Noop(), .Ready(value) => value.Close(), }; } func Retire(take Holder holder): i32 { holder.Close(); return 42; } func Update(change Holder holder) { if holder.State is .Empty { holder.State = State.Ready(Resource { Value: 42 }); } return; } export func Main(): i32 { return 42; }"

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
        let generic = Hir.verify builtins hir |> Helpers.get |> Pipeline.lower builtins
        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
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

                            let forgeInstruction instruction =
                                match instruction with
                                | MirStoreField(local,
                                                path,
                                                ({ Kind = MirSumCase(typeId, caseId, [ payload ]) } as value)) ->
                                    MirStoreField(
                                        local,
                                        path,
                                        { value with
                                            Kind = MirSumCase(typeId, caseId, [ forgePayload payload ]) }
                                    )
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
                generic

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

    [<Theory; Trait("Category", "HirVerifier"); Trait("Category", "MirVerifier")>]
    [<InlineData(false, "call")>]
    [<InlineData(true, "call")>]
    [<InlineData(false, "return")>]
    [<InlineData(true, "return")>]
    [<InlineData(false, "field")>]
    [<InlineData(true, "field")>]
    member _.``borrowed parameter authority cannot replace ownership at phase admission``
        (change: bool, operation: string)
        =
        let mode = if change then Change else Look

        let declaration =
            match operation with
            | "return" -> "func Run(take Resource value): Resource { return take value; }"
            | "field" -> "func Run(take Wrapper value): i32 { return Consume(take value.Value); }"
            | _ -> "func Run(take Resource value): i32 { return Consume(take value); }"

        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } struct Wrapper { Resource Value; i32 Tag; @cleanup func Close(take self) { self.Value.Close(); return; } } func Consume(take Resource value): i32 { let result = value.Value; value.Close(); return result; } "
            + declaration
            + " export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let verified = Hir.verify builtins hir |> Helpers.get
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = run.FunctionId then
                            { body with
                                Parameters =
                                    body.Parameters |> List.map (fun parameter -> { parameter with Mode = mode }) }
                        else
                            body) }

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "HIR admitted borrowed owner retirement"

        let generic = Pipeline.lower builtins verified

        let mismatched =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId = run.FunctionId then
                                    { body with
                                        Parameters =
                                            body.Parameters
                                            |> List.map (fun parameter -> { parameter with Mode = mode }) }
                                else
                                    body) })
                generic

        match mismatched with
        | Error problem -> Assert.Contains("MIR061", problem)
        | Ok _ -> failwith "MIR admitted mismatched access authority"

        let prefix = if change then "change " else ""

        let borrowedDeclaration =
            match operation with
            | "return" -> $"func Run({prefix}Resource value): Resource {{ return Resource {{ Value: 42 }}; }}"
            | "field" -> $"func Run({prefix}Wrapper value): i32 {{ return 42; }}"
            | _ -> $"func Run({prefix}Resource value): i32 {{ return 42; }}"

        let borrowedContext = Helpers.semanticContext ()
        let borrowedBuiltins = Helpers.builtins borrowedContext

        let borrowedHir =
            Helpers.parse (source.Replace(declaration, borrowedDeclaration))
            |> Binding.bindModule borrowedContext
            |> Result.bind (EntryPoint.validateExecutable borrowedBuiltins)
            |> Helpers.get
            |> Hir.lower

        let borrowedRun = borrowedHir.Bodies |> List.find (fun body -> body.Name = "Run")
        let consume = borrowedHir.Bodies |> List.find (fun body -> body.Name = "Consume")

        let borrowedGeneric =
            borrowedHir
            |> Hir.verify borrowedBuiltins
            |> Helpers.get
            |> Pipeline.lower borrowedBuiltins

        let mutable replaced = 0

        let forgedMir =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId <> borrowedRun.FunctionId then
                                    body
                                else
                                    let parameter = Assert.Single body.Parameters

                                    let loaded =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let payload =
                                        if operation = "field" then
                                            let wrapper =
                                                program.Types
                                                |> List.find (fun definition -> definition.TypeId = parameter.Type)

                                            let field =
                                                wrapper.Fields |> List.find (fun field -> field.Name = "Value")

                                            { Kind = MirField(loaded, field.FieldId)
                                              Type = field.Type }
                                        else
                                            loaded

                                    let retired =
                                        if operation = "return" then
                                            { Kind = MirTransfer(true, None, payload)
                                              Type = payload.Type }
                                        else
                                            { Kind =
                                                MirCall(
                                                    consume.FunctionId,
                                                    [ { Kind = MirPass(0, Take, true, None, payload)
                                                        Type = payload.Type } ]
                                                )
                                              Type = borrowedBuiltins.I32 }

                                    { body with
                                        Blocks =
                                            body.Blocks
                                            |> List.map (fun block ->
                                                match block.Terminator with
                                                | Some(MirReturn { Kind = MirLoadLocal returned }) when
                                                    operation = "return"
                                                    ->
                                                    { block with
                                                        Instructions =
                                                            block.Instructions
                                                            |> List.map (function
                                                                | MirStoreLocal(local, _) when local = returned ->
                                                                    replaced <- replaced + 1
                                                                    MirStoreLocal(local, retired)
                                                                | instruction -> instruction) }
                                                | Some(MirReturn _) ->
                                                    replaced <- replaced + 1

                                                    { block with
                                                        Terminator = Some(MirReturn retired) }
                                                | _ -> block) }) })
                borrowedGeneric

        Assert.Equal(1, replaced)

        match forgedMir with
        | Error problem -> Assert.Contains("MIR032 borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "MIR admitted borrowed owner retirement"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    [<InlineData("[take resource]")>]
    [<InlineData("")>]
    member _.``Take capture disarms caller cleanup only at construction``(captures: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                $"module Main; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource value): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; let actionValue: scoped func take(): i32 = {captures} || Consume(take resource); use action = take actionValue; return action(); }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let main = hir.Bodies |> List.find (fun body -> body.Name = "Main")

        let callerCleanup, resource =
            main.Statements
            |> List.pick (function
                | HirUse(cleanup, local, _, { Kind = HirProduct _ }, _) -> Some(cleanup, local)
                | _ -> None)

        let closureId, captured =
            main.Statements
            |> List.pick (function
                | HirLocalDeclaration(_, _, { Kind = HirClosedThunk(target, values, _, _) }, _) ->
                    Some(target, snd (Assert.Single values))
                | _ -> None)

        match captured.Kind with
        | HirPass(_, Take, true, Some cleanup, { Kind = HirLocal local }) ->
            Assert.Equal(callerCleanup, cleanup)
            Assert.Equal(resource, local)
        | value -> failwithf "unexpected construction capture: %A" value

        let mutable changed = 0

        let forgeStatement statement =
            match statement with
            | HirReturn(local,
                        ({ Kind = HirCall(target,
                                          failureType,
                                          failure,
                                          [ ({ Kind = HirPass(index, Take, true, None, nested) } as argument) ]) } as value),
                        origin) ->
                changed <- changed + 1

                let argument =
                    { argument with
                        Kind = HirPass(index, Take, true, Some callerCleanup, nested) }

                HirReturn(
                    local,
                    { value with
                        Kind = HirCall(target, failureType, failure, [ argument ]) },
                    origin
                )
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> closureId then
                            body
                        else
                            { body with
                                Statements = body.Statements |> List.map forgeStatement }) }

        Assert.Equal(1, changed)

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("HIR047", problem)
        | Ok _ -> failwith "caller cleanup ID leaked into the generated body"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``CodegenReady authenticates closure environment cleanup plans``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let validReady =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Alternate(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take Resource value): i32 { let result = value.Value; value.Close(); return result; } export func Main(): i32 { use first = Resource { Value: 20 }; use second = Resource { Value: 22 }; let actionValue: scoped func take(): i32 = [take first, take second] || Consume(take first) + Consume(take second); use action = take actionValue; return action(); }"

        let valid = Pipeline.value validReady

        let captures, cleanup =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, cleanup) }) when
                    cleanup.Actions.Length > 1
                    ->
                    Some(captures, cleanup)
                | _ -> None)

        let expectedCleanupOrder = captures |> List.map fst |> List.rev

        let actualCleanupOrder =
            cleanup.Actions
            |> List.collect (function
                | MirClosureDeferredThunk(_, captures) ->
                    captures
                    |> List.choose (fun (field, mode, _) -> if mode = Take then Some field else None)
                | MirClosureStaticCleanup(field, _, _)
                | MirClosureIntrinsicCleanup(field, _, _)
                | MirClosureCallableCleanup(field, _) -> [ field ])

        Assert.Equal<FieldId list>(expectedCleanupOrder, actualCleanupOrder)

        let mutable changed = false

        let omitCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when
                not cleanup.Actions.IsEmpty || not cleanup.Reclaims.IsEmpty
                ->
                changed <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { Origins = []
                              Actions = []
                              Reclaims = [] }
                        ) }
            | _ -> value

        let forged =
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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, omitCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(changed)

        match Pipeline.tryAdmitUnchecked builtins forged with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted an omitted closure cleanup plan"

        let mutable reordered = false

        let reorderCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when cleanup.Actions.Length > 1 ->
                reordered <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = List.rev cleanup.Actions }
                        ) }
            | _ -> value

        let reorderedBody =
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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, reorderCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(reordered)
        Assert.True(Pipeline.tryAdmitUnchecked builtins reorderedBody |> Result.isError)

        let originalCleanupTarget, cleanupType =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, _, _, _, cleanup) }) ->
                    cleanup.Actions
                    |> List.tryPick (function
                        | MirClosureStaticCleanup(_, typeId, target) -> Some(target, typeId)
                        | _ -> None)
                | _ -> None)
            |> List.head

        let alternateCleanupTarget =
            valid.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && function'.Parameters |> List.map _.Mode = [ Take ]
                && function'.Parameters |> List.map _.Type = [ cleanupType ]
                && function'.ResultType = builtins.Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forgeCleanupAction rewrite (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = cleanup.Actions |> List.map rewrite }
                        ) }
            | _ -> value

        let forgeBody rewrite =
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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeCleanupAction rewrite value)
                                                | instruction -> instruction) }) }) }

        let substitutedTarget =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedTarget with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a same-signature closure cleanup target substitution"

        let coordinatedTargetSubstitution =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        let coordinatedTargetSubstitution =
            { coordinatedTargetSubstitution with
                Functions =
                    coordinatedTargetSubstitution.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(target,
                                                                                         captures,
                                                                                         resultType,
                                                                                         failureType,
                                                                                         cleanup) } as value)) ->
                                                    let origins =
                                                        cleanup.Origins
                                                        |> List.map (fun (cleanupId, action) ->
                                                            cleanupId,
                                                            match action with
                                                            | MirClosureStaticCleanup(field, typeId, target) when
                                                                target = originalCleanupTarget
                                                                ->
                                                                MirClosureStaticCleanup(
                                                                    field,
                                                                    typeId,
                                                                    alternateCleanupTarget
                                                                )
                                                            | other -> other)

                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    target,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    { cleanup with Origins = origins }
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> coordinatedTargetSubstitution) validReady with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "sealed authority admitted coordinated closure cleanup origin and target forgery"

        let substitutedKind =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) ->
                    MirClosureDeferredThunk(target, [ field, Take, typeId ])
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedKind with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a static-to-deferred closure cleanup substitution"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``implicit closure captures beneath await are rewritten to thunk parameters``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self, i32 value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped func take(): i32 suspends; func Run[T](T waiter): i32 requires T: Waiter { let captured = 42; let action: Work = || await T.Wait(waiter, captured); return await action(); } export func Main(): i32 { return 42; }"
        |> Pipeline.value
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Look closure across await retains its environment and backing locals``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, in: Allocator storage): usize fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); let span = values.AsSpan(); let read: scoped func(): usize = [span] || span.Count(); let resumed = await waiter.Wait(); resumed; return read(); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let lookCapture =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    captures
                    |> List.tryPick (fun (_, capture) ->
                        match capture.Kind with
                        | MirPass(_, Look, _, _, { Kind = MirLoadLocal local }) -> Some local
                        | _ -> None)
                | _ -> None)
            |> List.exactlyOne

        let unit = Abi.plan Helpers.target ready |> Helpers.get
        let plan = unit.Runtime.AsyncFunctions.Values |> Seq.exactlyOne

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

        Assert.Contains(plan.Fields, fun (field: AsyncFrameField) -> field.Role = RetainedLocal lookCapture)

        Assert.True(
            plan.Fields
            |> List.filter (fun (field: AsyncFrameField) ->
                match field.Role with
                | RetainedLocal _ -> true
                | _ -> false)
            |> List.length
            >= 2
        )

        let invalid =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, in: Allocator storage): usize fails AllocError { var values = List[i32].Create(1); values.AddReserved(42); let span = values.AsSpan(); let read: scoped func(): usize = [span] || span.Count(); let resumed = await waiter.Wait(); values.Reserve(2); resumed; return read(); } export func Main(): i32 { return 42; }"

        let failure =
            Assert.ThrowsAny<System.Exception>(fun () -> Helpers.codegenReadySource invalid |> ignore)

        Assert.Contains("MIR061", failure.Message)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``reassigned closures retain every Look and Change backing across await``() =
        let assertCapturesRetained source =
            let ready = Helpers.codegenReadySource source
            let raw = Pipeline.value ready

            let captures =
                raw.Functions
                |> List.collect _.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirStoreLocal(closureLocal, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                        captures
                        |> List.tryPick (fun (_, capture) ->
                            match capture.Kind with
                            | MirPass(_, (Look | Change), _, _, { Kind = MirLoadLocal local }) ->
                                Some(closureLocal, local)
                            | _ -> None)
                    | _ -> None)
                |> List.groupBy fst
                |> List.find (fun (_, entries) -> entries.Length > 1)
                |> fun (_, entries) -> entries |> List.map snd |> Set.ofList

            let plan =
                (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
                |> Seq.exactlyOne

            Assert.Contains(
                plan.Fields,
                fun field ->
                    match field.Role with
                    | ClosureEnvironment _ -> true
                    | _ -> false
            )

            for capture in captures do
                Assert.Contains(plan.Fields, fun field -> field.Role = RetainedLocal capture)

        assertCapturesRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let early = 20; let late = 22; var action: scoped func(): i32 = [early] || early; let firstWait = await waiter.Wait(); firstWait; let left = action(); action = [late] || late; let secondWait = await waiter.Wait(); secondWait; return left + action(); } export func Main(): i32 { return 42; }"

        assertCapturesRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Read(change i32 value): i32 { return value; } func Run(erased Waiter waiter, bool alternate): i32 { var early = 20; var late = 22; var action: scoped func change(): i32 = [change early] || Read(change early); if alternate { action = [change late] || Read(change late); } let resumed = await waiter.Wait(); resumed; return action(); } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``closure captures assigned after the last await stay off the frame``() =
        let assertAdmitted source =
            Helpers.codegenReadySource source |> Pipeline.value |> ignore

        assertAdmitted
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { i32 Value; } func Run(erased Waiter waiter): i32 { let early = 20; var action: scoped func(): i32 = [early] || early; let resumed = await waiter.Wait(); resumed; let later = Guard { Value: 22 }; action = [later] || later.Value; return action(); } export func Main(): i32 { return 42; }"

        assertAdmitted
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @no_suspend struct Guard { i32 Value; } func ReadI32(change i32 value): i32 { return value; } func ReadGuard(change Guard value): i32 { return value.Value; } func Run(erased Waiter waiter): i32 { var early = 20; var action: scoped func change(): i32 = [change early] || ReadI32(change early); let resumed = await waiter.Wait(); resumed; var later = Guard { Value: 22 }; action = [change later] || ReadGuard(change later); return action(); } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``moved closure aliases across await retain the originating environment``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let captured = 42; let first: scoped func(): i32 = [captured] || captured; let second: scoped func(): i32 = first; let third: scoped func(): i32 = second; let resumed = await waiter.Wait(); resumed; return third(); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let backing =
            raw.Functions
            |> List.find (fun function' -> function'.Execution = Suspending)
            |> _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, { Kind = MirInt32Constant 42 }) -> Some local
                | _ -> None)
            |> List.exactlyOne

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

        Assert.Contains(plan.Fields, fun (field: AsyncFrameField) -> field.Role = RetainedLocal backing)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``non-callable move aliases retain only the live owner across await``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @move_only struct Packet { [u8; 256] Bytes; } func Consume(take Packet packet): i32 { packet.Bytes[0]; return 42; } func Run(erased Waiter waiter): i32 { let first = Packet { Bytes: [42; 256] }; let second: Packet = first; let third: Packet = second; let resumed = await waiter.Wait(); resumed; return Consume(take third); } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready
        let packetType = raw.Types |> List.find (_.Name >> (=) "Packet") |> _.TypeId

        let packetLocals =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirDeclareLocal(local, _, typeId) when typeId = packetType -> Some local
                | _ -> None)
            |> Set.ofList

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        let retainedPackets =
            plan.Fields
            |> List.choose (fun field ->
                match field.Role with
                | RetainedLocal local when Set.contains local packetLocals -> Some local
                | _ -> None)

        Assert.Single retainedPackets |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Take nested closures across await retain every environment``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func take(): i32; func Run(erased Waiter waiter): i32 { let captured = 42; let inner: Work = [take captured] || captured; let outerValue: Work = [take inner] || inner(); use outer = take outerValue; let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

        let raw = Pipeline.value ready

        let closureLocals =
            raw.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, { Kind = MirClosedThunk _ }) -> Some local
                | _ -> None)

        let plan =
            (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
            |> Seq.exactlyOne

        Assert.Equal(2, closureLocals.Length)

        Assert.Contains(
            plan.Fields,
            fun (field: AsyncFrameField) ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false
        )

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``borrowed nested callables retain their stack slot across await``() =
        let assertInnerRetained source =
            let ready = Helpers.codegenReadySource source
            let raw = Pipeline.value ready

            let inner =
                raw.Functions
                |> List.find (fun function' -> function'.Execution = Suspending)
                |> _.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirStoreLocal(local, { Kind = MirClosedThunk _ }) -> Some local
                    | _ -> None)
                |> List.head

            let plan =
                (Abi.plan Helpers.target ready |> Helpers.get).Runtime.AsyncFunctions.Values
                |> Seq.exactlyOne

            Assert.Contains(plan.Fields, fun field -> field.Role = RetainedLocal inner)

        assertInnerRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func(): i32; func Run(erased Waiter waiter): i32 { let captured = 42; let inner: Work = [captured] || captured; let outer: Work = [inner] || inner(); let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

        assertInnerRetained
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } type Work = scoped noalloc no_panic no_trap func change(): i32; func Run(erased Waiter waiter): i32 { var captured = 42; var inner: Work = [change captured] || captured; var outer: Work = [change inner] || inner(); let resumed = await waiter.Wait(); return outer() + resumed; } export func Main(): i32 { return 42; }"

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``closure dependency planning is iterative and explicitly bounded``() =
        let locals = List.init 12000 (fun index -> LocalId.create (index + 1))

        let dependencies =
            locals
            |> List.pairwise
            |> List.map (fun (previous, current) -> current, Set.singleton previous)
            |> Map.ofList

        let closed =
            MirAsync.closeClosureDependencies dependencies (Set.singleton locals[locals.Length - 1])
            |> Helpers.get

        Assert.Equal(locals.Length, closed.Count)

        let overBudget =
            List.init 16385 (fun index -> LocalId.create (index + 1)) |> Set.ofList

        match MirAsync.closeClosureDependencies Map.empty overBudget with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "closure dependency planning exceeded its node budget"

        let template =
            Helpers.codegenReadySource "module Main; export func Main(): i32 { return 42; }"
            |> Pipeline.value
            |> _.Functions
            |> List.exactlyOne

        let blockCount = 12000

        let blocks =
            List.init blockCount (fun index ->
                let id = BlockId.create (blockCount - index - 1)

                { Id = id
                  Instructions = []
                  Terminator =
                    if index = blockCount - 1 then
                        Some(
                            MirReturn
                                { Kind = MirInt32Constant 42
                                  Type = template.ResultType }
                        )
                    else
                        Some(MirGoto(BlockId.create (blockCount - index - 2))) })

        MirAsync.plan { template with Blocks = blocks } |> Helpers.get |> ignore

        let moveChain count =
            let closureLocals = List.init count (fun index -> LocalId.create (index + 1))

            let cleanup =
                { Origins = []
                  Actions = []
                  Reclaims = [] }

            let first =
                MirStoreLocal(
                    closureLocals.Head,
                    { Kind = MirClosedThunk(template.FunctionId, [], template.ResultType, None, cleanup)
                      Type = template.ResultType }
                )

            let moves =
                closureLocals
                |> List.pairwise
                |> List.map (fun (source, target) ->
                    MirStoreLocal(
                        target,
                        { Kind =
                            MirTransfer(
                                true,
                                None,
                                { Kind = MirLoadLocal source
                                  Type = template.ResultType }
                            )
                          Type = template.ResultType }
                    ))

            { template with
                Blocks =
                    [ { Id = BlockId.create 0
                        Instructions = first :: moves
                        Terminator =
                          Some(
                              MirReturn
                                  { Kind = MirInt32Constant 42
                                    Type = template.ResultType }
                          ) } ] }

        MirAsync.plan (moveChain 12000) |> Helpers.get |> ignore

        match MirAsync.plan (moveChain 16385) with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "closure-flow construction exceeded its node budget"

        let highFact = moveChain 12000
        let head = highFact.Blocks |> List.exactlyOne

        let tail =
            [ for index in 1..100 do
                  { Id = BlockId.create index
                    Instructions = []
                    Terminator =
                      if index = 100 then
                          Some(
                              MirReturn
                                  { Kind = MirInt32Constant 42
                                    Type = template.ResultType }
                          )
                      else
                          Some(MirGoto(BlockId.create (index + 1))) } ]

        match
            MirAsync.plan
                { highFact with
                    Blocks =
                        { head with
                            Terminator = Some(MirGoto(BlockId.create 1)) }
                        :: tail }
        with
        | Error problem -> Assert.Equal("MIR065 closure planning exceeded its bounded graph budget", problem)
        | Ok _ -> failwith "aggregate closure fact work exceeded its planning budget"

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``atomic operands participate in await discovery and frame liveness``() =
        let contained =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Suspend(erased Waiter waiter): i32 { let value = Atomic[i32].Create(await waiter.Wait()); return 0; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let containedFrame =
            contained.Functions
            |> List.find (fun function' -> function'.Execution = Suspending)
            |> _.Frame
            |> Option.get

        Assert.Single(containedFrame.AwaitPoints) |> ignore

        let live =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Pick(i32 left, i32 right): i32 { return left + right; } func Suspend(erased Waiter waiter): i32 { let before = 41; let resumed = await waiter.Wait(); let value = Atomic[i32].Create(Pick(before, resumed)); return 0; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let suspend =
            live.Functions |> List.find (fun function' -> function'.Execution = Suspending)

        let before =
            suspend.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(local, { Kind = MirInt32Constant 41 }) -> Some local
                | _ -> None)

        let point = suspend.Frame.Value.AwaitPoints |> List.exactlyOne
        Assert.Contains(before, point.LiveLocals)

        let atomic =
            Helpers.codegenReadySource
                "module Main; export func Main(): i32 { let value = Atomic[i32].Create(42); return 42; }"

        let forgeAwait (body: UncheckedMir) =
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
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirAtomicOperation(operation,
                                                                                             plan,
                                                                                             value :: rest) } as stored)) ->
                                                    MirStoreLocal(
                                                        local,
                                                        { stored with
                                                            Kind =
                                                                MirAtomicOperation(
                                                                    operation,
                                                                    plan,
                                                                    { value with Kind = MirAwait value } :: rest
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        match
            Pipeline.tryAdmitUnchecked
                (Helpers.builtins (Helpers.semanticContext ()))
                (forgeAwait (Pipeline.value atomic))
        with
        | Error problem -> Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "atomic-contained residual await crossed CodegenReady admission"

    [<Fact; Trait("Category", "Architecture"); Trait("Category", "MIR"); Trait("Category", "Relations")>]
    member _.``materialized relation inference follows deep reverse dependencies and is bounded``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Identity[T](T value): T { return value; } export func Main(): i32 { let value = Identity[TestView](TestView { Value: 42 }); return value.Value; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable exercised = false

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            let seed =
                MirMaterialization.materializeFunctions builtins false body
                |> Helpers.get
                |> List.exactlyOne

            let parameter = seed.Parameters |> List.exactlyOne

            let typeDefinitions =
                body.Types
                @ (MirMaterialization.materializeApplications builtins false body |> Helpers.get)
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let chainLength = 4096
            let functionId index = FunctionId.create (100000 + index)

            let chain =
                List.init chainLength (fun index ->
                    let argument =
                        { Kind = MirLoadLocal parameter.LocalId
                          Type = parameter.Type }

                    let returned =
                        if index = chainLength - 1 then
                            argument
                        else
                            { Kind = MirCall(functionId (index + 1), [ argument ])
                              Type = seed.ResultType }

                    { seed with
                        FunctionId = functionId index
                        BodyId = BodyId.create (100000 + index)
                        Relations = RelationDescriptor.independent
                        Blocks =
                            [ { Id = BlockId.create 0
                                Instructions = []
                                Terminator = Some(MirReturn returned) } ] })

            let inferred =
                MirRelationInference.inferMaterializedRelations builtins typeDefinitions body chain
                |> Helpers.get

            Assert.NotEmpty(RelationDescriptor.relations inferred.Head.Relations)
            Assert.Equal(inferred.Head.Relations, inferred[inferred.Length - 1].Relations)

            let deeplyNested =
                (parameter.Type,
                 { Kind = MirLoadLocal parameter.LocalId
                   Type = parameter.Type })
                |> fun (typeId, value) ->
                    (value, [ 1..12000 ])
                    ||> List.fold (fun nested _ ->
                        { Kind = MirUnary(MirViewRead, nested)
                          Type = typeId })

            let nestedFunction =
                { seed with
                    FunctionId = functionId (chainLength + 1)
                    BodyId = BodyId.create (100000 + chainLength + 1)
                    Relations = RelationDescriptor.independent
                    Blocks =
                        [ { Id = BlockId.create 0
                            Instructions = [ MirEvaluate deeplyNested ]
                            Terminator =
                              Some(
                                  MirReturn
                                      { Kind = MirLoadLocal parameter.LocalId
                                        Type = parameter.Type }
                              ) } ] }

            MirRelationInference.inferMaterializedRelations builtins typeDefinitions body [ nestedFunction ]
            |> Helpers.get
            |> Assert.Single
            |> ignore

            let overBudget =
                List.init 16385 (fun index ->
                    { seed with
                        FunctionId = functionId index
                        BodyId = BodyId.create (100000 + index) })

            match MirRelationInference.inferMaterializedRelations builtins typeDefinitions body overBudget with
            | Error problem -> Assert.StartsWith("MIR062", problem)
            | Ok _ -> failwith "materialized relation inference exceeded its node budget"

            exercised <- true
            body)
        |> ignore

        Assert.True(exercised)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``Take closure across await cannot hide span backing``() =
        let invalid =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): usize { let values: [i32; 1] = [42]; let span = values.AsSpan(); let read: scoped func(): usize = [take span] || span.Count(); let resumed = await waiter.Wait(); resumed; return read(); } export func Main(): i32 { return 42; }"

        let failure =
            Assert.ThrowsAny<System.Exception>(fun () -> Helpers.codegenReadySource invalid |> ignore)

        Assert.Contains("SEM227", failure.Message)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``CodegenReady rejects captured closure environments outside frame-backed locals``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"
            |> Pipeline.value

        let capturedClosure =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(_, ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when not captures.IsEmpty ->
                    Some value
                | _ -> None)

        let expectAsyncRejection description rewrite =
            let forged = rewrite valid

            match Pipeline.tryAdmitUnchecked builtins forged with
            | Error problem -> Assert.Contains("MIR051", problem)
            | Ok _ -> failwith $"CodegenReady admitted captured closure environment through {description}"

        expectAsyncRejection "a nested fixed-array value" (fun body ->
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
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreLocal(
                                                        local,
                                                        { Kind = MirFixedArrayValue [ value ]
                                                          Type = value.Type }
                                                    )
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a field store" (fun body ->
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
                                                | MirStoreLocal(local,
                                                                ({ Kind = MirClosedThunk(_, captures, _, _, _) } as value)) when
                                                    not captures.IsEmpty
                                                    ->
                                                    MirStoreField(local, [], value)
                                                | instruction -> instruction) }) }) })

        expectAsyncRejection "a terminator return" (fun body ->
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if
                            function'.Execution = Suspending
                            && (function'.Blocks
                                |> List.exists (fun block ->
                                    block.Instructions
                                    |> List.exists (function
                                        | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                                            not captures.IsEmpty
                                        | _ -> false)))
                        then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Terminator = Some(MirReturn capturedClosure) }
                                        else
                                            block) }
                        else
                            function') })

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``captured closures used by immediate Direct calls remain valid in suspending bodies``() =
        Helpers.codegenReadySource
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Apply(func action(): i32): i32 { return action(); } func Run(erased Waiter waiter): i32 { let captured = 20; let before = Apply([captured] || captured); let resumed = await waiter.Wait(); return before + Apply([captured] || captured + 22) + resumed - 42; } export func Main(): i32 { return 42; }"
        |> ignore

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``aliased closure versions retain distinct frame environments``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let a = 20; let b = 22; var first: scoped func(): i32 = [a] || a; let alias: scoped func(): i32 = first; first = [b] || b; let resumed = await waiter.Wait(); resumed; return alias() + first(); } export func Main(): i32 { return 42; }"

        let plan =
            ready
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Runtime.AsyncFunctions
            |> Map.values
            |> Seq.find (fun plan ->
                plan.Fields
                |> List.exists (fun field ->
                    match field.Role with
                    | ClosureEnvironment _ -> true
                    | _ -> false))

        Assert.Equal(
            2,
            plan.Fields
            |> List.filter (fun field ->
                match field.Role with
                | ClosureEnvironment _ -> true
                | _ -> false)
            |> List.length
        )

        let function': MirFunction =
            (Pipeline.value ready).Functions
            |> List.find (fun function' -> function'.Execution = Suspending)

        let retainedConstants =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, { Kind = MirInt32Constant value }) when value = 20 || value = 22 -> Some local
                | _ -> None)
            |> Set.ofList

        let retainedLocals =
            plan.Fields
            |> List.choose (fun field ->
                match field.Role with
                | RetainedLocal local -> Some local
                | _ -> None)
            |> Set.ofList

        Assert.True(Set.isSubset retainedConstants retainedLocals)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``sequential closure versions may use distinct frame layouts``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let first = 20; let second = 22; var action: scoped func(): i32 = [first] || first; let resumed = await waiter.Wait(); let before = action() + resumed; action = [first, second] || first + second; let resumedAgain = await waiter.Wait(); return before + action() + resumedAgain; } export func Main(): i32 { return 42; }"

        let environmentSizes =
            ready
            |> Abi.plan Helpers.target
            |> Helpers.get
            |> _.Runtime.AsyncFunctions
            |> Map.values
            |> Seq.collect _.Fields
            |> Seq.choose (fun field ->
                match field.Role with
                | ClosureEnvironment _ -> Some field.Field.Size
                | _ -> None)
            |> Seq.distinct
            |> Seq.sort
            |> Seq.toList

        Assert.Equal<int list>([ 8; 16 ], environmentSizes)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      Trait("Category", "Cleanup")>]
    member _.``owned closures keep distinct completion and cancellation environments``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; type Work = scoped func take(): i32; func Consume(take Box[i32] box): i32 { return 1; } interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, in: Allocator storage): i32 fails AllocError { let firstBox = Box[i32].Create(20); let secondBox = Box[i32].Create(22); let firstValue: Work = [take firstBox] || Consume(take firstBox); use first = take firstValue; let secondValue: Work = [take secondBox] || Consume(take secondBox); use second = take secondValue; let resumed = await waiter.Wait(); resumed; panic; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let run =
            body.Functions
            |> List.find (fun function' ->
                function'.Frame |> Option.exists (fun frame -> not frame.AwaitPoints.IsEmpty))

        let point = run.Frame.Value.AwaitPoints |> List.exactlyOne

        Assert.Equal(2, point.FrameClosureStores.Length)

        let cancellationActions =
            [ point.Cancellation.Actions.Length
              point.InvokeCancellation
              |> Option.map (_.Actions.Length)
              |> Option.defaultValue 0 ]
            |> List.max

        Assert.Equal(2, cancellationActions)

    [<Fact;
      Trait("Category", "Callable");
      Trait("Category", "MIR");
      Trait("Category", "Async");
      Trait("Category", "Cleanup")>]
    member _.``repeatable retained closure generations reject before aliasing cleanup or frame reuse``() =
        let sources =
            [ "scalar",
              "module Main; type Work = scoped func take(): i32; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { var saved: Work = || 0; let discardedSaved = saved(); var current: Work = || 0; let discardedCurrent = current(); var index = 0; while index < 2 { let snapshot = index; current = [take snapshot] || snapshot; if index == 0 { saved = current; index = 1; } else { let resumed = await waiter.Wait(); resumed; return saved() + current(); } } return 0; } export func Main(): i32 { return 42; }"
              "owned",
              "module Main; type Work = scoped func take(): i32; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Consume(take Resource resource): i32 { let value = resource.Value; resource.Close(); return value; } interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { var index = 0; while index < 2 { use resource = Resource { Value: index }; let current: Work = [take resource] || Consume(take resource); if index == 0 { index = 1; } else { let resumed = await waiter.Wait(); resumed; return current(); } } return 0; } export func Main(): i32 { return 42; }" ]

        for description, source in sources do
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))

            match bound with
            | Error diagnostics ->
                Assert.Contains(
                    diagnostics,
                    fun diagnostic -> diagnostic.Id = (if description = "scalar" then "SEM320" else "SEM321")
                )
            | Ok _ -> failwith $"{description} loop admitted aliased closure environment generations"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``CodegenReady permits cyclic closure storage only after the prior generation retires``() =
        let source =
            "module Main; type Work = scoped func take(): i32; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { var index = 0; while index < 2 { let snapshot = index; let current: Work = [take snapshot] || snapshot; let resumed = await waiter.Wait(); resumed; let discarded = current(); index = index + 1; } return 42; } export func Main(): i32 { return 42; }"

        let ready = Helpers.codegenReadySource source
        let body = Pipeline.value ready

        let closureLocal =
            body.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirStoreLocal(local, { Kind = MirClosedThunk(_, captures, _, _, _) }) when not captures.IsEmpty ->
                    Some local
                | _ -> None)

        let mutable changed = false

        let retain (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, cleanup, ({ Kind = MirLoadLocal local } as loaded)) when local = closureLocal ->
                changed <- true

                { value with
                    Kind = MirTransfer(false, cleanup, loaded) }
            | MirPass(index, Take, true, cleanup, ({ Kind = MirLoadLocal local } as loaded)) when local = closureLocal ->
                changed <- true

                { value with
                    Kind = MirPass(index, Take, false, cleanup, loaded) }
            | _ -> value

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
                                                | MirEvaluate value -> MirEvaluate(retain value)
                                                | MirStoreLocal(local, value) -> MirStoreLocal(local, retain value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                                                    MirCallableInvoke(
                                                        retain callable,
                                                        arguments,
                                                        success,
                                                        failure,
                                                        panic
                                                    )
                                                | terminator -> terminator) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked forge ready with
        | Error problem ->
            Assert.True(changed)
            Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "CodegenReady admitted a retained closure generation across its backedge"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Cleanup")>]
    member _.``ownership-bearing closure environments require use on every terminal path``() =
        let suffixes =
            [ "return", "return 42;"
              "typed failure", "fail E.Bad;"
              "panic", "panic;"
              "cancellation", "let resumed = await waiter.Wait(); resumed; return 42;" ]

        for description, suffix in suffixes do
            let source =
                $"module Main; enum E {{ Bad }} type Work = scoped func take(): i32; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} interface Waiter {{ func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; }} func Run(erased Waiter waiter): i32 fails E {{ use resource = Resource {{ Value: 42 }}; let action: Work = [take resource] || Consume(take resource); {suffix} }} export func Main(): i32 {{ return 42; }}"

            let context = Helpers.semanticContext ()

            match Helpers.parse source |> Binding.bindModule context with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM321")
            | Ok _ -> failwith $"{description} abandoned an ownership-bearing closure environment"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR"); Trait("Category", "Async")>]
    member _.``async frame rejects conflicting retained closure layouts``() =
        let admitted =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter): i32 { let captured = 41; let action: scoped func(): i32 = [captured] || captured; let resumed = await waiter.Wait(); return action() + resumed; } export func Main(): i32 { return 42; }"

        let ready = Pipeline.value admitted
        let builtins = Pipeline.builtins admitted

        let run =
            ready.Functions
            |> List.find (fun function' ->
                function'.Blocks
                |> List.exists (fun block ->
                    block.Instructions
                    |> List.exists (function
                        | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) -> not captures.IsEmpty
                        | _ -> false)))

        let forged =
            { run with
                Blocks =
                    run.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.collect (function
                                    | MirStoreLocal(local,
                                                    ({ Kind = MirClosedThunk(target,
                                                                             (field, capture) :: captures,
                                                                             resultType,
                                                                             failureType,
                                                                             cleanup) } as stored)) ->
                                        let conflicting =
                                            { stored with
                                                Kind =
                                                    MirClosedThunk(
                                                        target,
                                                        (field, { capture with Type = builtins.I64 }) :: captures,
                                                        resultType,
                                                        failureType,
                                                        cleanup
                                                    ) }

                                        [ MirStoreLocal(local, stored); MirStoreLocal(local, conflicting) ]
                                    | instruction -> [ instruction ]) }) }

        let forgedReady =
            { ready with
                Functions =
                    ready.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = forged.FunctionId then
                            forged
                        else
                            function') }

        match Pipeline.tryAdmitUnchecked builtins forgedReady with
        | Error problem -> Assert.Contains("MIR051", problem)
        | Ok _ -> failwith "CodegenReady admitted conflicting retained closure layouts"

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``sealed authority authenticates exact async cancellation cleanup and reclaim plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Alternate(take Resource value) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take Box[i32] box): i32 { return 1; } func Run(erased Waiter waiter, in: Allocator storage): i32 fails AllocError { use firstResource = Resource { Value: 1 }; use secondResource = Resource { Value: 2 }; let firstBox = Box[i32].Create(20); let secondBox = Box[i32].Create(22); let resumed = await waiter.Wait(); firstResource.Close(); secondResource.Close(); return Consume(take firstBox) + Consume(take secondBox) + resumed; } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        if
                            point.Cancellation.Actions.Length >= 2
                            && point.Cancellation.Reclaims.Length >= 2
                        then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let originalCleanupTarget, cleanupType =
            plan.Actions
            |> List.pick (function
                | MirStaticCleanup(_, typeId, cleanup) -> Some(cleanup, typeId)
                | _ -> None)

        let alternateCleanupTarget =
            body.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && (function'.Parameters |> List.map _.Mode) = [ Take ]
                && (function'.Parameters |> List.map _.Type) = [ cleanupType ]
                && function'.ResultType = (Pipeline.builtins ready).Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewrite }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation |> Option.map rewrite
                                                            )
                                                        | instruction -> instruction) }) }) }

        let exactRejection description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} cancellation forgery"

        exactRejection "omitted cleanup" (fun current ->
            { current with
                Origins = []
                Actions = [] })

        exactRejection "extra cleanup" (fun current ->
            let _, action = current.Origins.Head

            let extraId =
                current.Origins
                |> List.choose (function
                    | MirRegisteredCleanup cleanupId, _ -> Some(CleanupId.value cleanupId)
                    | _ -> None)
                |> List.append [ 0 ]
                |> List.max
                |> fun value -> MirRegisteredCleanup(CleanupId.create (value + 1000000))

            { current with
                Origins = current.Origins @ [ extraId, action ]
                Actions = current.Actions @ [ action ] })

        exactRejection "reordered cleanup" (fun current ->
            { current with
                Origins = List.rev current.Origins
                Actions = List.rev current.Actions })

        exactRejection "same-signature cleanup target substitution" (fun current ->
            let replace =
                function
                | MirStaticCleanup(local, typeId, cleanup) when cleanup = originalCleanupTarget ->
                    MirStaticCleanup(local, typeId, alternateCleanupTarget)
                | action -> action

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (cleanupId, action) -> cleanupId, replace action)
                Actions = current.Actions |> List.map replace })

        exactRejection "omitted storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = []
                Reclaims = [] })

        exactRejection "extra storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = current.ReclaimOrigins @ [ current.ReclaimOrigins.Head ]
                Reclaims = current.Reclaims @ [ current.Reclaims.Head ] })

        exactRejection "reordered storage reclaim" (fun current ->
            { current with
                ReclaimOrigins = List.rev current.ReclaimOrigins
                Reclaims = List.rev current.Reclaims })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates distinct same-type ownership sites``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } interface Waiter { func Wait(self, take Resource first, take Resource second): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Resource first, take Resource second): i32 { return await waiter.Wait(take first, take second); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, plan =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        let canonical =
                            point.Cancellation.Origins
                            |> List.choose (function
                                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                                | _ -> None)

                        if canonical.Length = 2 then
                            Some(function'.FunctionId, point.Cancellation)
                        else
                            None)))

        let forge rewrite =
            fun (current: UncheckedMir) ->
                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewrite point.Cancellation }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewrite cancellation,
                                                                invokeCancellation
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted {description} canonical rollback forgery"

        let canonical =
            plan.Origins
            |> List.choose (function
                | MirCanonicalLocalCleanup(local, typeId), action -> Some(local, typeId, action)
                | _ -> None)

        Assert.Equal(2, canonical.Length)
        Assert.Equal(2, canonical |> List.map (fun (local, _, _) -> local) |> Set.ofList |> Set.count)

        let rollbackType = canonical.Head |> fun (_, typeId, _) -> typeId

        let expectedRollbackOrder =
            body.Functions
            |> List.find (fun function' -> function'.FunctionId = target)
            |> _.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Take && parameter.Type = rollbackType then
                    Some parameter.LocalId
                else
                    None)
            |> List.rev

        Assert.Equal<LocalId list>(expectedRollbackOrder, canonical |> List.map (fun (local, _, _) -> local))

        reject "wrong ownership site" (fun current ->
            let local, typeId, _ = canonical.Head

            let replacement =
                MirCanonicalLocalCleanup(LocalId.create (LocalId.value local + 1000000), typeId)

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup(actual, _) when actual = local -> replacement, action
                        | _ -> origin, action) })

        reject "duplicated same-type ownership site" (fun current ->
            let firstOrigin, _ =
                current.Origins
                |> List.find (
                    fst
                    >> function
                        | MirCanonicalLocalCleanup _ -> true
                        | _ -> false
                )

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ -> firstOrigin, action
                        | _ -> origin, action) })

        reject "swapped ownership-site actions" (fun current ->
            let canonicalActions =
                current.Origins
                |> List.choose (function
                    | MirCanonicalLocalCleanup _, action -> Some action
                    | _ -> None)
                |> List.rev

            let mutable index = 0

            { current with
                Origins =
                    current.Origins
                    |> List.map (fun (origin, action) ->
                        match origin with
                        | MirCanonicalLocalCleanup _ ->
                            let replacement = canonicalActions[index]
                            index <- index + 1
                            origin, replacement
                        | _ -> origin, action) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified ownership place``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } struct Holder { Resource Value; } interface Waiter { func Wait(self, take Resource value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let target, place =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Origins
                        |> List.tryPick (function
                            | MirCanonicalPlaceCleanup place, MirStaticPlaceCleanup(actionPlace, _) when
                                place = actionPlace
                                ->
                                Some(function'.FunctionId, place)
                            | _ -> None))))

        Assert.Single(place.FieldPath) |> ignore

        let forge rewrite =
            fun (current: UncheckedMir) ->
                let rewritePlan (plan: MirCancellationPlan) =
                    { plan with
                        Origins =
                            plan.Origins
                            |> List.map (fun (origin, action) ->
                                match origin, action with
                                | MirCanonicalPlaceCleanup actual, MirStaticPlaceCleanup(actionPlace, cleanup) when
                                    actual = place && actionPlace = place
                                    ->
                                    let replacement = rewrite place
                                    MirCanonicalPlaceCleanup replacement, MirStaticPlaceCleanup(replacement, cleanup)
                                | _ -> origin, action)
                        Actions =
                            plan.Actions
                            |> List.map (function
                                | MirStaticPlaceCleanup(actual, cleanup) when actual = place ->
                                    MirStaticPlaceCleanup(rewrite place, cleanup)
                                | action -> action) }

                { current with
                    Functions =
                        current.Functions
                        |> List.map (fun function' ->
                            if function'.FunctionId <> target then
                                function'
                            else
                                { function' with
                                    Frame =
                                        function'.Frame
                                        |> Option.map (fun frame ->
                                            { AwaitPoints =
                                                frame.AwaitPoints
                                                |> List.map (fun point ->
                                                    { point with
                                                        Cancellation = rewritePlan point.Cancellation
                                                        InvokeCancellation =
                                                            point.InvokeCancellation |> Option.map rewritePlan }) })
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirSuspendPoint(point,
                                                                          invoke,
                                                                          live,
                                                                          pending,
                                                                          cancellation,
                                                                          invokeCancellation) ->
                                                            MirSuspendPoint(
                                                                point,
                                                                invoke,
                                                                live,
                                                                pending,
                                                                rewritePlan cancellation,
                                                                invokeCancellation |> Option.map rewritePlan
                                                            )
                                                        | instruction -> instruction) }) }) }

        let reject description rewrite =
            match Pipeline.tryAdmitCodegenReadyUnchecked (forge rewrite) ready with
            | Error problem -> Assert.Contains("MIR063", problem)
            | Ok _ -> failwith $"sealed authority admitted a forged rollback {description}"

        reject "field path" (fun current ->
            let owner, field = current.FieldPath.Head

            { current with
                FieldPath = [ owner, FieldId.create (FieldId.value field + 1000000) ] })

        reject "field type" (fun current ->
            { current with
                Type = TypeId.create (TypeId.value current.Type + 1000000) })

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``async precommit rollback authenticates a field-qualified storage reclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; struct Holder { List[i32] Value; } interface Waiter { func Wait(self, take List[i32] value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.Value); } export func Main(): i32 { return 42; }"

        let body = Pipeline.value ready

        let reclaim =
            body.Functions
            |> List.pick (fun function' ->
                function'.Frame
                |> Option.bind (fun frame ->
                    frame.AwaitPoints
                    |> List.tryPick (fun point ->
                        point.Cancellation.Reclaims
                        |> List.tryFind (fun place -> not place.FieldPath.IsEmpty))))

        Assert.Single(reclaim.FieldPath) |> ignore

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Async"); Trait("Category", "Cleanup")>]
    member _.``partial move with an owned sibling is rejected before rollback planning``() =
        let context = Helpers.semanticContext ()

        let result =
            Helpers.parse
                "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } struct Holder { Resource First; Resource Second; } interface Waiter { func Wait(self, take Resource value): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Run(erased Waiter waiter, take Holder holder): i32 { return await waiter.Wait(take holder.First); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context

        match result with
        | Error diagnostics ->
            Assert.True(
                diagnostics
                |> List.exists (fun diagnostic ->
                    diagnostic.Id = "SEM124"
                    && diagnostic.Message = "field transfer requires consuming its single-field owner")
            )
        | Ok _ -> failwith "partial move with an owned sibling reached rollback planning"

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
                "module Main; func Identity(i32 value): i32 { return value; } export func Main(): i32 { return Identity(42); }"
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
                                                | MirStoreLocal(local, value) ->
                                                    MirStoreLocal(local, forgeValue value)
                                                | instruction -> instruction)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(forgeValue value)
                                                | terminator -> terminator) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged retirement and mutable authority``() =
        let builtins = Helpers.semanticContext () |> Helpers.builtins

        let moved =
            Helpers.codegenReadySource
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { let value = 42; let consumed = Consume(take value); return consumed; }"
            |> Pipeline.value

        let retiredLocal =
            moved.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirEvaluate { Kind = MirCall(_,
                                               [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }
                | MirStoreLocal(_,
                                { Kind = MirCall(_,
                                                 [ { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) } ]) }) ->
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins useAfterTake |> Result.isError)

        let changed =
            Helpers.codegenReadySource
                "module Main; func Edit(change i32 value): i32 { return value; } export func Main(): i32 { var value = 42; return Edit(change value); }"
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins immutableChange |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR authenticates complete product retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @move_only struct Pair[T] { T Left; T Right; } func Add(i32 left, i32 right): i32 { return left + right; } func Consume(take Pair[i32] pair): i32 { return match pair { Pair { Left: left, Right: right } => Add(left, right), }; } export func Main(): i32 { return Consume(take Pair[i32] { Left: 20, Right: 22 }); }"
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
                      | MirStoreLocal(_, value) -> value
                      | _ -> failwith "expected field move"

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | MirStoreLocal(local, _) -> MirStoreLocal(local, duplicate)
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
            |> Helpers.get
            |> Pipeline.value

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
                "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Inner { Token Value; } struct Outer { Inner Nested; i32 Count; } func DrainToken(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func DrainInner(take Inner inner): i32 [noalloc, no_panic, no_trap] { return match inner { Inner { Value: token } => DrainToken(take token), }; } func Consume(take Outer outer): i32 { return match outer { Outer { Nested: Inner { Value: token }, Count: count } => DrainToken(take token) + count, }; } export func Main(): i32 { return Consume(take Outer { Nested: Inner { Value: Token { Value: 20 } }, Count: 22 }); }"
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
    member _.``MIR authenticates complete sum retirement until CodegenReady``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.parse
                "module Main; @must_drop struct Token { i32 Value; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } union Packet { Pair(i32, Token), Other(i32, Token) } func Drain(take Token token): i32 [noalloc, no_panic, no_trap] { let value = token.Value; token.Close(); return value; } func Add(i32 left, i32 right): i32 { return left + right; } func Touch(change Packet packet) [noalloc, no_panic, no_trap] { return; } func Make(): Packet { return Packet.Pair(20, Token { Value: 22 }); } func Consume(take Packet packet): i32 { return match packet { .Pair(left, right) => Add(left, Drain(take right)), .Other(left, right) => Add(left, Drain(take right)), }; } export func Main(): i32 { return Consume(take Make()); }"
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
                                            | MirStoreLocal(_, value) -> hasCasePayload value
                                            | _ -> false)
                                        ->
                                        changed <- true

                                        { block with
                                            Instructions = change body block.Instructions index }
                                    | _ -> block) })

            Assert.True(changed)
            { body with Functions = functions }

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
                      | MirStoreLocal(_, value) -> value
                      | _ -> failwith "expected case payload move"

                  instructions
                  |> List.mapi (fun current instruction ->
                      if current = index - 3 then
                          match instruction with
                          | MirStoreLocal(local, _) -> MirStoreLocal(local, duplicate)
                          | _ -> failwith "expected case payload move"
                      else
                          instruction)
              fun _ instructions index ->
                  instructions
                  |> List.updateAt
                      (index - 1)
                      (match instructions[index - 1] with
                       | MirStoreLocal(local,
                                       { Kind = MirCasePayload(receiver, caseId, fieldId)
                                         Type = typeId }) ->
                           MirStoreLocal(
                               local,
                               { Kind = MirCasePayload(receiver, CaseId.create (CaseId.value caseId + 1000000), fieldId)
                                 Type = typeId }
                           )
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
                | MirStoreLocal(local, value) when value.Type = definition.TypeId -> Some local
                | _ -> None)
            |> List.head

        let forgedPayload =
            { Kind =
                MirCasePayload(
                    { Kind = MirLoadLocal subjectLocal
                      Type = definition.TypeId },
                    case.CaseId,
                    field.FieldId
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingFailureTarget |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins sharedOutcomeTarget |> Result.isError)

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
    member _.``MIR verifier authenticates nominal Result try edges``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadyKernelFixture
                "module Main; union E { Bad } union Result[T,E] { Ok(T), Err(E) } func F(): Result[i32,E] { return Result[i32,E].Ok(42); } func G(): i32 fails E { return try F(); } export func Main(): i32 { return G() catch { .Bad => 0, }; }"
            |> Pipeline.value

        let forged =
            { valid with
                TypeApplications =
                    valid.TypeApplications
                    |> List.map (fun application ->
                        match application.FieldIds with
                        | (source, _) :: rest ->
                            { application with
                                FieldIds = (source, FieldId.create 999) :: rest }
                        | [] -> application) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins duplicateParameters |> Result.isError)

        let application = valid.TypeApplications |> List.head

        let builtinApplication =
            { valid with
                TypeApplications =
                    { application with
                        TypeId = builtins.Bool
                        Arguments = builtins.Bool :: application.Arguments.Tail
                        Concrete = false }
                    :: valid.TypeApplications }

        Assert.True(Pipeline.tryAdmitUnchecked builtins builtinApplication |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingEdge |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins swallowed |> Result.isError)

        let nestedCall =
            Helpers.codegenReadySource
                "module Main; func F(i32 value): i32 { panic; } export func Main(): i32 { return F(42); }"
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins nestedForgery |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins forgedEdge |> Result.isError)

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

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
                "module Main; func Consume(take i32 value): i32 { return value; } export func Main(): i32 { var output = 0; let source = 1; defer { output = source; } return output; }"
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins phaseEscape |> Result.isError)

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
                    | MirStoreLocal(_, { Kind = MirInt32Constant candidate }) -> candidate = value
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
            "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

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

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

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
        Assert.True(Pipeline.tryAdmitUnchecked builtins doubleReclaim |> Result.isError)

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
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields = []
              Cases = [] }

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
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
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
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields =
                [ { FieldId = FieldId.create 999
                    Name = "Value"
                    Type = boxType } ]
              Cases = [] }

        let forgedMirScalar: MirTypeDefinition =
            { TypeId = builtins.I32
              Name = "ForgedI32"
              Kind = MirStruct
              Representation = None
              MoveOnlyRoot = false
              MustDropRoot = false
              NoSendRoot = false
              NoSuspendRoot = false
              Fields = []
              Cases = [] }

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
                |> Result.isError,
                $"forged builtin {identity} reached verified MIR"
            )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { ready with
                    Types = ready.Types @ [ forgedMirScalar ] }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { ready with
                    Types = ready.Types @ [ holder ] }
            |> Result.isError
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
                                                | MirStoreLocal(source, value) when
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
                "module Main; interface Owner { func Observe(Self value, take Box[i32] box): i32; } export func Main(): i32 { return 42; }"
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

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked forgeAuthority authorityGeneric
            |> Result.isError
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
                                                | MirStoreLocal(_, ({ Kind = MirInvokeSuccess _ } as value)) when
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
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Make(in: Allocator storage): Box[i32] fails AllocError { let box = Box[i32].Create(42); return box; } func Run(in: Allocator storage): i32 fails AllocError { let box = Make(); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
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
                                                | MirStoreLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) when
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
                                                    @ [ MirStorageReclaim(local, returningBoxType) ]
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
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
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
                                                | MirStoreLocal(local, value) -> MirStoreLocal(local, unretire value)
                                                | MirEvaluate value -> MirEvaluate(unretire value)
                                                | other -> other)
                                        Terminator =
                                            block.Terminator
                                            |> Option.map (function
                                                | MirReturn value -> MirReturn(unretire value)
                                                | MirInvokeNoPanic(target, arguments, success) ->
                                                    MirInvokeNoPanic(target, arguments |> List.map unretire, success)
                                                | other -> other) }) }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins forged |> Result.isError)

    [<Fact; Trait("Category", "MIR")>]
    member _.``Trap never runs StorageReclaim``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Stop(take Box[i32] box): i32 { trap; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Stop(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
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
                "module Main; func MaybePanic(): i32 { if false { panic; } return 0; } func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); let ignored = MaybePanic(); return Consume(take box) + ignored; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins badTarget |> Result.isError)
        Assert.True(Pipeline.tryAdmitUnchecked builtins valid |> Result.isError)

        let missingTerminator =
            { valid with
                Functions =
                    [ { function' with
                          Blocks = [ { block with Terminator = None } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins missingTerminator |> Result.isError)

        let invalidResult =
            { valid with
                Functions =
                    [ { function' with
                          ResultType = TypeId.create 0 } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidResult |> Result.isError)

        let invalidMainParameter =
            { valid with
                Functions =
                    [ { function' with
                          Parameters =
                              [ { LocalId = LocalId.create 999
                                  Role = Ordinary
                                  Mode = Look
                                  Type = builtins.Allocator } ] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidMainParameter |> Result.isError)

        let allocatorReady =
            Helpers.codegenReadySource "module Main; export func Main(in: Allocator storage): i32 { return 42; }"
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

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorLocal |> Result.isError)

        let transportedAllocatorReady =
            Helpers.codegenReadySource
                "module Main; func Inspect(in: Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Inspect(in: storage); }"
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

        let invalidAllocatorParameter =
            replaceInspect
                { inspectFunction with
                    Parameters =
                        inspectFunction.Parameters
                        |> List.map (fun parameter -> { parameter with Role = Ordinary }) }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorParameter |> Result.isError)

        let invalidAllocatorFailure =
            replaceInspect
                { inspectFunction with
                    FailureType = Some builtins.Allocator }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidAllocatorFailure |> Result.isError)

        let recursiveTypeId = TypeId.create 999

        let invalidRecursive =
            { valid with
                Types =
                    [ { TypeId = recursiveTypeId
                        Name = "Recursive"
                        Kind = MirStruct
                        Representation = None
                        MoveOnlyRoot = false
                        MustDropRoot = false
                        NoSendRoot = false
                        NoSuspendRoot = false
                        Fields =
                          [ { FieldId = FieldId.create 999
                              Name = "Self"
                              Type = recursiveTypeId } ]
                        Cases = [] } ] }

        Assert.True(Pipeline.tryAdmitUnchecked builtins invalidRecursive |> Result.isError)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "BorrowCore")>]
    member _.``HIR rejects forged overlapping indexed Change operands``() =
        let bound =
            Helpers.bind
                "module Main; func Set(change i32 left, change i32 right) { left = right; } export func Main(): i32 { var values = [0, 42]; Set(change values[0], change values[1]); return values[0]; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forge (value: HirExpression) =
            match value.Kind with
            | HirCall(target,
                      failureType,
                      failure,
                      [ ({ Kind = HirPass(_, Change, _, _, firstOperand) } as first)
                        ({ Kind = HirPass(index, Change, copy, cleanup, _) } as second) ]) ->
                changed <- true

                { value with
                    Kind =
                        HirCall(
                            target,
                            failureType,
                            failure,
                            [ first
                              { second with
                                  Kind = HirPass(index, Change, copy, cleanup, firstOperand) } ]
                        ) }
            | _ -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(value, origin) ->
                                        HirExpressionStatement(forge value, origin)
                                    | statement -> statement) }) }

        Assert.True(changed, "the authentic two-argument Change call must be mutated")

        match Hir.verify builtins forged with
        | Error message -> Assert.Contains("HIR027", message)
        | Ok _ -> failwith "forged indexed Change aliases crossed opaque HIR admission"
