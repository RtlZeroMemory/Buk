// What this file is:
// BoundFlow owns source-independent bound-body dependency, local and flow facts.
// What it does:
// Collects local occurrences, retained-owner candidates, captured failures, storage exits and divergence,
// plus application dependencies for generated bodies and cleanup consumers. Owns the
// receiver-change classification of bound expressions (changedReceiver, over
// BoundOperation's operator classes) that closure capture inference reads, and the one
// place-root spine (placeRoot). MIR's access inference reads the same classification of
// MIR operators (MirOperation).
// Why and how:
// One structural child view (expressionChildren) serves every demand collector:
// calls, interface calls, drain targets and application locals add their own
// form-specific facts and recurse through it. The local-use and failure-capture
// walks keep their own selective cases. Application dependencies include closed
// thunk targets; the later execution summary walk has different semantics and is
// not substituted for these collectors. No body state, source lookup or
// declaration callback participates in these walks.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax

module internal BoundFlow =
    // The place an expression changes where it evaluates: the receiver of a mutating
    // operator, or the source of an exclusive borrow it creates. The operators are
    // classified once, exhaustively, by BoundOperation (unaryChangesReceiver,
    // binaryReceiverChange); `exclusiveView` says whether a span narrowing produces a
    // mutable span. Closure capture inference reads it.
    let changedReceiver (exclusiveView: TypeId -> bool) (expression: BoundExpression) =
        match expression.Kind with
        | BoundUnary(operation, receiver) when BoundOperation.unaryChangesReceiver operation -> Some receiver
        | BoundBinary(receiver, operation, _) when
            match BoundOperation.binaryReceiverChange operation with
            | ReceiverChange.Changed -> true
            | ReceiverChange.ChangedWhenExclusive -> exclusiveView expression.Type
            | ReceiverChange.Unchanged -> false
            ->
            Some receiver
        | BoundListReserve(receiver, _, _)
        | BoundListAdd(_, receiver, _, _, _, _, _)
        | BoundSmallListSet(receiver, _, _, _, _, _, _)
        | BoundMutableSpanGetDisjointMutChecked(receiver, _, _, _, _, _) -> Some receiver
        | _ -> None

    // The local at the root of a field or fixed-array element place, or None when
    // the place is not rooted at a local. Binder assignment admission and capture
    // inference share this one definition of a place spine.
    let rec placeRoot (place: BoundExpression) =
        match place.Kind with
        | BoundLocal local -> Some local
        | BoundField(owner, _) -> placeRoot owner
        | BoundBinary(owner, BoundFixedArrayIndex, _) -> placeRoot owner
        | _ -> None

    // Whether a field or element place passes through a fixed-array element index.
    let rec throughIndex (place: BoundExpression) =
        match place.Kind with
        | BoundField(owner, _) -> throughIndex owner
        | BoundBinary(_, BoundFixedArrayIndex, _) -> true
        | _ -> false

    // The structural child view of a bound expression: immediate operands in
    // source/operation order, without interpreting calls, ownership or effects.
    // Collectors that must see every nested expression recurse through it, so a
    // new expression form cannot silently hide its operands from them.
    let expressionChildren (expression: BoundExpression) =
        match expression.Kind with
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundFixedArrayRepeat(value, _)
        | BoundField(value, _)
        | BoundIs(value, _, _, _, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAwait(_, value) -> [ value ]
        | BoundCall(_, _, _, values)
        | BoundStructuredCallbackScope(_, values)
        | BoundBoxCreate(_, _, values)
        | BoundInterfaceCall(_, _, _, _, _, values, _)
        | BoundAtomicOperation(_, _, values)
        | BoundIntegerNamed(_, values)
        | BoundFixedArray values
        | BoundSumCase(_, _, values) -> values
        | BoundCallableCall(callable, _, _, values) -> callable :: values
        | BoundMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) -> [ left; right ]
        | BoundClosedThunk(_, fields, _, _)
        | BoundProduct(_, fields) -> fields |> List.map snd
        | BoundListReserve(left, right, _)
        | BoundBinary(left, _, right) -> [ left; right ]
        | BoundListAdd(_, first, second, _, _, _, _) -> [ first; second ]
        | BoundSmallListSet(first, second, third, _, _, _, _) -> [ first; second; third ]
        | BoundMatch(subject, _, arms, _) ->
            subject
            :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
        | BoundCatch(value, _, handler, _) -> [ value; handler ]
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> []

    // Structural statement roots for type demands. Expression children remain
    // owned by expressionChildren, including closure and nested control operands.
    let rec statementExpressions statement =
        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _)
        | BoundUse(_, _, _, value, _) -> [ value ]
        | BoundFieldAssignment(target, value, _) -> [ target; value ]
        | BoundIf(condition, yes, no, _) ->
            condition
            :: (List.collect statementExpressions yes @ List.collect statementExpressions no)
        | BoundWhile(condition, body, _) -> condition :: List.collect statementExpressions body
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> List.collect statementExpressions body
        | BoundBreak _
        | BoundContinue _
        | BoundDefer _ -> []

    let failureDisposition (expression: BoundExpression) =
        match expression.Kind with
        | BoundCall(_, _, failure, _)
        | BoundCallableCall(_, _, failure, _)
        | BoundInterfaceCall(_, _, _, _, failure, _, _) -> failure
        | BoundBoxCreate(_, failure, _)
        | BoundListReserve(_, _, failure)
        | BoundListAdd(_, _, _, _, _, _, failure)
        | BoundSmallListSet(_, _, _, _, _, _, failure)
        | BoundMutableSpanGetDisjointMutChecked(_, _, _, _, _, failure)
        | BoundFail(_, _, _, failure)
        | BoundTryResult(_, _, _, _, _, _, _, failure) -> Some failure
        | _ -> None

    let conversionTargets expression =
        match failureDisposition expression with
        | Some(BoundPropagate conversion) -> BoundFailureConversion.targets conversion
        | _ -> []

    // Demand collectors: each form contributes its own targets and every
    // operand is reached through expressionChildren, so a call nested under a
    // callable call, a list operation or a box creation is demanded as well.
    let rec expressionCalls (expression: BoundExpression) =
        let own =
            match expression.Kind with
            | BoundCall(target, _, _, _)
            | BoundClosedThunk(target, _, _, _) -> [ target ]
            | _ -> []

        own
        @ conversionTargets expression
        @ (expressionChildren expression |> List.collect expressionCalls)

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
        let own =
            match expression.Kind with
            | BoundInterfaceMethodAddress(subject, interfaceId, slot, interfaceArguments)
            | BoundInterfaceCall(subject, interfaceId, slot, _, _, _, interfaceArguments) ->
                [ subject, interfaceId, interfaceArguments, slot ]
            | _ -> []

        own @ (expressionChildren expression |> List.collect expressionInterfaceCalls)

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

    let executionDependencies (function': BoundFunction) =
        let rec expressions value =
            value :: (expressionChildren value |> List.collect expressions)

        let values =
            function'.Body.Statements
            |> List.collect statementExpressions
            |> List.collect expressions

        let calls =
            values
            |> List.choose (fun value ->
                match value.Kind with
                | BoundCall(target, _, _, _) -> Some(ExecutionCall.Ordinary target)
                | BoundInterfaceCall(subject, interfaceId, slot, _, _, _, arguments) ->
                    Some(ExecutionCall.Interface(subject, interfaceId, arguments, slot))
                | _ -> None)

        let hostEntry = function'.ConcurrencyPrimitive = Some RuntimeHostEntry

        { Calls = if hostEntry then [] else calls |> List.distinct
          Demands =
            (function'.Body.Statements
             |> List.collect statementCalls
             |> List.map ExecutionCall.Ordinary)
            @ (function'.Body.Statements
               |> List.collect statementInterfaceCalls
               |> List.map ExecutionCall.Interface)
            |> List.distinct
          CallableTypes =
            if hostEntry then
                []
            else
                values
                |> List.choose (fun value ->
                    match value.Kind with
                    | BoundCallableCall(callable, _, _, _) -> Some callable.Type
                    | _ -> None)
                |> List.distinct
          Types = values |> List.map _.Type |> List.distinct
          Intrinsic =
            if hostEntry then
                Direct
            else
                function'.CompilerPrimitive
                |> Option.map CompilerPrimitive.execution
                |> Option.defaultValue Direct
          EntersRuntimeHost = hostEntry }

    let rec expressionDrainTargets (expression: BoundExpression) =
        match expression.Kind with
        | BoundBinary(left, BoundSmallListDrain, { Kind = BoundCall(target, _, _, captures) }) ->
            target :: expressionDrainTargets left
            @ (captures |> List.collect expressionDrainTargets)
        | _ -> expressionChildren expression |> List.collect expressionDrainTargets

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
        // A primitive operation that may panic or trap is an exit (the canonical table, BA4).
        | kind when
            BoundOperation.expressionEffect kind
            |> Option.exists (fun effect -> PrimitiveEffect.mayPanic effect || PrimitiveEffect.mayTrap effect)
            ->
            true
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
        | BoundBinding(local, _, _) -> [ local ]
        | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
        | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
        | _ -> []

    // Every local an application body must rename: the locals each form defines
    // (pattern, subject, result, error and scratch locals) plus every local it
    // reads, through every operand. Operands, including argument passes and
    // transfers, are reached through expressionChildren, so a control region in
    // an argument (catch, attempt, match) keeps its locals in the application.
    let rec applicationExpressionLocals (expression: BoundExpression) =
        let nested () =
            expressionChildren expression |> List.collect applicationExpressionLocals

        match expression.Kind with
        | BoundLocal local
        | BoundScratchAllocator(local, _) -> [ local ]
        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
            subjectLocal :: resultLocal :: applicationExpressionLocals subject
            @ (arms
               |> List.collect (fun arm ->
                   patternLocals arm.Pattern
                   @ (arm.Condition
                      |> Option.map applicationExpressionLocals
                      |> Option.defaultValue [])
                   @ applicationExpressionLocals arm.Value))
        | BoundIs(_, subjectLocal, pattern, resultLocal, _) ->
            subjectLocal :: resultLocal :: patternLocals pattern @ nested ()
        | BoundFail(local, _, _, _) -> local :: nested ()
        | BoundCatch(_, errorLocal, _, resultLocal) -> errorLocal :: resultLocal :: nested ()
        | BoundAttempt(_, _, _, resultLocal, errorLocal) -> resultLocal :: errorLocal :: nested ()
        | BoundTryResult(_, _, _, _, _, resultLocal, _, _) -> resultLocal :: nested ()
        | _ -> nested ()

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

    // A branch that leaves through `continue` reaches the current loop's backedge, and one
    // that leaves through `break` continues the function after the loop; only a branch
    // without either leaves the function (return, failure, panic). Continues and breaks of
    // nested loops stay inside those loops.
    let rec staysInCurrentLoop statement =
        match statement with
        | BoundContinue _
        | BoundBreak _ -> true
        | BoundIf(_, whenTrue, whenFalse, _) ->
            List.exists staysInCurrentLoop whenTrue
            || List.exists staysInCurrentLoop whenFalse
        | BoundBlock(statements, _) -> List.exists staysInCurrentLoop statements
        | BoundWhile _
        | BoundLoop _
        | BoundAwaitFor _ -> false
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

    // Enumerate result owners lazily so the driver stops at the first retained
    // MustDrop local. Match subjects/guards are observations, not returned owners;
    // Copy components, consuming transfers and creating operations do not retain one.
    let rec retainedOwnerLocals isCopy (expression: BoundExpression) : seq<LocalId> =
        let retained (value: BoundExpression) =
            if isCopy value.Type then
                Seq.empty
            else
                retainedOwnerLocals isCopy value

        seq {
            match expression.Kind with
            | BoundLocal localId -> yield localId
            | BoundTransfer(true, _, _)
            | BoundPass(_, Take, true, _, _)
            | BoundUnary(BoundListIntoIter, { Kind = BoundTransfer(true, _, _) })
            | BoundUnary(BoundSmallListIntoIter, { Kind = BoundTransfer(true, _, _) })
            | BoundUnary(BoundBoxIntoInner, { Kind = BoundTransfer(true, _, _) })
            | BoundUnary(BoundOwnedArrayFromList, { Kind = BoundPass(_, Take, true, _, _) })
            | BoundBinary({ Kind = BoundTransfer(true, _, _) }, BoundFixedArrayIntoIter, _) -> ()
            | BoundUnary(operation, _) when BoundOperation.unaryEffect operation = PrimitiveEffect.ClaimCount -> ()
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
            | BoundAwait(_, value) -> yield! retained value
            | BoundCall _
            | BoundBoxCreate _
            | BoundSmallListSet _
            | BoundInterfaceCall _ -> ()
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> yield! values |> Seq.collect retained
            | BoundClosedThunk(_, captures, _, _) -> yield! captures |> Seq.collect (snd >> retained)
            | BoundListReserve(left, right, _)
            | BoundBinary(left, _, right)
            | BoundCatch(left, _, right, _) ->
                yield! retained left
                yield! retained right
            | BoundListAdd(_, receiver, value, _, _, _, _) ->
                yield! retained receiver
                yield! retained value
            | BoundProduct(_, fields) -> yield! fields |> Seq.collect (snd >> retained)
            | BoundFixedArrayRepeat(value, _) -> yield! retained value
            | BoundMatch(_, _, arms, _) ->
                for arm in arms do
                    yield! retained arm.Value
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
