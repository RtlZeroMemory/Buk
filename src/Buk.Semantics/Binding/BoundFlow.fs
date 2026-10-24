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

    // The local at the root of a field or fixed-array element place, with the origin of the
    // expression that names it, or None when the place is not rooted at a local. Binder
    // assignment admission and capture inference share this one definition of a place spine;
    // the origin lets a capture diagnostic name the binding (DIAG-003 item 16).
    let rec placeRootNamed (place: BoundExpression) =
        match place.Kind with
        | BoundLocal local -> Some(local, place.Origin)
        | BoundField(owner, _) -> placeRootNamed owner
        | BoundBinary(owner, BoundFixedArrayIndex, _) -> placeRootNamed owner
        | _ -> None

    // The local at the root of a field or fixed-array element place (placeRootNamed).
    let placeRoot place = placeRootNamed place |> Option.map fst

    // Whether a field or element place passes through a fixed-array element index.
    let rec throughIndex (place: BoundExpression) =
        match place.Kind with
        | BoundField(owner, _) -> throughIndex owner
        | BoundBinary(_, BoundFixedArrayIndex, _) -> true
        | _ -> false

    // A projected token of a newly produced product has no stored holder to
    // retire. Lowering decomposes that owner through its exact-cover pattern;
    // semantic cleanup obligations still require their explicit disposition.
    let freshProjection isWriteToken isMustDrop (expression: BoundExpression) =
        let rec root (value: BoundExpression) selected =
            match value.Kind with
            | BoundPass(_, _, _, _, nested)
            | BoundTransfer(false, None, nested) -> root nested selected
            | BoundField(receiver, _) -> root receiver true
            | BoundCall _
            | BoundCallableCall _
            | BoundInterfaceCall _
            | BoundProduct _
            | BoundSumCase _
            | BoundFixedArray _
            | BoundUnary(BoundBoxIntoInner, _)
            | BoundUnary(BoundOwnedArrayFromList, _) -> selected && not (isMustDrop value.Type)
            | _ -> false

        isWriteToken expression.Type && root expression false

    let statementExpressions = BoundParts.statementExpressions
    let expressionChildren = BoundParts.expressionChildren
    let statementParts = BoundParts.statementParts
    let expressionParts = BoundParts.expressionParts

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
        // Every other form carries no failure disposition of its own; handlers (catch,
        // attempt) and wrappers hold their operands' dispositions on those operands (BA3).
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundFloatConstant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundClosedThunk _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundIntegerNamed _
        | BoundFloatOperation _
        | BoundField _
        | BoundSumCase _
        | BoundMatch _
        | BoundBlockValue _
        | BoundIs _
        | BoundCatch _
        | BoundAttempt _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> None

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
        @ (expressionParts expression |> List.collect partCalls)

    // Each statement contributes its own cleanup targets; its operands and nested
    // statements are reached once through statementParts.
    and statementCalls statement =
        let own =
            match statement with
            | BoundDefer(_, target, _, _) -> [ target ]
            | BoundUse(_, _, target, _, _) -> target |> CleanupTarget.functionId |> Option.toList
            | _ -> []

        own @ (statementParts statement |> List.collect partCalls)

    and private partCalls part =
        match part with
        | BoundPart.Expression expression -> expressionCalls expression
        | BoundPart.Statement statement -> statementCalls statement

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

    // Defers anywhere in a statement, including inside value blocks of its operands.
    let rec statementDeferredTargets statement =
        let own =
            match statement with
            | BoundDefer(_, target, _, _) -> [ target ]
            | _ -> []

        own @ (statementParts statement |> List.collect partDeferredTargets)

    and private partDeferredTargets part =
        match part with
        | BoundPart.Expression expression -> expressionParts expression |> List.collect partDeferredTargets
        | BoundPart.Statement statement -> statementDeferredTargets statement

    // Each non-wildcard node of a pattern as its subject type and path
    // (ExecutionBodyDependencies.PatternProjections).
    let patternProjectionPaths subjectType pattern =
        let rec paths reversedSteps pattern =
            let here = [ subjectType, List.rev reversedSteps ]

            match pattern with
            | BoundWildcard -> []
            | BoundBinding _
            | BoundScalarPattern _
            | BoundBooleanPattern _ -> here
            | BoundCasePattern(_, caseId, payload) ->
                here
                @ (payload
                   |> List.indexed
                   |> List.collect (fun (index, child) ->
                       paths (ExecutionPatternStep.CasePayload(caseId, index) :: reversedSteps) child))
            | BoundProductPattern(_, fields) ->
                here
                @ (fields
                   |> List.collect (fun (fieldId, child) ->
                       paths (ExecutionPatternStep.ProductField fieldId :: reversedSteps) child))
            | BoundAlternativePattern members -> members |> List.collect (paths reversedSteps)

        paths [] pattern

    let executionDependencies (function': BoundFunction) =
        let rec expressions value =
            value :: (expressionChildren value |> List.collect expressions)

        let values =
            function'.Body.Statements
            |> List.collect statementExpressions
            |> List.collect expressions

        // The execution sites among the visited values: a direct or interface call, a
        // callable call (its type), or the pattern projections of an `is` or `match`. Every
        // other form is no site of its own; `expressions` already visits its operands (BA3).
        let site (value: BoundExpression) =
            match value.Kind with
            | BoundCall(target, _, _, _) -> Some(ExecutionCall.Ordinary target), None, []
            | BoundInterfaceCall(subject, interfaceId, slot, _, _, _, arguments) ->
                Some(ExecutionCall.Interface(subject, interfaceId, arguments, slot)), None, []
            | BoundCallableCall(callable, _, _, _) -> None, Some callable.Type, []
            | BoundIs(subject, _, pattern, _, _) -> None, None, patternProjectionPaths subject.Type pattern
            | BoundMatch(subject, _, arms, _) ->
                None,
                None,
                arms
                |> List.collect (fun arm -> patternProjectionPaths subject.Type arm.Pattern)
            | BoundConstantParameter _
            | BoundAssociatedConstant _
            | BoundInt32Constant _
            | BoundFloatConstant _
            | BoundInt64Constant _
            | BoundUnsignedConstant _
            | BoundStringConstant _
            | BoundBooleanConstant _
            | BoundUnitConstant
            | BoundLocal _
            | BoundFunctionAddress _
            | BoundInterfaceMethodAddress _
            | BoundTransfer _
            | BoundPass _
            | BoundClosedThunk _
            | BoundBoxCreate _
            | BoundListReserve _
            | BoundListAdd _
            | BoundSmallListSet _
            | BoundOpaquePack _
            | BoundErasedPack _
            | BoundUnary _
            | BoundBinary _
            | BoundAtomicOperation _
            | BoundStructuredCallbackScope _
            | BoundMutableSpanGetDisjointMutChecked _
            | BoundProduct _
            | BoundFixedArray _
            | BoundFixedArrayRepeat _
            | BoundIntegerNamed _
            | BoundFloatOperation _
            | BoundField _
            | BoundSumCase _
            | BoundBlockValue _
            | BoundFail _
            | BoundCatch _
            | BoundAttempt _
            | BoundTryResult _
            | BoundAwait _
            | BoundScratchAllocator _
            | BoundPanic
            | BoundTrap -> None, None, []

        let sites = values |> List.map site
        let calls = sites |> List.choose (fun (call, _, _) -> call)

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
                sites |> List.choose (fun (_, callable, _) -> callable) |> List.distinct
          Types = values |> List.map _.Type |> List.distinct
          PatternProjections = sites |> List.collect (fun (_, _, projections) -> projections) |> List.distinct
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
        | BoundBlockValue(statements, tail) ->
            (statements |> List.collect statementExpressions |> many)
            @ expressionLocals tail
        | _ -> []


    // Capture observes the handler of catch and stops at attempt; ordinary child
    // traversal would count failures already handled by those boundaries.
    let rec capturedFailures allocErrorType (expression: BoundExpression) =
        let many values =
            values |> List.collect (capturedFailures allocErrorType)

        match expression.Kind with
        | BoundBlockValue(statements, tail) -> many (List.collect statementExpressions statements @ [ tail ])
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
    let rec mayExitBeforeStorage arrayLength (expression: BoundExpression) =
        let any values =
            values |> List.exists (mayExitBeforeStorage arrayLength)

        match expression.Kind with
        | BoundBlockValue _ -> true
        | BoundPanic
        | BoundTrap
        | BoundFail _
        | BoundCall _
        | BoundCallableCall _
        | BoundBoxCreate _
        | BoundInterfaceCall _ -> true
        // A primitive operation that may panic or trap is an exit (the canonical table, BA4).
        | kind when
            BoundOperation.expressionEffect arrayLength kind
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
        | BoundAwait(_, value) -> mayExitBeforeStorage arrayLength value
        | BoundBinary(left, _, right) -> mayExitBeforeStorage arrayLength left || mayExitBeforeStorage arrayLength right
        | BoundProduct(_, fields) -> fields |> List.exists (snd >> mayExitBeforeStorage arrayLength)
        | BoundFixedArray values -> any values
        | BoundFixedArrayRepeat(value, _) -> mayExitBeforeStorage arrayLength value
        | BoundSumCase(_, _, values) -> any values
        | BoundMatch _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _ -> true
        | _ -> false


    // Exits of the current loop. A nested loop owns the exits of its body, but a while
    // condition runs as part of the enclosing iteration, so exits there belong to the
    // current loop (SE-W1 rejects them in source; forged or relaxed input stays sound).
    let rec private containsBreakForCurrentLoop statement =
        match statement with
        | BoundBreak _ -> true
        | BoundContinue _
        | BoundDefer _ -> false
        | BoundWhile(condition, _, _) -> expressionContainsBreak condition
        | BoundLoop _
        | BoundAwaitFor _ -> false
        | BoundIf _
        | BoundBlock _
        | BoundLocalDeclaration _
        | BoundAssignment _
        | BoundExpressionStatement _
        | BoundReturn _
        | BoundUse _
        | BoundFieldAssignment _ -> BoundParts.statementParts statement |> List.exists partContainsBreak

    and private expressionContainsBreak expression =
        BoundParts.expressionParts expression |> List.exists partContainsBreak

    and private partContainsBreak part =
        match part with
        | BoundPart.Statement statement -> containsBreakForCurrentLoop statement
        | BoundPart.Expression operand -> expressionContainsBreak operand

    // A branch that leaves through `continue` reaches the current loop's backedge, and one
    // that leaves through `break` continues the function after the loop; only a branch
    // without either leaves the function (return, failure, panic). Continues and breaks of
    // nested loop bodies stay inside those loops; a while condition belongs to this loop.
    let rec staysInCurrentLoop statement =
        match statement with
        | BoundContinue _
        | BoundBreak _ -> true
        | BoundDefer _ -> false
        | BoundWhile(condition, _, _) -> expressionStaysInCurrentLoop condition
        | BoundLoop _
        | BoundAwaitFor _ -> false
        | BoundIf _
        | BoundBlock _
        | BoundLocalDeclaration _
        | BoundAssignment _
        | BoundExpressionStatement _
        | BoundReturn _
        | BoundUse _
        | BoundFieldAssignment _ -> BoundParts.statementParts statement |> List.exists partStaysInCurrentLoop

    and private expressionStaysInCurrentLoop expression =
        BoundParts.expressionParts expression |> List.exists partStaysInCurrentLoop

    and private partStaysInCurrentLoop part =
        match part with
        | BoundPart.Statement statement -> staysInCurrentLoop statement
        | BoundPart.Expression operand -> expressionStaysInCurrentLoop operand

    // Certain divergence preserves short-circuit booleans and selective handling
    // of match/catch/attempt. Conditions ask whether the requested Boolean can return.
    let rec expressionDivergesWithFacts isNever (expression: BoundExpression) =
        if isNever expression.Type then
            true
        else
            match expression.Kind with
            | BoundBlockValue(statements, tail) ->
                sequenceDivergesWithFacts isNever statements
                || expressionDivergesWithFacts isNever tail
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

    and statementDivergesWithFacts isNever statement =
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
        | BoundAlternativePattern members ->
            members |> List.tryHead |> Option.map patternLocals |> Option.defaultValue []
        | _ -> []

    // The locals a match or `is` binds from its subject's payload, each paired with the
    // subject it is bound from (CO-R125 view provenance reads the payload's source). Every
    // other form binds no pattern local from a subject.
    let patternPayloadDefinitions (value: BoundExpression) =
        match value.Kind with
        | BoundMatch(subject, _, arms, _) ->
            arms
            |> List.collect (fun arm -> patternLocals arm.Pattern |> List.map (fun local -> local, subject))
        | BoundIs(subject, _, pattern, _, _) -> patternLocals pattern |> List.map (fun local -> local, subject)
        | BoundConstantParameter _
        | BoundAssociatedConstant _
        | BoundInt32Constant _
        | BoundFloatConstant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundFunctionAddress _
        | BoundInterfaceMethodAddress _
        | BoundTransfer _
        | BoundPass _
        | BoundCall _
        | BoundCallableCall _
        | BoundClosedThunk _
        | BoundBoxCreate _
        | BoundListReserve _
        | BoundListAdd _
        | BoundSmallListSet _
        | BoundInterfaceCall _
        | BoundOpaquePack _
        | BoundErasedPack _
        | BoundUnary _
        | BoundBinary _
        | BoundAtomicOperation _
        | BoundStructuredCallbackScope _
        | BoundMutableSpanGetDisjointMutChecked _
        | BoundProduct _
        | BoundFixedArray _
        | BoundFixedArrayRepeat _
        | BoundIntegerNamed _
        | BoundFloatOperation _
        | BoundField _
        | BoundSumCase _
        | BoundBlockValue _
        | BoundFail _
        | BoundCatch _
        | BoundAttempt _
        | BoundTryResult _
        | BoundAwait _
        | BoundScratchAllocator _
        | BoundPanic
        | BoundTrap -> []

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
        | BoundBlockValue(statements, tail) ->
            (statements |> List.collect applicationStatementLocals)
            @ applicationExpressionLocals tail
        | _ -> nested ()

    and applicationStatementLocals (statement: BoundStatement) =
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

    let statementDiverges statement =
        statementDivergesWithFacts (fun _ -> false) statement

    let sequenceDiverges statements =
        sequenceDivergesWithFacts (fun _ -> false) statements

    // The local and field path an empty-case fact names, when the value is such a place.
    let rec private emptyCasePlace (value: BoundExpression) =
        match value.Kind with
        | BoundLocal local -> Some(local, [])
        | BoundField(receiver, field) ->
            emptyCasePlace receiver
            |> Option.map (fun (local, path) -> local, path @ [ field ])
        | _ -> None

    // The case a field update stores, when its value is a constructed (and transferred) case.
    let rec private constructedCase (value: BoundExpression) =
        match value.Kind with
        | BoundSumCase(_, caseId, _) -> Some caseId
        | BoundTransfer(_, _, nested) -> constructedCase nested
        | _ -> None

    // Whether a pattern matches every value of its type, so the false edge of an `is` test
    // of a case pattern with such payloads excludes that case.
    let rec private irrefutable (pattern: BoundPattern) =
        match pattern with
        | BoundWildcard
        | BoundBinding _ -> true
        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> irrefutable)
        | BoundScalarPattern _
        | BoundBooleanPattern _
        | BoundCasePattern _
        | BoundAlternativePattern _ -> false

    // The facts without those of a root.
    let private invalidateEmptyCases local (facts: Set<(LocalId * FieldId list) * CaseId>) =
        facts |> Set.filter (fun ((root, _), _) -> root <> local)

    // Whether the facts prove that a place holds a fieldless case of its union type.
    let private provesEmptyCase
        (caseShapes: TypeId -> (CaseId * bool) list)
        (facts: Set<(LocalId * FieldId list) * CaseId>)
        destination
        typeId
        =
        destination
        |> Option.exists (fun destination ->
            caseShapes typeId
            |> List.exists (fun (caseId, fieldless) -> fieldless && facts.Contains(destination, caseId)))

    // Whether a statement registers an action its scope runs at every exit: a `defer`, or the
    // cleanup of a `use` (OwnershipObligations.EmptyCaseLoopFrames; HirOwnershipVerification twin).
    let private registersExitAction statement =
        match statement with
        | BoundDefer _
        | BoundUse _ -> true
        | BoundLocalDeclaration _
        | BoundAssignment _
        | BoundFieldAssignment _
        | BoundExpressionStatement _
        | BoundReturn _
        | BoundIf _
        | BoundWhile _
        | BoundLoop _
        | BoundBreak _
        | BoundContinue _
        | BoundAwaitFor _
        | BoundBlock _ -> false

    /// The field updates whose old value needs current empty-case evidence that the body
    /// does not give (a non-Copy union field replacement, language/ownership.md and
    /// compiler/hir.md), with their ranges. A fact names a place's known case: an `is` test
    /// adds one on its true edge (an `if` condition or a match guard) and, on its false edge,
    /// the other case of a two-case union when its payload patterns are irrefutable
    /// (OwnershipObligations.emptyCaseComplement); an update to a constructed case adds one.
    /// A store or move of the place's root and every
    /// authority-changing effect (a Change pass, an environment-changing callable call, an
    /// await) removes them. Branches and match arms start from the facts before them (an arm
    /// after a guarded arm also from that guard's false edge), and a join keeps what every
    /// path that continues knows. A block keeps its facts unless it registers a `defer` or `use`,
    /// whose action runs at its exits (EmptyCaseLoopFrames); a loop's head keeps what every back
    /// edge keeps (OwnershipObligations.emptyCaseLoop), and after it the facts are those of
    /// the condition's false edge and of every `break` (EMPTY-CASE-EVIDENCE-001). The HIR
    /// verifier re-derives the same facts (HirOwnershipVerification.verifyEmptyCaseUpdatesWithFacts,
    /// HIR044).
    let unprovenEmptyCaseUpdates
        (needsEvidence: TypeId -> bool)
        (caseShapes: TypeId -> (CaseId * bool) list)
        (changesEnvironment: TypeId -> bool)
        statements
        =
        let problems = ResizeArray<TextRange * TypeId>()
        let place = emptyCasePlace

        let loops =
            OwnershipObligations.EmptyCaseLoopFrames<(LocalId * FieldId list) * CaseId>()

        let join = OwnershipObligations.emptyCaseJoin
        let invalidate = invalidateEmptyCases
        let provesEmpty = provesEmptyCase caseShapes

        let rec effects facts (value: BoundExpression) =
            match value.Kind with
            | BoundBlockValue(statements, tail) ->
                loops.ScopeValue(fun () ->
                    match sequence facts statements with
                    | Some after -> effects after tail
                    | None -> Set.empty)
            | BoundCallableCall(callable, _, _, _) when changesEnvironment callable.Type -> Set.empty
            | BoundPass(_, Take, _, _, nested) when changesEnvironment nested.Type -> Set.empty
            | BoundCatch(value, _, handler, _) ->
                let after = effects facts value
                let handled = effects after handler

                if expressionDiverges handler then
                    after
                else
                    Set.intersect after handled
            | BoundMatch(subject, _, arms, _) ->
                arms
                |> List.map (fun arm -> arm.Condition, arm.Value)
                |> OwnershipObligations.emptyCaseArms refine effects expressionDiverges (effects facts subject)
            | BoundPass(_, Change, _, _, _) -> Set.empty
            | BoundPass(_, Take, true, _, changed)
            | BoundTransfer(true, _, changed) ->
                let after = effects facts changed

                place changed
                |> Option.map (fun (local, _) -> invalidate local after)
                |> Option.defaultValue Set.empty
            | BoundAwait _ -> Set.empty
            | _ -> expressionChildren value |> List.fold effects facts

        and refine truth facts (condition: BoundExpression) =
            match truth, condition.Kind with
            | _, BoundUnary(BoundNot, nested) -> refine (not truth) facts nested
            | true, BoundBinary(left, BoundAnd, right) -> refine true (refine true facts left) right
            | false, BoundBinary(left, BoundAnd, right) ->
                Set.intersect (refine false facts left) (refine false (refine true facts left) right)
            | false, BoundBinary(left, BoundOr, right) -> refine false (refine false facts left) right
            | true, BoundBinary(left, BoundOr, right) ->
                Set.intersect (refine true facts left) (refine true (refine false facts left) right)
            | truth, BoundIs(subject, _, BoundCasePattern(union, caseId, payload), _, negated) ->
                let facts = effects facts condition

                let known =
                    if truth <> negated then
                        Some caseId
                    elif List.forall irrefutable payload then
                        OwnershipObligations.emptyCaseComplement (caseShapes union |> List.map fst) caseId
                    else
                        None

                Option.map2 (fun path caseId -> Set.add (path, caseId) facts) (place subject) known
                |> Option.defaultValue facts
            | _ -> effects facts condition

        // A loop's facts after it; a pass's problems replace the previous pass's, so the last
        // pass, from the loop head, reports (OwnershipObligations.emptyCaseLoop).
        and loopFacts (condition: BoundExpression option) body facts =
            let mark = problems.Count

            OwnershipObligations.emptyCaseLoop
                loops
                (fun () -> problems.RemoveRange(mark, problems.Count - mark))
                (fun head -> condition |> Option.map (refine true head) |> Option.defaultValue head)
                (fun head -> condition |> Option.map (refine false head))
                (fun start -> sequence start body)
                facts
            |> Some

        and sequence facts statements =
            match statements with
            | [] -> Some facts
            | statement :: rest ->
                if registersExitAction statement then
                    loops.RegisterExitAction()

                let next =
                    match statement with
                    | BoundFieldAssignment(target, value, range) ->
                        let after = effects (effects facts target) value
                        let destination = place target

                        if needsEvidence target.Type && not (provesEmpty after destination target.Type) then
                            problems.Add(range, target.Type)

                        let updated =
                            destination
                            |> Option.map (fun (local, _) -> invalidate local after)
                            |> Option.defaultValue Set.empty

                        match destination, constructedCase value with
                        | Some destination, Some caseId -> Some(Set.add (destination, caseId) updated)
                        | _ -> Some updated
                    | BoundIf(condition, yes, no, _) ->
                        join
                            [ scope (refine true facts condition) yes
                              scope (refine false facts condition) no ]
                    | BoundBlock(body, _) -> scope facts body
                    | BoundWhile(condition, body, _) -> loopFacts (Some condition) body facts
                    | BoundLoop(body, _) -> loopFacts None body facts
                    | BoundAwaitFor(body, _) ->
                        // Each iteration awaits, which removes every fact.
                        loops.Pass (fun start -> sequence start body) Set.empty |> ignore
                        Some Set.empty
                    | BoundLocalDeclaration(local, _, value, _)
                    | BoundAssignment(local, value, _)
                    | BoundUse(_, local, _, value, _) ->
                        let after = effects facts value |> invalidate local
                        if expressionDiverges value then None else Some after
                    | BoundExpressionStatement(value, _) ->
                        let after = effects facts value
                        if expressionDiverges value then None else Some after
                    | BoundReturn(_, value, _) ->
                        effects facts value |> ignore
                        None
                    | BoundBreak _ ->
                        loops.Break facts
                        None
                    | BoundContinue _ ->
                        loops.Continue facts
                        None
                    | BoundDefer _ -> Some facts

                next |> Option.bind (fun facts -> sequence facts rest)

        and scope facts statements =
            loops.ScopeFacts(fun () -> sequence facts statements)

        sequence Set.empty statements |> ignore
        List.ofSeq problems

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
            | BoundBlockValue(_, tail) -> yield! retained tail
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
            // Borrowing an owned temporary keeps its owner in the current statement; the
            // view passed onward transfers nothing (the rule HirTypes.containsTransfer shares).
            | BoundUnary(BoundBorrowPlace, _) -> ()
            | BoundTransfer _ -> yield AlwaysTransfers
            // A retiring take moves its local's value into the call, so a later argument
            // that exits strands it only when it has an owned disposition (cleanup or a
            // storage reclaim); a taken write token or view has none (C11, CO-R110).
            | BoundPass(_, Take, true, _, value) -> yield RequiresOwnedStorage value.Type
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
                | BoundBlockValue(statements, tail) ->
                    yield! List.collect statementExpressions statements |> Seq.collect transferRequirements
                    yield! transferRequirements tail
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
