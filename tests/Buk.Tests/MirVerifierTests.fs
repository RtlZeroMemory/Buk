namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

type MirTests() =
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
                        if function'.FunctionId <> moved.MainFunctionId then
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
            |> List.find (fun function' -> function'.FunctionId = valid.MainFunctionId)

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
                        if function'.FunctionId <> valid.MainFunctionId then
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
                        if function'.FunctionId <> valid.MainFunctionId then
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
                        if function'.FunctionId <> valid.MainFunctionId then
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
        | Error message -> Assert.Equal("MIR035 invalid invoke failure edge value", message)
        | Ok _ -> failwith $"forged failure value crossed success edge to bb{BlockId.value failure}"

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier authenticates nominal Result try edges``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let valid =
            Helpers.codegenReadySource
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
            |> List.find (fun function' -> function'.FunctionId = panicking.MainFunctionId)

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
                        if function'.FunctionId <> nestedCall.MainFunctionId then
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
            |> List.find (fun function' -> function'.FunctionId <> nonPanicking.MainFunctionId)

        let forgedEdge =
            { nonPanicking with
                Functions =
                    nonPanicking.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> nonPanicking.MainFunctionId then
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
                                                        MirDeferredThunk(body.MainFunctionId, captures)
                                                    )
                                                | instruction -> instruction) }) }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgedCall generic |> Result.isError)

        let unreachable (body: UncheckedMir) =
            let function' =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId)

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
                |> List.find (fun function' -> function'.FunctionId <> body.MainFunctionId)

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId <> body.MainFunctionId then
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
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; func Consume(take Box[i32] box): i32 { return 42; } func Run(in: Allocator storage): i32 fails AllocError { let box = Box[i32].Create(42); return Consume(take box); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"
            |> Pipeline.value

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

    [<Fact; Trait("Category", "MIR")>]
    member _.``MIR verifier rejects forged Box aliases and composites``() =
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
        | Error message -> Assert.Contains("MIR045", message)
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
            |> List.find (fun candidate -> candidate.FunctionId <> transportedAllocatorReady.MainFunctionId)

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
