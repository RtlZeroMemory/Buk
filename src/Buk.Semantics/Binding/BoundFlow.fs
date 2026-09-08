// What this file is:
// BoundFlow owns source-independent bound-body application dependency collectors.
// What it does:
// Collects direct calls, interface calls, deferred targets and drain targets for
// the existing generated-application/body closure and cleanup consumers.
// Why and how:
// Each walk retains its own admitted expression cases and traversal order. These
// are application dependencies, including closed thunk targets; the later execution
// summary walk has different semantics and is not substituted for these collectors.
// No body state, source lookup or declaration callback participates in these walks.
namespace Buk.Semantics

module internal BoundFlow =
    let rec expressionCalls (expression: BoundExpression) =
        match expression.Kind with
        | BoundCall(target, _, _, arguments) -> target :: (arguments |> List.collect expressionCalls)
        | BoundClosedThunk(target, captures, _, _) -> target :: (captures |> List.collect (snd >> expressionCalls))
        | BoundInterfaceCall(_, _, _, _, _, arguments, _)
        | BoundAtomicOperation(_, _, arguments)
        | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionCalls
        | BoundTransfer(_, _, operand)
        | BoundOpaquePack(_, operand)
        | BoundErasedPack(_, _, operand)
        | BoundPass(_, _, _, _, operand)
        | BoundUnary(_, operand)
        | BoundField(operand, _) -> expressionCalls operand
        | BoundBinary(left, _, right) -> expressionCalls left @ expressionCalls right
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
        | BoundFixedArray values -> values |> List.collect expressionCalls
        | BoundFixedArrayRepeat(value, _) -> expressionCalls value
        | BoundMatch(subject, _, arms, _) ->
            expressionCalls subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition |> Option.map expressionCalls |> Option.defaultValue [])
                   @ expressionCalls arm.Value))
        | BoundIs(subject, _, _, _) -> expressionCalls subject
        | BoundFail(_, value, _, BoundPropagate BoundFailureIdentity)
        | BoundFail(_, value, _, BoundCapture) -> expressionCalls value
        | BoundFail(_, value, _, BoundPropagate(BoundFailureFrom conversion)) -> conversion :: expressionCalls value
        | BoundCatch(value, _, handler, _) -> expressionCalls value @ expressionCalls handler
        | BoundAttempt(value, _, _, _, _) -> expressionCalls value
        | BoundAwait(_, value) -> expressionCalls value
        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate BoundFailureIdentity)
        | BoundTryResult(value, _, _, _, _, _, _, BoundCapture) -> expressionCalls value
        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate(BoundFailureFrom conversion)) ->
            conversion :: expressionCalls value
        | _ -> []

    let rec statementCalls statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _) -> expressionCalls value
        | BoundFieldAssignment(target, value, _) -> expressionCalls target @ expressionCalls value
        | BoundIf(condition, yes, no, _) ->
            expressionCalls condition
            @ (yes |> List.collect statementCalls)
            @ (no |> List.collect statementCalls)
        | BoundWhile(condition, body, _) -> expressionCalls condition @ (body |> List.collect statementCalls)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.collect statementCalls
        | BoundDefer(_, target, _, _) -> [ target ]
        | BoundUse(_, _, target, value, _) ->
            (target |> CleanupTarget.functionId |> Option.toList) @ expressionCalls value
        | _ -> []

    let rec expressionInterfaceCalls (expression: BoundExpression) =
        let many values =
            values |> List.collect expressionInterfaceCalls

        match expression.Kind with
        | BoundInterfaceCall(subject, interfaceId, slot, _, _, arguments, interfaceArguments) ->
            (subject, interfaceId, interfaceArguments, slot) :: many arguments
        | BoundCall(_, _, _, arguments)
        | BoundAtomicOperation(_, _, arguments)
        | BoundBoxCreate(_, _, arguments)
        | BoundSumCase(_, _, arguments) -> many arguments
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _) -> expressionInterfaceCalls value
        | BoundAwait(_, value) -> expressionInterfaceCalls value
        | BoundBinary(left, _, right) -> many [ left; right ]
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionInterfaceCalls)
        | BoundFixedArray values -> many values
        | BoundFixedArrayRepeat(value, _) -> expressionInterfaceCalls value
        | BoundMatch(subject, _, arms, _) ->
            expressionInterfaceCalls subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition |> Option.map expressionInterfaceCalls |> Option.defaultValue [])
                   @ expressionInterfaceCalls arm.Value))
        | BoundCatch(value, _, handler, _) -> expressionInterfaceCalls value @ expressionInterfaceCalls handler
        | _ -> []

    let rec statementInterfaceCalls statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _) -> expressionInterfaceCalls value
        | BoundFieldAssignment(target, value, _) -> expressionInterfaceCalls target @ expressionInterfaceCalls value
        | BoundIf(condition, yes, no, _) ->
            expressionInterfaceCalls condition
            @ (yes |> List.collect statementInterfaceCalls)
            @ (no |> List.collect statementInterfaceCalls)
        | BoundWhile(condition, body, _) ->
            expressionInterfaceCalls condition
            @ (body |> List.collect statementInterfaceCalls)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.collect statementInterfaceCalls
        | BoundUse(_, _, _, value, _) -> expressionInterfaceCalls value
        | _ -> []

    let rec statementDeferredTargets statement =
        match statement with
        | BoundDefer(_, target, _, _) -> [ target ]
        | BoundIf(_, yes, no, _) ->
            (yes |> List.collect statementDeferredTargets)
            @ (no |> List.collect statementDeferredTargets)
        | BoundWhile(_, body, _)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.collect statementDeferredTargets
        | _ -> []

    let rec expressionDrainTargets (expression: BoundExpression) =
        let many values =
            values |> List.collect expressionDrainTargets

        match expression.Kind with
        | BoundBinary(left, BoundSmallListDrain, { Kind = BoundCall(target, _, _, captures) }) ->
            target :: expressionDrainTargets left @ many captures
        | BoundCall(_, _, _, values)
        | BoundAtomicOperation(_, _, values)
        | BoundBoxCreate(_, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundSumCase(_, _, values) -> many values
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _) -> expressionDrainTargets value
        | BoundAwait(_, value) -> expressionDrainTargets value
        | BoundBinary(left, _, right) -> expressionDrainTargets left @ expressionDrainTargets right
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionDrainTargets)
        | BoundFixedArray values -> many values
        | BoundFixedArrayRepeat(value, _) -> expressionDrainTargets value
        | BoundMatch(subject, _, arms, _) ->
            expressionDrainTargets subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition |> Option.map expressionDrainTargets |> Option.defaultValue [])
                   @ expressionDrainTargets arm.Value))
        | BoundCatch(value, _, handler, _) -> expressionDrainTargets value @ expressionDrainTargets handler
        | _ -> []

    let rec statementDrainTargets statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _) -> expressionDrainTargets value
        | BoundFieldAssignment(target, value, _) -> expressionDrainTargets target @ expressionDrainTargets value
        | BoundIf(condition, yes, no, _) ->
            expressionDrainTargets condition
            @ (yes |> List.collect statementDrainTargets)
            @ (no |> List.collect statementDrainTargets)
        | BoundWhile(condition, body, _) ->
            expressionDrainTargets condition @ (body |> List.collect statementDrainTargets)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.collect statementDrainTargets
        | BoundUse(_, _, _, value, _) -> expressionDrainTargets value
        | _ -> []
