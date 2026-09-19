// What this file is:
// BoundFlow owns source-independent bound-body dependency, local and flow facts.
// What it does:
// Collects local occurrences, retained-owner candidates, captured failures, storage exits and divergence,
// plus application dependencies for generated bodies and cleanup consumers.
// Why and how:
// Each walk retains its own admitted expression cases and traversal order.
// Application dependencies include closed thunk targets; the later execution
// summary walk has different semantics and is not substituted for these collectors.
// No body state, source lookup or declaration callback participates in these walks.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

module internal BoundFlow =
    let rec expressionCalls (expression: BoundExpression) =
        match expression.Kind with
        | BoundCall(target, _, _, arguments) -> target :: (arguments |> List.collect expressionCalls)
        | BoundClosedThunk(target, captures, _, _) -> target :: (captures |> List.collect (snd >> expressionCalls))
        | BoundInterfaceCall(_, _, _, _, _, arguments, _)
        | BoundAtomicOperation(_, _, arguments)
        | BoundIntegerNamed(_, arguments)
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
        | BoundIs(subject, _, _, _, _) -> expressionCalls subject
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

    // Calls and selected method addresses demand the same concrete conformance
    // applications; an address changes invocation, not its generic dependency.
    let rec expressionInterfaceCalls (expression: BoundExpression) =
        let many values =
            values |> List.collect expressionInterfaceCalls

        match expression.Kind with
        | BoundInterfaceMethodAddress(subject, interfaceId, slot, interfaceArguments) ->
            [ subject, interfaceId, interfaceArguments, slot ]
        | BoundInterfaceCall(subject, interfaceId, slot, _, _, arguments, interfaceArguments) ->
            (subject, interfaceId, interfaceArguments, slot) :: many arguments
        | BoundCall(_, _, _, arguments)
        | BoundStructuredCallbackScope(_, arguments)
        | BoundAtomicOperation(_, _, arguments)
        | BoundIntegerNamed(_, arguments)
        | BoundBoxCreate(_, _, arguments)
        | BoundSumCase(_, _, arguments) -> many arguments
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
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
        | BoundIntegerNamed(_, values)
        | BoundBoxCreate(_, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundSumCase(_, _, values) -> many values
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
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

    // Preserve local occurrence order and duplicates, including selective catch,
    // attempt and match traversal. The driver combines this fact with armed state.
    let rec expressionLocals (expression: BoundExpression) =
        let many values = values |> List.collect expressionLocals

        match expression.Kind with
        | BoundLocal local -> [ local ]
        | BoundCall(_, _, _, values)
        | BoundBoxCreate(_, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundSumCase(_, _, values) -> many values
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
        | BoundAwait(_, value) -> expressionLocals value
        | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
        | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
            expressionLocals left @ expressionLocals right
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
        | BoundFixedArray values -> values |> List.collect expressionLocals
        | BoundFixedArrayRepeat(value, _) -> expressionLocals value
        | BoundMatch(subject, _, arms, _) ->
            expressionLocals subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                   @ expressionLocals arm.Value))
        | BoundFail(_, value, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAttempt(value, _, _, _, _) -> expressionLocals value
        | BoundCatch(value, _, handler, _) -> expressionLocals value @ expressionLocals handler
        | _ -> []


    // Capture observes the handler of catch and stops at attempt; ordinary child
    // traversal would count failures already handled by those boundaries.
    let rec capturedFailures allocErrorType (expression: BoundExpression) =
        let many values =
            values |> List.collect (capturedFailures allocErrorType)

        match expression.Kind with
        | BoundCall(_, Some failureType, Some BoundCapture, arguments) -> failureType :: many arguments
        | BoundInterfaceCall(_, _, _, Some failureType, Some BoundCapture, arguments, _) ->
            failureType :: many arguments
        | BoundCallableCall(callable, Some failureType, Some BoundCapture, arguments) ->
            failureType :: many (callable :: arguments)
        | BoundBoxCreate(_, BoundCapture, arguments) -> allocErrorType :: many arguments
        | BoundListReserve(receiver, additional, BoundCapture) -> allocErrorType :: many [ receiver; additional ]
        | BoundListAdd(_, receiver, value, rejectedType, _, _, BoundCapture) -> rejectedType :: many [ receiver; value ]
        | BoundSmallListSet(receiver, index, value, rejectedType, _, _, BoundCapture) ->
            rejectedType :: many [ receiver; index; value ]
        | BoundMutableSpanGetDisjointMutChecked(left, right, failureType, _, _, BoundCapture) ->
            failureType :: many [ left; right ]
        | BoundFail(_, value, failureType, BoundCapture) -> failureType :: (capturedFailures allocErrorType) value
        | BoundTryResult(value, _, _, _, _, _, failureType, BoundCapture) ->
            failureType :: (capturedFailures allocErrorType) value
        | BoundCall(_, _, _, arguments)
        | BoundBoxCreate(_, _, arguments)
        | BoundInterfaceCall(_, _, _, _, _, arguments, _)
        | BoundSumCase(_, _, arguments) -> many arguments
        | BoundCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
        | BoundListReserve(receiver, additional, _) -> many [ receiver; additional ]
        | BoundListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
        | BoundSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
        | BoundTransfer(_, _, operand)
        | BoundOpaquePack(_, operand)
        | BoundErasedPack(_, _, operand)
        | BoundPass(_, _, _, _, operand)
        | BoundUnary(_, operand)
        | BoundField(operand, _)
        | BoundIs(operand, _, _, _, _)
        | BoundAwait(_, operand) -> (capturedFailures allocErrorType) operand
        | BoundBinary(left, _, right) ->
            (capturedFailures allocErrorType) left @ (capturedFailures allocErrorType) right
        | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
            (capturedFailures allocErrorType) left @ (capturedFailures allocErrorType) right
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> (capturedFailures allocErrorType))
        | BoundFixedArray values -> many values
        | BoundFixedArrayRepeat(value, _) -> (capturedFailures allocErrorType) value
        | BoundMatch(subject, _, arms, _) ->
            (capturedFailures allocErrorType) subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition
                    |> Option.map (capturedFailures allocErrorType)
                    |> Option.defaultValue [])
                   @ (capturedFailures allocErrorType) arm.Value))
        | BoundCatch(_, _, handler, _) -> (capturedFailures allocErrorType) handler
        | BoundAttempt _ -> []
        | _ -> []

    let capturedFailure allocErrorType expression =
        match (capturedFailures allocErrorType) expression |> List.distinct with
        | [ failureType ] -> Some failureType
        | _ -> None


    // This conservative storage-exit fact is deliberately different from certain
    // divergence. Keep its admitted operation cases and short-circuit order.
    let rec mayExitBeforeStorage (expression: BoundExpression) =
        let any values =
            values |> List.exists mayExitBeforeStorage

        match expression.Kind with
        | BoundPanic
        | BoundTrap
        | BoundFail _
        | BoundCall _
        | BoundCallableCall _
        | BoundBoxCreate _
        | BoundInterfaceCall _ -> true
        | BoundBinary(_,
                      (BoundAdd | BoundSubtract | BoundMultiply | BoundDivide | BoundRemainder | BoundShiftLeft | BoundShiftRight | BoundListAddReserved | BoundSpanPrefix | BoundSpanSuffix | BoundSpanSlice | BoundMutableSpanSlice | BoundMutableSpanSplitAt | BoundMutableSpanGetDisjointMut | BoundFixedArrayIndex | BoundRangeIterStepBy),
                      _) -> true
        | BoundUnary(BoundNegate, _) -> true
        | BoundTransfer(_, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
        | BoundAwait(_, value) -> mayExitBeforeStorage value
        | BoundBinary(left, _, right) -> mayExitBeforeStorage left || mayExitBeforeStorage right
        | BoundProduct(_, fields) -> fields |> List.exists (snd >> mayExitBeforeStorage)
        | BoundFixedArray values -> any values
        | BoundFixedArrayRepeat(value, _) -> mayExitBeforeStorage value
        | BoundSumCase(_, _, values) -> any values
        | BoundMatch _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _ -> true
        | _ -> false


    // Certain divergence preserves short-circuit booleans and selective handling
    // of match/catch/attempt. Conditions ask whether the requested Boolean can return.
    let rec expressionDivergesWithFacts isNever (expression: BoundExpression) =
        if isNever expression.Type then
            true
        else
            match expression.Kind with
            | BoundFail _
            | BoundPanic
            | BoundTrap -> true
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _, _)
            | BoundAwait(_, operand) -> expressionDivergesWithFacts isNever operand
            | BoundBinary(left, (BoundAnd | BoundOr), _) -> expressionDivergesWithFacts isNever left
            | BoundBinary(left, _, right) ->
                expressionDivergesWithFacts isNever left
                || expressionDivergesWithFacts isNever right
            | BoundCall(_, _, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments, _)
            | BoundSumCase(_, _, arguments) -> arguments |> List.exists (expressionDivergesWithFacts isNever)
            | BoundCallableCall(callable, _, _, arguments) ->
                expressionDivergesWithFacts isNever callable
                || (arguments |> List.exists (expressionDivergesWithFacts isNever))
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> expressionDivergesWithFacts isNever)
            | BoundFixedArray values -> values |> List.exists (expressionDivergesWithFacts isNever)
            | BoundFixedArrayRepeat(value, _) -> expressionDivergesWithFacts isNever value
            | BoundMatch(subject, _, arms, _) ->
                expressionDivergesWithFacts isNever subject
                || (arms |> List.forall (fun arm -> expressionDivergesWithFacts isNever arm.Value))
            | BoundCatch(value, _, handler, _) ->
                expressionDivergesWithFacts isNever value
                && expressionDivergesWithFacts isNever handler
            | BoundAttempt _
            | BoundTryResult _ -> false
            | _ -> false

    let expressionDiverges expression =
        expressionDivergesWithFacts (fun _ -> false) expression

    let rec conditionCanReturnWithFacts isNever expected (value: BoundExpression) =
        match value.Kind with
        | BoundBooleanConstant actual -> actual = expected
        | BoundUnary(BoundNot, operand) -> conditionCanReturnWithFacts isNever (not expected) operand
        | BoundBinary(left, BoundAnd, right) ->
            if expected then
                conditionCanReturnWithFacts isNever true left
                && conditionCanReturnWithFacts isNever true right
            else
                conditionCanReturnWithFacts isNever false left
                || (conditionCanReturnWithFacts isNever true left
                    && conditionCanReturnWithFacts isNever false right)
        | BoundBinary(left, BoundOr, right) ->
            if expected then
                conditionCanReturnWithFacts isNever true left
                || (conditionCanReturnWithFacts isNever false left
                    && conditionCanReturnWithFacts isNever true right)
            else
                conditionCanReturnWithFacts isNever false left
                && conditionCanReturnWithFacts isNever false right
        | _ -> not (expressionDivergesWithFacts isNever value)

    let conditionCanReturn expected value =
        conditionCanReturnWithFacts (fun _ -> false) expected value

    // Completed patterns expose the same ordered locals to body ownership and
    // application remapping; share this leaf without merging expression walks.
    // Application remapping includes selected synthesized/pattern/result locals.
    // It is not the body's local-use walk above: retain each original case and
    // occurrence order. The facade distincts the result and allocates new IDs.
    let rec patternLocals (pattern: BoundPattern) =
        match pattern with
        | BoundBinding(local, _) -> [ local ]
        | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
        | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
        | _ -> []

    let rec applicationExpressionLocals (expression: BoundExpression) =
        match expression.Kind with
        | BoundLocal local -> [ local ]
        | BoundCall(_, _, _, arguments)
        | BoundInterfaceCall(_, _, _, _, _, arguments, _)
        | BoundAtomicOperation(_, _, arguments)
        | BoundIntegerNamed(_, arguments)
        | BoundSumCase(_, _, arguments) -> arguments |> List.collect applicationExpressionLocals
        | BoundUnary(_, operand)
        | BoundField(operand, _) -> applicationExpressionLocals operand
        | BoundBinary(left, _, right) -> applicationExpressionLocals left @ applicationExpressionLocals right
        | BoundProduct(_, fields) -> fields |> List.collect (snd >> applicationExpressionLocals)
        | BoundFixedArray values -> values |> List.collect applicationExpressionLocals
        | BoundFixedArrayRepeat(value, _) -> applicationExpressionLocals value
        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
            subjectLocal :: resultLocal :: applicationExpressionLocals subject
            @ (arms
               |> List.collect (fun arm ->
                   patternLocals arm.Pattern
                   @ (arm.Condition
                      |> Option.map applicationExpressionLocals
                      |> Option.defaultValue [])
                   @ applicationExpressionLocals arm.Value))
        | BoundIs(subject, subjectLocal, pattern, resultLocal, _) ->
            subjectLocal :: resultLocal :: patternLocals pattern
            @ applicationExpressionLocals subject
        | BoundFail(local, value, _, _) -> local :: applicationExpressionLocals value
        | BoundCatch(value, errorLocal, handler, resultLocal) ->
            errorLocal :: resultLocal :: applicationExpressionLocals value
            @ applicationExpressionLocals handler
        | BoundAttempt(value, _, _, resultLocal, errorLocal) ->
            resultLocal :: errorLocal :: applicationExpressionLocals value
        | BoundTryResult(value, _, _, _, _, resultLocal, _, _) -> resultLocal :: applicationExpressionLocals value
        | BoundAwait(_, value) -> applicationExpressionLocals value
        | _ -> []

    let rec applicationStatementLocals (statement: BoundStatement) =
        match statement with
        | BoundLocalDeclaration(local, _, value, _)
        | BoundAssignment(local, value, _) -> local :: applicationExpressionLocals value
        | BoundUse(_, local, _, value, _) -> local :: applicationExpressionLocals value
        | BoundExpressionStatement(value, _) -> applicationExpressionLocals value
        | BoundFieldAssignment(target, value, _) ->
            applicationExpressionLocals target @ applicationExpressionLocals value
        | BoundReturn(local, value, _) -> local :: applicationExpressionLocals value
        | BoundIf(condition, yes, no, _) ->
            applicationExpressionLocals condition
            @ (yes |> List.collect applicationStatementLocals)
            @ (no |> List.collect applicationStatementLocals)
        | BoundWhile(condition, body, _) ->
            applicationExpressionLocals condition
            @ (body |> List.collect applicationStatementLocals)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.collect applicationStatementLocals
        | BoundDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
        | _ -> []

    // Expand only the local/Pass/Transfer evidence road. Each argument starts
    // with its own cycle guard; unrelated bound nodes remain opaque.
    let expandNoopEvidence localEvidence values =
        let rec expand visiting (value: BoundExpression) =
            match value.Kind with
            | BoundLocal local when not (Set.contains local visiting) ->
                localEvidence
                |> Map.tryFind local
                |> Option.map (expand (Set.add local visiting))
                |> Option.defaultValue value
            | BoundPass(index, mode, retires, cleanup, nested) ->
                { value with
                    Kind = BoundPass(index, mode, retires, cleanup, expand visiting nested) }
            | BoundTransfer(retires, cleanup, nested) ->
                { value with
                    Kind = BoundTransfer(retires, cleanup, expand visiting nested) }
            | _ -> value

        values |> List.map (expand Set.empty)

    // Breaks in nested loops do not make the current loop escapable. Sequence
    // divergence retains syntactic traversal, including unreachable suffixes.
    let rec private containsBreakForCurrentLoop statement =
        match statement with
        | BoundBreak _ -> true
        | BoundIf(_, whenTrue, whenFalse, _) ->
            List.exists containsBreakForCurrentLoop whenTrue
            || List.exists containsBreakForCurrentLoop whenFalse
        | BoundBlock(statements, _) -> List.exists containsBreakForCurrentLoop statements
        | BoundWhile _
        | BoundLoop _ -> false
        | _ -> false

    let rec statementDivergesWithFacts isNever statement =
        match statement with
        | BoundReturn _ -> true
        | BoundBreak _
        | BoundContinue _ -> true
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _) -> expressionDivergesWithFacts isNever value
        | BoundFieldAssignment(target, value, _) ->
            expressionDivergesWithFacts isNever target
            || expressionDivergesWithFacts isNever value
        | BoundIf(_, whenTrue, whenFalse, _) ->
            sequenceDivergesWithFacts isNever whenTrue
            && sequenceDivergesWithFacts isNever whenFalse
        | BoundWhile({ Kind = BoundBooleanConstant true }, body, _)
        | BoundLoop(body, _) when not (List.exists containsBreakForCurrentLoop body) -> true
        | BoundDefer _ -> false
        | BoundBlock(statements, _) -> sequenceDivergesWithFacts isNever statements
        | _ -> false

    and sequenceDivergesWithFacts isNever statements =
        statements |> List.exists (statementDivergesWithFacts isNever)

    let statementDiverges statement =
        statementDivergesWithFacts (fun _ -> false) statement

    let sequenceDiverges statements =
        sequenceDivergesWithFacts (fun _ -> false) statements

    // Enumerate lazily so the driver stops at the first retained MustDrop local.
    // Consuming transfers and selected call/storage operations do not retain one.
    let rec retainedOwnerLocals (expression: BoundExpression) : seq<LocalId> =
        seq {
            match expression.Kind with
            | BoundLocal localId -> yield localId
            | BoundTransfer(true, _, _)
            | BoundPass(_, Take, true, _, _) -> ()
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAwait(_, value) -> yield! retainedOwnerLocals value
            | BoundCall _
            | BoundBoxCreate _
            | BoundSmallListSet _
            | BoundInterfaceCall _ -> ()
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> yield! values |> Seq.collect retainedOwnerLocals
            | BoundClosedThunk(_, captures, _, _) -> yield! captures |> Seq.collect (snd >> retainedOwnerLocals)
            | BoundListReserve(left, right, _)
            | BoundBinary(left, _, right)
            | BoundCatch(left, _, right, _) ->
                yield! retainedOwnerLocals left
                yield! retainedOwnerLocals right
            | BoundListAdd(_, receiver, value, _, _, _, _) ->
                yield! retainedOwnerLocals receiver
                yield! retainedOwnerLocals value
            | BoundProduct(_, fields) -> yield! fields |> Seq.collect (snd >> retainedOwnerLocals)
            | BoundFixedArrayRepeat(value, _) -> yield! retainedOwnerLocals value
            | BoundMatch(subject, _, arms, _) ->
                yield! retainedOwnerLocals subject

                for arm in arms do
                    for condition in arm.Condition |> Option.toList do
                        yield! retainedOwnerLocals condition

                    yield! retainedOwnerLocals arm.Value
            | _ -> ()
        }

    type TransferRequirement =
        | AlwaysTransfers
        | RequiresMustDrop of TypeId
        | RequiresOwnedStorage of TypeId

    // Enumerate the original transfer walk lazily: the driver's first successful
    // ownership query stops traversal before later declaration demands. A call's
    // result obligation precedes its operands, and match conditions precede values.
    // This is deliberately distinct from retained-owner and storage-exit walks.
    let rec transferRequirements (expression: BoundExpression) : seq<TransferRequirement> =
        seq {
            match expression.Kind with
            | BoundTransfer _
            | BoundPass(_, Take, true, _, _) -> yield AlwaysTransfers
            | _ ->
                match expression.Kind with
                | BoundPass(_, Take, false, _, value) -> yield RequiresMustDrop value.Type
                | BoundCall _
                | BoundCallableCall _
                | BoundProduct _
                | BoundFixedArray _
                | BoundFixedArrayRepeat _
                | BoundSumCase _
                | BoundBoxCreate _
                | BoundInterfaceCall _ -> yield RequiresOwnedStorage expression.Type
                | _ -> ()

                match expression.Kind with
                | BoundOpaquePack(_, value)
                | BoundErasedPack(_, _, value)
                | BoundPass(_, _, _, _, value)
                | BoundUnary(_, value)
                | BoundField(value, _)
                | BoundIs(value, _, _, _, _)
                | BoundAwait(_, value)
                | BoundFixedArrayRepeat(value, _)
                | BoundFail(_, value, _, _)
                | BoundAttempt(value, _, _, _, _)
                | BoundTryResult(value, _, _, _, _, _, _, _) -> yield! transferRequirements value
                | BoundCall(_, _, _, values)
                | BoundBoxCreate(_, _, values)
                | BoundInterfaceCall(_, _, _, _, _, values, _)
                | BoundSumCase(_, _, values)
                | BoundFixedArray values -> yield! values |> Seq.collect transferRequirements
                | BoundCallableCall(callable, _, _, values) ->
                    yield! transferRequirements callable
                    yield! values |> Seq.collect transferRequirements
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) ->
                    yield! transferRequirements left
                    yield! transferRequirements right
                | BoundProduct(_, fields) -> yield! fields |> Seq.collect (snd >> transferRequirements)
                | BoundMatch(subject, _, arms, _) ->
                    yield! transferRequirements subject

                    for arm in arms do
                        match arm.Condition with
                        | Some condition -> yield! transferRequirements condition
                        | None -> ()

                        yield! transferRequirements arm.Value
                | _ -> ()
        }

    // Only value-producing closure paths participate here. Match subjects and
    // conditions deliberately do not, and a closed thunk ends traversal rather
    // than visiting its captures. Laziness keeps later Noop demands unobserved
    // once the body driver finds the first ownership-bearing environment.
    let rec owningClosureCandidates (expression: BoundExpression) : seq<BoundExpression> =
        seq {
            match expression.Kind with
            | BoundClosedThunk(_, captures, _, _) ->
                if not captures.IsEmpty then
                    yield expression
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAwait(_, value) -> yield! owningClosureCandidates value
            | BoundCatch(body, _, handler, _) ->
                yield! owningClosureCandidates body
                yield! owningClosureCandidates handler
            | BoundMatch(_, _, arms, _) -> yield! arms |> Seq.collect (_.Value >> owningClosureCandidates)
            | _ -> ()
        }
