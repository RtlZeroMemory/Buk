// What this file is:
// ClosureBinding owns closure admission, normalized capture facts and thunk construction.
// What it does:
// Derives callable requirements, checks contextual modes and capture guards, rewrites capture locals/failures,
// constructs generated thunks and environment declarations, checks callable compatibility,
// identifies repeatable capture generation and admits named callback signatures/effects.
// Discovers defer captures and remaps their locals and transferred cleanup identities.
// Why and how:
// The body driver retains eager capture traversal, Copy demands and body recursion.
// A shared name set preserves capture-before-parameter duplicate precedence;
// unknown captures do not enter it. Helpers never infer stronger authority.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ClosureBinding =
    open BindingModel

    // Compatibility compares completed contracts; declaration lookup remains in the driver.
    let private callableInvocationSatisfies required actual =
        match required, actual with
        | Look, Look
        | Change, (Look | Change)
        | Take, _ -> true
        | _ -> false

    let callableContractSatisfies
        neverType
        (classifier: BorrowClassifier)
        (required: CallableContract)
        (actual: CallableContract)
        =
        let relationFactsSatisfy =
            CallableContract.admits classifier required (CallableContract.completed classifier actual).Relations

        let accessFactsSatisfy =
            AccessSummary.accesses required.AccessSummary |> List.isEmpty
            || (not (AccessSummary.accesses actual.AccessSummary |> List.isEmpty)
                && AccessSummary.refines required.AccessSummary actual.AccessSummary)

        let result =
            required.UnsafeCallerObligation = actual.UnsafeCallerObligation
            && (required.Scoped || not actual.Scoped)
            && (not required.Escaping || actual.Escaping)
            && (not required.NoAlloc || actual.NoAlloc)
            && (not required.NonBlocking || actual.NonBlocking)
            && EffectFacts.within
                { Domains = required.Effects
                  Blocking = required.Blocking }
                { Domains = actual.Effects
                  Blocking = actual.Blocking }
            && (not required.NoPanic || actual.NoPanic)
            && (not required.NoTrap || actual.NoTrap)
            && callableInvocationSatisfies required.Invocation actual.Invocation
            && required.ParameterModes = actual.ParameterModes
            && required.ParameterTypes = actual.ParameterTypes
            && required.ResultType = actual.ResultType
            && (required.FailureType = actual.FailureType
                || (actual.FailureType.IsNone
                    && required.FailureType = neverType
                    && neverType.IsSome))
            && (required.Execution = Selectable || required.Execution = actual.Execution)
            && required.EntersRuntimeHost = actual.EntersRuntimeHost
            && relationFactsSatisfy
            && accessFactsSatisfy

        result

    // The driver allocates each ID and substitutes capture fields in source order.
    // Construction consumes those completed facts without registering or demanding types.
    let environmentDefinition origin typeId fields : SemanticTypeDefinition =
        { TypeId = typeId
          Name = $"Closure{TypeId.value typeId}"
          Exported = false
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          Kind = StructType
          Representation = None
          MoveOnlyRoot = true
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Fields = fields
          Cases = []
          FiniteScalar = None
          Origin = origin }

    let environmentHeader origin typeId name templateParameters : TypeHeader =
        { Syntax =
            { Attributes = []
              Visibility = None
              Sealed = false
              Kind = StructDeclaration
              Name = None
              GenericParameters = []
              Constraints = []
              Representation = None
              Fields = []
              Cases = []
              Constants = []
              Methods = []
              Range = origin }
          TypeId = typeId
          Name = name
          Parameters = templateParameters }

    let callableRequirements (contract: CallableContract) : CallbackRequirements =
        { Owner = "callable"
          Parameters = List.zip3 contract.ParameterModes contract.ParameterModes contract.ParameterTypes
          ResultType = Some contract.ResultType
          FailureType = contract.FailureType
          InferFailureType = false
          CloseEnvironment = true
          Repeatable = contract.Invocation <> Take
          AllowChangeCapture = contract.Invocation <> Look
          RequireNonBlocking = contract.NonBlocking
          RequiredEffects =
            Some
                { Domains = contract.Effects
                  Blocking = contract.Blocking }
          RequireSafe = contract.NoPanic || contract.NoTrap }

    let parameters
        (closureParameters: ClosureParameterSyntax list)
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        =
        let bindings =
            if closureParameters.Length = expectedParameters.Length then
                List.zip closureParameters expectedParameters
                |> List.map (fun (parameter, (closureMode, parameterMode, parameterType)) ->
                    if parameter.Mode |> Option.forall ((=) closureMode) then
                        Some(parameter, parameterMode, parameterType)
                    else
                        None)
            else
                []

        bindings,
        closureParameters.Length = expectedParameters.Length
        && (bindings |> List.forall Option.isSome)

    // Discovery carries names and types only, never LocalIds or capture state.
    // A local initializer closes at its statement; later returns cannot solve it.
    // Nested closure bodies are visited only by their own contextual discovery.
    let resultEvidence
        checkWork
        discover
        resolveAnnotation
        (definition: TypeId -> SemanticTypeDefinition option)
        unitType
        locals
        expected
        body
        =
        let witnesses = ResizeArray<TypeId>()
        let mutable incomplete = false
        let mutable resultExpected = expected

        let witness locals value =
            match discover locals resultExpected value with
            | Some typeId -> witnesses.Add typeId
            | None -> incomplete <- true

        let rec statements locals values =
            let mutable scope = locals

            for statement in values do
                checkWork ()

                match statement with
                | ReturnStatement(Some value, _) -> witness scope value
                | ReturnStatement(None, _) -> witnesses.Add unitType
                | BindingStatement(_, Some name, annotation, value, _) ->
                    let annotation = annotation |> Option.bind resolveAnnotation

                    match discover scope annotation value with
                    | Some typeId -> scope <- Map.add name.Text typeId scope
                    | None -> scope <- Map.remove name.Text scope
                | TupleBindingStatement(_, names, value, _) ->
                    match discover scope None value |> Option.bind definition with
                    | Some { Kind = TupleType types } when names.Length = types.Length ->
                        scope <-
                            List.zip names types
                            |> List.fold (fun scope (name, typeId) -> Map.add name.Text typeId scope) scope
                    | _ -> scope <- names |> List.fold (fun scope name -> Map.remove name.Text scope) scope
                | IfStatement(_, yes, no, _, _) ->
                    statements scope yes
                    statements scope no
                | ForStatement(pattern, _, body, _)
                | AwaitForStatement(pattern, _, body, _) ->
                    statements (PatternBinding.maskEvidence checkWork scope pattern) body
                | WhileStatement(_, body, _)
                | LoopStatement(body, _)
                | BlockStatement(body, _)
                | UnsafeStatement(_, body, _) -> statements scope body
                // Defer returns are not callback results. Other statements are
                // validated by ordinary binding and contribute no result equation.
                | _ -> ()

        // A source summary needs only this conservative fallthrough fact, not
        // bound ownership events. Diverging paths supply no arbitrary result.
        let rec terminal syntax =
            checkWork ()

            match syntax with
            | PanicExpression _
            | TrapExpression _
            | FailExpression _ -> true
            | UnsafeExpression(_, value, _)
            | PassingExpression(_, value, _)
            | LabeledExpression(_, value, _)
            | UnaryExpression(_, value, _)
            | GroupedExpression(value, _)
            | MemberExpression(value, _, _)
            | IsExpression(value, _, _, _)
            | AwaitExpression(value, _) -> terminal value
            | BinaryExpression(left, (And | Or), _, _) -> terminal left
            | BinaryExpression(left, _, right, _) -> terminal left || terminal right
            | CallExpression(callee, values, _) -> terminal callee || List.exists terminal values
            | ProductExpression(_, fields, _) -> fields |> List.exists (snd >> terminal)
            | WithUpdateExpression(_, owner, fields, _) -> terminal owner || fields |> List.exists (snd >> terminal)
            | TupleExpression(values, _)
            | FixedArrayExpression(values, _) -> List.exists terminal values
            | FixedArrayRepeatExpression(value, _, _) -> terminal value
            | MatchExpression(subject, arms, _) ->
                terminal subject
                || List.forall (fun (arm: MatchArmSyntax) -> terminal arm.Value) arms
            | CatchExpression(value, arms, _) ->
                terminal value
                && List.forall (fun (arm: MatchArmSyntax) -> terminal arm.Value) arms
            | _ -> false

        let rec hasBreak statement =
            checkWork ()

            match statement with
            | BreakStatement _ -> true
            | IfStatement(_, yes, no, _, _) -> List.exists hasBreak yes || List.exists hasBreak no
            | BlockStatement(body, _)
            | UnsafeStatement(_, body, _) -> List.exists hasBreak body
            | _ -> false

        let rec diverges statement =
            checkWork ()

            match statement with
            | ReturnStatement _ -> true
            | ExpressionStatement(value, _)
            | BindingStatement(_, _, _, value, _)
            | TupleBindingStatement(_, _, value, _)
            | AssignmentStatement(_, _, value, _) -> terminal value
            | FieldAssignmentStatement(target, _, value, _) -> terminal target || terminal value
            | IfStatement(_, yes, no, _, _) -> List.exists diverges yes && List.exists diverges no
            | LoopStatement(body, _)
            | WhileStatement(BooleanExpression(_, true), body, _) -> not (List.exists hasBreak body)
            | BlockStatement(body, _)
            | UnsafeStatement(_, body, _) -> List.exists diverges body
            | _ -> false

        let collect () =
            witnesses.Clear()
            incomplete <- false

            match body with
            | ClosureExpressionBody value -> witness locals value
            | ClosureBlockBody body ->
                statements locals body

                if witnesses.Count = 0 && not (List.exists diverges body) then
                    witnesses.Add unitType

        collect ()

        if incomplete then
            let anchors = witnesses |> Seq.distinct |> Seq.toList

            match resultExpected, anchors with
            | None, [ anchor ] ->
                resultExpected <- Some anchor
                collect ()
            | _ -> ()

        if incomplete then
            None
        else
            match witnesses |> Seq.distinct |> Seq.toList with
            | [ result ] -> Some result
            | _ -> None

    let capture
        tree
        owner
        repeatable
        allowedChangeCapture
        (locals: IReadOnlyDictionary<string, LocalBinding>)
        (seen: HashSet<string>)
        (capture: ClosureCaptureSyntax)
        =
        match locals.TryGetValue capture.Name.Text with
        | false, _ -> Error(diagnostic "SEM010" tree capture.Range $"unknown binding '{capture.Name.Text}'")
        | true, _ when not (seen.Add capture.Name.Text) ->
            Error(diagnostic "SEM011" tree capture.Range "duplicate closure capture")
        | true, binding when not binding.Available ->
            Error(diagnostic "SEM117" tree capture.Range $"binding '{capture.Name.Text}' was retired")
        | true, _ when capture.Mode = CaptureTake && repeatable ->
            Error(diagnostic "SEM227" tree capture.Range $"{owner} repeatable callback cannot take its environment")
        | true, _ when capture.Mode = CaptureChange && not allowedChangeCapture ->
            Error(diagnostic "SEM227" tree capture.Range $"{owner} func callable cannot change its environment")
        | true, binding when capture.Mode = CaptureChange && not binding.Mutable ->
            Error(diagnostic "SEM119" tree capture.Range "change capture requires a mutable binding")
        | true, binding -> Ok binding

    let copiedCapture tree (capture: ClosureCaptureSyntax) (binding: LocalBinding) isCopy =
        if not isCopy then
            Error(diagnostic "SEM227" tree capture.Range "copy capture requires a proven-Copy value")
        else
            Ok(capture, binding)

    let captureMode =
        function
        | CaptureLook -> Look
        | CaptureChange -> Change
        | CaptureTake
        | CaptureCopy -> Take

    // Local registration precedes these emitted facts. Keep parameter, authority,
    // then argument publication, including the separate armed-cleanup lookups.
    let appendExplicitCapture
        (parameters: ResizeArray<BoundParameter>)
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        (arguments: ResizeArray<BoundExpression>)
        armedUses
        closureRange
        index
        (capture: ClosureCaptureSyntax)
        (outerBinding: LocalBinding)
        localId
        mode
        =
        parameters.Add
            { LocalId = localId
              Name = capture.Name.Text
              Role = Ordinary
              Mode = mode
              Type = outerBinding.Type
              Origin = capture.Range }

        authorityFacts.Add
            { Closure = closureRange
              Role = ClosureCapture
              Name = capture.Name.Text
              Mode = mode
              NormalizedMode = mode
              Snapshot = capture.Mode = CaptureCopy
              Source = SourceAnnotation
              Witness = capture.Range
              Nested = false
              Retires = capture.Mode = CaptureTake
              TransfersCleanup = capture.Mode = CaptureTake && Map.containsKey outerBinding.Id armedUses }

        arguments.Add
            { Kind =
                BoundPass(
                    index,
                    mode,
                    capture.Mode = CaptureTake,
                    (if capture.Mode = CaptureTake then
                         Map.tryFind outerBinding.Id armedUses
                     else
                         None),
                    { Kind = BoundLocal outerBinding.Id
                      Type = outerBinding.Type
                      Origin = capture.Range }
                )
              Type = outerBinding.Type
              Origin = capture.Range }

    // This is the normalized authority walk, not a generic bound-tree visitor.
    // It records Change independently of the winning Look < Change < Take mode,
    // and retains the first witness for that winning mode in traversal order.
    // Nested calls/thunks mark their evidence without changing traversal order.
    let captureDemands
        (outerById: Map<LocalId, string * LocalBinding>)
        (nestedTargets: IReadOnlySet<FunctionId>)
        statements
        =
        let modes = Dictionary<LocalId, PassingMode>()
        let changes = HashSet<LocalId>()
        let witnesses = Dictionary<LocalId, TextRange * bool>()

        let mutable nestedDemand = false

        let capture local mode witness =
            if outerById.ContainsKey local then
                if mode = Change then
                    changes.Add local |> ignore

                match modes.TryGetValue local with
                | true, previous when previous = mode -> ()
                | true, Take -> ()
                | true, Change when mode <> Take -> ()
                | _ ->
                    modes[local] <- mode
                    witnesses[local] <- witness, nestedDemand

        let rec captureRoot mode witness (expression: BoundExpression) =
            match expression.Kind with
            | BoundLocal local -> capture local mode witness
            | BoundField(receiver, _) -> captureRoot mode witness receiver
            | _ -> ()

        let rec visit (expression: BoundExpression) =
            let many values = values |> List.iter visit

            match expression.Kind with
            | BoundLocal local -> capture local Look expression.Origin
            | BoundTransfer(retires, _, { Kind = BoundLocal local }) ->
                capture local (if retires then Take else Look) expression.Origin
            | BoundPass(_, mode, retires, _, { Kind = BoundLocal local }) ->
                capture
                    local
                    (if retires then Take
                     else if mode = Change then Change
                     else Look)
                    expression.Origin
            | BoundPass(_, Change, _, _, value) ->
                captureRoot Change expression.Origin value
                visit value
            | BoundTransfer(true, _, value)
            | BoundPass(_, Take, true, _, value) ->
                captureRoot Take expression.Origin value
                visit value
            | BoundUnary((BoundFixedArrayAsMutableSpan | BoundBoxGetMut | BoundMutableSpanMut | BoundSpanNext | BoundMutableSpanNext | BoundListAsMutableSpan | BoundOwnedArrayAsPointer | BoundListNext | BoundSmallListClear | BoundSmallListAsMutableSpan | BoundRangeIterNext),
                         value) ->
                captureRoot Change expression.Origin value
                visit value
            | BoundTransfer(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _) -> visit value
            | BoundCall(target, _, _, values) when nestedTargets.Contains target ->
                let previous = nestedDemand
                nestedDemand <- true
                many values
                nestedDemand <- previous
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values, _)
            | BoundAtomicOperation(_, _, values)
            | BoundIntegerNamed(_, values)
            | BoundSumCase(_, _, values)
            | BoundFixedArray values -> many values
            | BoundCallableCall(callable, _, _, values) ->
                visit callable
                many values
            | BoundClosedThunk(_, captures, _, _) ->
                let previous = nestedDemand
                nestedDemand <- true
                captures |> List.iter (snd >> visit)
                nestedDemand <- previous
            | BoundListReserve(receiver, capacity, _) ->
                captureRoot Change expression.Origin receiver
                visit receiver
                visit capacity
            | BoundListAdd(_, receiver, value, _, _, _, _)
            | BoundBinary(receiver,
                          (BoundFixedArrayGetMutChecked | BoundMutableSpanGetMutChecked | BoundSmallListRemove | BoundSmallListDrain | BoundListAddReserved | BoundScopeSpawn _ | BoundStructuredChildStart _),
                          value) ->
                captureRoot Change expression.Origin receiver
                visit receiver
                visit value
            | BoundBinary(receiver, _, value) ->
                visit receiver
                visit value
            | BoundSmallListSet(receiver, index, value, _, _, _, _) ->
                captureRoot Change expression.Origin receiver
                visit receiver
                visit index
                visit value
            | BoundProduct(_, fields) -> fields |> List.iter (snd >> visit)
            | BoundFixedArrayRepeat(value, _) -> visit value
            | BoundMatch(subject, _, arms, _) ->
                visit subject

                arms
                |> List.iter (fun arm ->
                    arm.Condition |> Option.iter visit
                    visit arm.Value)
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAwait(_, value) -> visit value
            | BoundCatch(value, _, handler, _) ->
                visit value
                visit handler
            | _ -> ()

        let rec visitStatement statement =
            match statement with
            | BoundAssignment(local, value, range) ->
                capture local Change range
                visit value
            | BoundFieldAssignment(target, value, range) ->
                captureRoot Change range target
                visit target
                visit value
            | BoundLocalDeclaration(_, _, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> visit value
            | BoundIf(condition, whenTrue, whenFalse, _) ->
                visit condition
                List.iter visitStatement whenTrue
                List.iter visitStatement whenFalse
            | BoundWhile(condition, body, _) ->
                visit condition
                List.iter visitStatement body
            | BoundLoop(body, _)
            | BoundBlock(body, _)
            | BoundAwaitFor(body, _) -> List.iter visitStatement body
            | BoundDefer(_, _, captures, range) ->
                for local, mode, _, _ in captures do
                    capture local mode range
            | BoundBreak _
            | BoundContinue _ -> ()

        List.iter visitStatement statements

        modes :> IReadOnlyDictionary<LocalId, PassingMode>,
        changes :> IReadOnlySet<LocalId>,
        witnesses :> IReadOnlyDictionary<LocalId, TextRange * bool>

    // Shared only by this owner's finite closure transformations; callers supply
    // semantic facts, never expression-binding or declaration callbacks.
    let rec private mapCallbackStatements mapExpression mapLocal statements =
        let nested = mapCallbackStatements mapExpression mapLocal

        statements
        |> List.map (function
            | BoundLocalDeclaration(local, mutable', value, range) ->
                BoundLocalDeclaration(mapLocal local, mutable', mapExpression value, range)
            | BoundAssignment(local, value, range) -> BoundAssignment(mapLocal local, mapExpression value, range)
            | BoundFieldAssignment(target, value, range) ->
                BoundFieldAssignment(mapExpression target, mapExpression value, range)
            | BoundExpressionStatement(value, range) -> BoundExpressionStatement(mapExpression value, range)
            | BoundReturn(local, value, range) -> BoundReturn(mapLocal local, mapExpression value, range)
            | BoundIf(condition, whenTrue, whenFalse, range) ->
                BoundIf(mapExpression condition, nested whenTrue, nested whenFalse, range)
            | BoundWhile(condition, body, range) -> BoundWhile(mapExpression condition, nested body, range)
            | BoundLoop(body, range) -> BoundLoop(nested body, range)
            | BoundDefer(cleanup, target, captures, range) ->
                BoundDefer(
                    cleanup,
                    target,
                    captures
                    |> List.map (fun (local, mode, type', cleanup) -> mapLocal local, mode, type', cleanup),
                    range
                )
            | BoundUse(cleanup, local, target, value, range) ->
                BoundUse(cleanup, mapLocal local, target, mapExpression value, range)
            | BoundAwaitFor(body, range) -> BoundAwaitFor(nested body, range)
            | BoundBlock(body, range) -> BoundBlock(nested body, range)
            | BoundBreak range -> BoundBreak range
            | BoundContinue range -> BoundContinue range)

    // Remap exactly the captured and synthesized local positions of this closure.
    // Pattern payload identities and semantic type/function/cleanup IDs are retained.
    let rewriteCapturedLocals replacements statements =
        let local value =
            Map.tryFind value replacements |> Option.defaultValue value

        let rec rewrite (expression: BoundExpression) =
            let many values = values |> List.map rewrite

            let kind =
                match expression.Kind with
                | BoundLocal value -> BoundLocal(local value)
                | BoundTransfer(retires, cleanup, value) -> BoundTransfer(retires, cleanup, rewrite value)
                | BoundPass(index, mode, retires, cleanup, value) ->
                    BoundPass(index, mode, retires, cleanup, rewrite value)
                | BoundCall(target, failureType, failure, values) ->
                    BoundCall(target, failureType, failure, many values)
                | BoundCallableCall(callable, failureType, failure, values) ->
                    BoundCallableCall(rewrite callable, failureType, failure, many values)
                | BoundClosedThunk(target, captures, resultType, failureType) ->
                    BoundClosedThunk(
                        target,
                        captures |> List.map (fun (field, value) -> field, rewrite value),
                        resultType,
                        failureType
                    )
                | BoundBoxCreate(payload, failure, values) -> BoundBoxCreate(payload, failure, many values)
                | BoundListReserve(receiver, capacity, failure) ->
                    BoundListReserve(rewrite receiver, rewrite capacity, failure)
                | BoundListAdd(reserved, receiver, value, rejected, valueField, errorField, failure) ->
                    BoundListAdd(reserved, rewrite receiver, rewrite value, rejected, valueField, errorField, failure)
                | BoundSmallListSet(receiver, index, value, rejected, valueField, errorField, failure) ->
                    BoundSmallListSet(
                        rewrite receiver,
                        rewrite index,
                        rewrite value,
                        rejected,
                        valueField,
                        errorField,
                        failure
                    )
                | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values, interfaceArguments) ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failureType,
                        failure,
                        many values,
                        interfaceArguments
                    )
                | BoundOpaquePack(implementer, value) -> BoundOpaquePack(implementer, rewrite value)
                | BoundErasedPack(implementer, interfaceId, value) ->
                    BoundErasedPack(implementer, interfaceId, rewrite value)
                | BoundUnary(operation, value) -> BoundUnary(operation, rewrite value)
                | BoundBinary(left, operation, right) -> BoundBinary(rewrite left, operation, rewrite right)
                | BoundAtomicOperation(operation, plan, values) -> BoundAtomicOperation(operation, plan, many values)
                | BoundIntegerNamed(operation, values) -> BoundIntegerNamed(operation, many values)
                | BoundProduct(typeId, fields) ->
                    BoundProduct(typeId, fields |> List.map (fun (field, value) -> field, rewrite value))
                | BoundFixedArray values -> BoundFixedArray(many values)
                | BoundFixedArrayRepeat(value, length) -> BoundFixedArrayRepeat(rewrite value, length)
                | BoundField(value, field) -> BoundField(rewrite value, field)
                | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, many values)
                | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                    BoundMatch(
                        rewrite subject,
                        local subjectLocal,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = arm.Condition |> Option.map rewrite
                                Value = rewrite arm.Value }),
                        local resultLocal
                    )
                | BoundIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                    BoundIs(rewrite subject, local subjectLocal, pattern, local resultLocal, negated)
                | BoundFail(errorLocal, value, failureType, failure) ->
                    BoundFail(local errorLocal, rewrite value, failureType, failure)
                | BoundCatch(value, errorLocal, handler, resultLocal) ->
                    BoundCatch(rewrite value, local errorLocal, rewrite handler, local resultLocal)
                | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                    BoundAttempt(rewrite value, okCase, errorCase, local resultLocal, local errorLocal)
                | BoundTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                    BoundTryResult(
                        rewrite value,
                        okCase,
                        okField,
                        errorCase,
                        errorField,
                        local resultLocal,
                        failureType,
                        failure
                    )
                | BoundAwait(site, value) -> BoundAwait(site, rewrite value)
                | other -> other

            { expression with Kind = kind }

        mapCallbackStatements rewrite local statements

    let capturedFailureTypes allocError statements =
        let failures = ResizeArray<TypeId>()

        mapCallbackStatements
            (fun value ->
                failures.AddRange((BoundFlow.capturedFailures allocError) value)
                value)
            id
            statements
        |> ignore

        failures |> Seq.distinct |> Seq.toList

    // Only failures matching the closure result become identity propagation.
    // Catch operands, attempts and closed thunks retain their own boundaries.
    let propagateFailure allocError closureFailureType statements =
        let rec propagateReturnedFailure (expression: BoundExpression) =
            let many values =
                values |> List.map propagateReturnedFailure

            let propagate source = closureFailureType = Some source

            let kind =
                match expression.Kind with
                | BoundCall(target, failure, Some BoundCapture, arguments) when failure |> Option.exists propagate ->
                    BoundCall(target, failure, Some(BoundPropagate BoundFailureIdentity), many arguments)
                | BoundCall(target, failure, disposition, arguments) ->
                    BoundCall(target, failure, disposition, many arguments)
                | BoundCallableCall(callable, failure, Some BoundCapture, arguments) when
                    failure |> Option.exists propagate
                    ->
                    BoundCallableCall(
                        propagateReturnedFailure callable,
                        failure,
                        Some(BoundPropagate BoundFailureIdentity),
                        many arguments
                    )
                | BoundCallableCall(callable, failure, disposition, arguments) ->
                    BoundCallableCall(propagateReturnedFailure callable, failure, disposition, many arguments)
                | BoundInterfaceCall(subject,
                                     interfaceId,
                                     target,
                                     failure,
                                     Some BoundCapture,
                                     arguments,
                                     interfaceArguments) when failure |> Option.exists propagate ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failure,
                        Some(BoundPropagate BoundFailureIdentity),
                        many arguments,
                        interfaceArguments
                    )
                | BoundInterfaceCall(subject, interfaceId, target, failure, disposition, arguments, interfaceArguments) ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failure,
                        disposition,
                        many arguments,
                        interfaceArguments
                    )
                | BoundBoxCreate(payload, BoundCapture, arguments) when propagate allocError ->
                    BoundBoxCreate(payload, BoundPropagate BoundFailureIdentity, many arguments)
                | BoundBoxCreate(payload, failure, arguments) -> BoundBoxCreate(payload, failure, many arguments)
                | BoundListReserve(receiver, additional, BoundCapture) when propagate allocError ->
                    BoundListReserve(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure additional,
                        BoundPropagate BoundFailureIdentity
                    )
                | BoundListReserve(receiver, additional, failure) ->
                    BoundListReserve(propagateReturnedFailure receiver, propagateReturnedFailure additional, failure)
                | BoundListAdd(reserved, receiver, added, rejected, ok, error, BoundCapture) when propagate rejected ->
                    BoundListAdd(
                        reserved,
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        BoundPropagate BoundFailureIdentity
                    )
                | BoundListAdd(reserved, receiver, added, rejected, ok, error, failure) ->
                    BoundListAdd(
                        reserved,
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        failure
                    )
                | BoundSmallListSet(receiver, index, added, rejected, ok, error, BoundCapture) when propagate rejected ->
                    BoundSmallListSet(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure index,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        BoundPropagate BoundFailureIdentity
                    )
                | BoundSmallListSet(receiver, index, added, rejected, ok, error, failure) ->
                    BoundSmallListSet(
                        propagateReturnedFailure receiver,
                        propagateReturnedFailure index,
                        propagateReturnedFailure added,
                        rejected,
                        ok,
                        error,
                        failure
                    )
                | BoundFail(local, value, failure, BoundCapture) when propagate failure ->
                    BoundFail(local, propagateReturnedFailure value, failure, BoundPropagate BoundFailureIdentity)
                | BoundFail(local, value, failure, disposition) ->
                    BoundFail(local, propagateReturnedFailure value, failure, disposition)
                | BoundTryResult(value, ok, okField, error, errorField, local, failure, BoundCapture) when
                    propagate failure
                    ->
                    BoundTryResult(
                        propagateReturnedFailure value,
                        ok,
                        okField,
                        error,
                        errorField,
                        local,
                        failure,
                        BoundPropagate BoundFailureIdentity
                    )
                | BoundTryResult(value, ok, okField, error, errorField, local, failure, disposition) ->
                    BoundTryResult(
                        propagateReturnedFailure value,
                        ok,
                        okField,
                        error,
                        errorField,
                        local,
                        failure,
                        disposition
                    )
                | BoundTransfer(retires, cleanup, value) ->
                    BoundTransfer(retires, cleanup, propagateReturnedFailure value)
                | BoundPass(index, mode, retires, cleanup, value) ->
                    BoundPass(index, mode, retires, cleanup, propagateReturnedFailure value)
                | BoundOpaquePack(typeId, value) -> BoundOpaquePack(typeId, propagateReturnedFailure value)
                | BoundErasedPack(typeId, interfaceId, value) ->
                    BoundErasedPack(typeId, interfaceId, propagateReturnedFailure value)
                | BoundUnary(operation, value) -> BoundUnary(operation, propagateReturnedFailure value)
                | BoundBinary(left, operation, right) ->
                    BoundBinary(propagateReturnedFailure left, operation, propagateReturnedFailure right)
                | BoundAtomicOperation(operation, plan, arguments) ->
                    BoundAtomicOperation(operation, plan, many arguments)
                | BoundIntegerNamed(operation, arguments) -> BoundIntegerNamed(operation, many arguments)
                | BoundProduct(typeId, fields) ->
                    BoundProduct(
                        typeId,
                        fields |> List.map (fun (field, value) -> field, propagateReturnedFailure value)
                    )
                | BoundFixedArray values -> BoundFixedArray(many values)
                | BoundFixedArrayRepeat(value, count) -> BoundFixedArrayRepeat(propagateReturnedFailure value, count)
                | BoundField(value, field) -> BoundField(propagateReturnedFailure value, field)
                | BoundSumCase(typeId, caseId, arguments) -> BoundSumCase(typeId, caseId, many arguments)
                | BoundMatch(subject, local, arms, result) ->
                    BoundMatch(
                        propagateReturnedFailure subject,
                        local,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = arm.Condition |> Option.map propagateReturnedFailure
                                Value = propagateReturnedFailure arm.Value }),
                        result
                    )
                | BoundIs(subject, local, pattern, result, negated) ->
                    BoundIs(propagateReturnedFailure subject, local, pattern, result, negated)
                | BoundCatch(value, local, handler, result) ->
                    BoundCatch(value, local, propagateReturnedFailure handler, result)
                | BoundAwait(site, value) -> BoundAwait(site, propagateReturnedFailure value)
                | BoundAttempt _
                | BoundClosedThunk _ -> expression.Kind
                | other -> other

            { expression with Kind = kind }

        mapCallbackStatements propagateReturnedFailure id statements

    // Build the function and inherited source header from already-bound closure
    // facts. The caller owns ID allocation and publishes them before allocating
    // a closed environment; unmodified outer-header fields stay inherited.
    let thunk
        (header: FunctionHeader)
        closureRange
        functionId
        bodyId
        (parameters: BoundParameter list)
        resultType
        closureFailureType
        statements
        (requiredEffects: EffectFacts option)
        requireNonBlocking
        =
        let thunk =
            { FunctionId = functionId
              BodyId = bodyId
              Name = $"closure_at_{closureRange.Start}"
              Exported = false
              CExported = false
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = None
              ConformanceId = None
              HasReceiver = false
              IsCleanup = false
              Pure = false
              NoAlloc = false
              NonBlocking =
                requiredEffects
                |> Option.map (fun facts -> facts.Blocking = BlockingPolicy.NonBlocking)
                |> Option.defaultValue requireNonBlocking
              Effects = requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
              Blocking =
                requiredEffects
                |> Option.map _.Blocking
                |> Option.defaultWith (fun () ->
                    if requireNonBlocking then
                        BlockingPolicy.NonBlocking
                    else
                        BlockingUnknown)
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent
              Parameters = parameters
              TakeFailureDispositions = []
              ResultType = resultType
              FailureType = closureFailureType
              Body =
                { ResultType = resultType
                  FailureType = closureFailureType
                  Parameters = parameters
                  Statements = statements }
              Origin = closureRange }

        let thunkHeader =
            { header with
                FunctionId = functionId
                BodyId = bodyId
                Name = $"closure_at_{closureRange.Start}"
                Exported = false
                OwnerTypeId = None
                ConformanceId = None
                GenerativeParameter = None
                HasReceiver = false
                IsCleanup = false
                ParameterNames = parameters |> List.map _.Name
                ParameterRoles = parameters |> List.map _.Role
                ParameterModes = parameters |> List.map _.Mode
                ParameterTypes = parameters |> List.map _.Type
                ResultType = resultType
                FailureType = closureFailureType
                DeclaredEffects =
                    { Domains = requiredEffects |> Option.map _.Domains |> Option.defaultValue Set.empty
                      DomainsSpecified = requiredEffects.IsSome
                      Blocking =
                        requiredEffects
                        |> Option.map _.Blocking
                        |> Option.orElseWith (fun () ->
                            if requireNonBlocking then
                                Some BlockingPolicy.NonBlocking
                            else
                                None) }
                ExecutionCeiling = Inferred }

        thunk, thunkHeader

    // Named callbacks retain their static signature/effect admission. A resolved
    // function without an expected result is not admitted by this existing road.
    let namedCallback
        tree
        range
        owner
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        expectedResultType
        expectedFailureType
        requireNonBlocking
        (requiredEffects: EffectFacts option)
        requireSafe
        (target: FunctionHeader)
        =
        let effects = SignatureBinding.bindEffectNames target.Syntax.Effects

        let targetEffects =
            { Domains = target.DeclaredEffects.Domains
              Blocking = target.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown }

        match expectedResultType with
        | Some resultType when
            target.OwnerTypeId.IsNone
            && target.GenericParameters.IsEmpty
            && target.ParameterRoles = List.replicate expectedParameters.Length Ordinary
            && target.ParameterModes = (expectedParameters |> List.map (fun (mode, _, _) -> mode))
            && target.ParameterTypes = (expectedParameters |> List.map (fun (_, _, typeId) -> typeId))
            && target.ResultType = resultType
            && target.FailureType = expectedFailureType
            && (not requireNonBlocking || effects.Contains "nonblocking")
            && (requiredEffects
                |> Option.forall (fun required -> EffectFacts.within required targetEffects))
            && (not requireSafe || (effects.Contains "no_panic" && effects.Contains "no_trap"))
            ->
            Ok
                { Kind = BoundCall(target.FunctionId, None, None, [])
                  Type = resultType
                  Origin = range }
        | _ -> Error(diagnostic "SEM227" tree range $"{owner} callback has an invalid signature or effects")

    // Reject in demand insertion order before allocating inferred capture locals.
    // Pinned-list omissions precede repeatability and conflicting authority errors.
    let validateCaptureDemands
        tree
        closureRange
        owner
        explicitCaptures
        repeatable
        allowedChangeCapture
        (outerById: Map<LocalId, string * LocalBinding>)
        (modes: IReadOnlyDictionary<LocalId, PassingMode>)
        (changes: IReadOnlySet<LocalId>)
        =
        match
            modes
            |> Seq.tryFind (fun pair ->
                explicitCaptures
                || (pair.Value = Take && (repeatable || changes.Contains pair.Key))
                || (pair.Value = Change && not allowedChangeCapture))
        with
        | Some pair ->
            let name, _ = outerById[pair.Key]

            Error(
                diagnostic
                    "SEM015"
                    tree
                    closureRange
                    (if explicitCaptures then
                         $"binding '{name}' is not in the explicit capture list"
                     else if pair.Value = Take then
                         if repeatable then
                             $"{owner} repeatable callback cannot take its environment"
                         else
                             $"binding '{name}' cannot require both Change and Take capture authority"
                     else
                         $"{owner} func callable cannot change its environment")
            )
        | None -> Ok()

    // Unlike explicit captures, inferred captures emit authority before parameter
    // and argument facts. Local allocation and Take-list registration precede this.
    let appendInferredCapture
        (parameters: ResizeArray<BoundParameter>)
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        (arguments: ResizeArray<BoundExpression>)
        outerUses
        closureRange
        name
        (binding: LocalBinding)
        localId
        mode
        witness
        nested
        =
        authorityFacts.Add
            { Closure = closureRange
              Role = ClosureCapture
              Name = name
              Mode = mode
              NormalizedMode = mode
              Snapshot = false
              Source = BodyDemand
              Witness = witness
              Nested = nested
              Retires = mode = Take
              TransfersCleanup = mode = Take && Map.containsKey binding.Id outerUses }

        parameters.Add
            { LocalId = localId
              Name = name
              Role = Ordinary
              Mode = mode
              Type = binding.Type
              Origin = closureRange }

        arguments.Add
            { Kind =
                BoundPass(
                    arguments.Count,
                    mode,
                    (mode = Take),
                    (if mode = Take then
                         Map.tryFind binding.Id outerUses
                     else
                         None),
                    { Kind = BoundLocal binding.Id
                      Type = binding.Type
                      Origin = closureRange }
                )
              Type = binding.Type
              Origin = closureRange }

    let appendParameterAuthority
        (authorityFacts: ResizeArray<ClosureAuthorityFact>)
        closureRange
        (expectedParameters: (PassingMode * PassingMode * TypeId) list)
        (closureParameterBindings: (ClosureParameterSyntax * PassingMode * TypeId) option list)
        =
        closureParameterBindings
        |> List.choose id
        |> List.iteri (fun index (parameter, mode, _) ->
            let sourceMode, _, _ = expectedParameters[index]

            authorityFacts.Add
                { Closure = closureRange
                  Role = ClosureParameter
                  Name = parameter.Name.Text
                  Mode = sourceMode
                  NormalizedMode = mode
                  Snapshot = false
                  Source =
                    if parameter.Mode.IsSome then
                        SourceAnnotation
                    else
                        ExpectedContract
                  Witness = parameter.Range
                  Nested = false
                  Retires = false
                  TransfersCleanup = false })

    // Result witnesses include every syntactic return. Only a fall-through body
    // without any witness gains Unit; a diverging body still needs a contract.
    let blockResult
        tree
        closureRange
        unitType
        expectedResultType
        (witnesses: ResizeArray<TypeId>)
        (errors: ResizeArray<Diagnostic>)
        statements
        =
        match expectedResultType with
        | Some resultType -> Some resultType
        | None ->
            if not (BoundFlow.sequenceDiverges statements) && witnesses.Count = 0 then
                witnesses.Add unitType

            match witnesses |> Seq.distinct |> Seq.toList with
            | [ resultType ] -> Some resultType
            | [] ->
                errors.Add(
                    diagnostic
                        "SEM227"
                        tree
                        closureRange
                        "block callback requires a result witness or an expected result contract"
                )

                None
            | _ ->
                errors.Add(diagnostic "SEM026" tree closureRange "callback return values have different types")

                None


    // Keep the first captured failure even when reporting multiple inferred
    // failures; the ordinary body driver continues collecting diagnostics.
    let failureType
        tree
        closureRange
        owner
        inferFailureType
        expectedFailureType
        (failures: TypeId list)
        (errors: ResizeArray<Diagnostic>)
        =
        let closureFailureType =
            if inferFailureType then
                failures |> List.tryHead
            else
                failures |> List.tryHead |> Option.orElse expectedFailureType

        if inferFailureType && failures.Length > 1 then
            errors.Add(diagnostic "SEM128" tree closureRange $"{owner} callback has multiple unhandled failure types")

        closureFailureType

    let rec repeatableGeneration loopDepth (expression: BoundExpression) =
        match expression.Kind with
        | BoundClosedThunk(_, captures, _, _) -> loopDepth > 0 && not captures.IsEmpty
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundAttempt(value, _, _, _, _)
        | BoundTryResult(value, _, _, _, _, _, _, _)
        | BoundAwait(_, value) -> repeatableGeneration loopDepth value
        | BoundCatch(body, _, handler, _) ->
            repeatableGeneration loopDepth body || repeatableGeneration loopDepth handler
        | BoundMatch(_, _, arms, _) -> arms |> List.exists (_.Value >> repeatableGeneration loopDepth)
        | _ -> false

    // Capture binding and Copy queries have completed eagerly. Scan parameters
    // even when a capture failed, preserving the shared name-set transition;
    // the first capture error still takes precedence over a duplicate parameter.
    let finishCaptureAdmission
        tree
        (seen: HashSet<string>)
        (parameterBindings: (ClosureParameterSyntax * PassingMode * TypeId) option list)
        (captureBindings: Result<ClosureCaptureSyntax * LocalBinding, Diagnostic> list)
        =
        let duplicateParameter =
            parameterBindings
            |> List.choose id
            |> List.tryFind (fun (parameter, _, _) -> not (seen.Add parameter.Name.Text))

        match captureBindings |> List.tryFind Result.isError, duplicateParameter with
        | Some(Error problem), _ -> Error problem
        | _, Some(parameter, _, _) -> Error(diagnostic "SEM011" tree parameter.Range "duplicate closure binding")
        | _ ->
            Ok(
                captureBindings
                |> List.choose (function
                    | Ok value -> Some value
                    | Error _ -> None)
            )

    // Defer rejects lexical control transfer, including nested statement bodies.
    let rec private deferTransfersControl statement =
        match statement with
        | ReturnStatement _
        | BreakStatement _
        | ContinueStatement _ -> true
        | IfStatement(_, yes, no, _, _) -> List.exists deferTransfersControl yes || List.exists deferTransfersControl no
        | ForStatement(_, _, body, _) -> List.exists deferTransfersControl body
        | WhileStatement(_, body, _)
        | LoopStatement(body, _)
        | DeferStatement(body, _)
        | BlockStatement(body, _) -> List.exists deferTransfersControl body
        | _ -> false

    // Observe completed actions while their locals still exist. Only names from
    // the entry scope can become captures. Preserve traversal and escalation order,
    // including conflicting Change/Take and incompatible transferred cleanup IDs.
    let deferCaptureModes
        (outerNames: Set<string>)
        (locals: IReadOnlyDictionary<string, LocalBinding>)
        (boundActions: BoundStatement list)
        =
        let captureModes = Dictionary<LocalId, PassingMode * bool * CleanupId option>()

        let capture (local: LocalId) (mode: PassingMode) (cleanup: CleanupId option) =
            if outerNames |> Seq.exists (fun name -> locals[name].Id = local) then
                match captureModes.TryGetValue local with
                | true, (previous, conflict, previousCleanup) ->
                    let conflict =
                        conflict
                        || (previous = Change && mode = Take)
                        || (previous = Take && mode = Change)
                        || (cleanup.IsSome && previousCleanup.IsSome && cleanup <> previousCleanup)

                    let mode =
                        if previous = Take || mode = Take then Take
                        elif previous = Change || mode = Change then Change
                        else Look

                    captureModes[local] <- mode, conflict, (cleanup |> Option.orElse previousCleanup)
                | _ -> captureModes.Add(local, (mode, false, cleanup))

        let rec captureExpression (expression: BoundExpression) =
            let many values = values |> List.iter captureExpression

            let rec rootLocal (value: BoundExpression) =
                match value.Kind with
                | BoundLocal local -> Some local
                | BoundField(receiver, _) -> rootLocal receiver
                | _ -> None

            match expression.Kind with
            | BoundLocal local -> capture local Look None
            | BoundTransfer(retires, cleanup, { Kind = BoundLocal local }) ->
                capture local (if retires then Take else Look) cleanup
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value) -> captureExpression value
            | BoundPass(_, mode, retires, cleanup, { Kind = BoundLocal local }) ->
                capture
                    local
                    (if retires then Take
                     elif mode = Change then Change
                     else Look)
                    cleanup
            | BoundPass(_, Change, false, cleanup, value) ->
                match rootLocal value with
                | Some local -> capture local Change cleanup
                | None -> captureExpression value
            | BoundPass(_, _, _, _, value) -> captureExpression value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values, _)
            | BoundSumCase(_, _, values) -> many values
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _, _) -> captureExpression value
            | BoundBinary(left, _, right) ->
                captureExpression left
                captureExpression right
            | BoundProduct(_, fields) -> fields |> List.iter (snd >> captureExpression)
            | BoundFixedArray values -> many values
            | BoundFixedArrayRepeat(value, _) -> captureExpression value
            | BoundMatch(subject, _, arms, _) ->
                captureExpression subject

                arms
                |> List.iter (fun arm ->
                    arm.Condition |> Option.iter captureExpression
                    captureExpression arm.Value)
            | BoundFail(_, value, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAttempt(value, _, _, _, _) -> captureExpression value
            | BoundCatch(value, _, handler, _) ->
                captureExpression value
                captureExpression handler
            | _ -> ()

        let rec captureStatement statement =
            match statement with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _) -> captureExpression value
            | BoundAssignment(local, value, _) ->
                capture local Change None
                captureExpression value
            | BoundFieldAssignment(target, value, _) ->
                target
                |> BoundFlow.expressionLocals
                |> List.iter (fun local -> capture local Change None)

                captureExpression value
            | BoundIf(condition, yes, no, _) ->
                captureExpression condition
                List.iter captureStatement yes
                List.iter captureStatement no
            | BoundWhile(condition, body, _) ->
                captureExpression condition
                List.iter captureStatement body
            | BoundLoop(body, _)
            | BoundAwaitFor(body, _)
            | BoundBlock(body, _) -> List.iter captureStatement body
            | BoundDefer(_, _, captures, _) ->
                captures
                |> List.iter (fun (local, mode, _, cleanup) -> capture local mode cleanup)
            | BoundUse(_, _, _, value, _) -> captureExpression value
            | _ -> ()

        boundActions |> List.iter captureStatement
        captureModes :> IReadOnlyDictionary<LocalId, PassingMode * bool * CleanupId option>

    // This is the defer-specific rewrite, not the ordinary closure rewrite:
    // transferred outer cleanup IDs are removed, while statement-local IDs and
    // the original selectively visited expression/statement forms are retained.
    let rewriteDefer captures captureParameters boundActions =
        let outerCleanupIds =
            captures |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

        let transferredCleanup cleanup =
            cleanup
            |> Option.filter (fun cleanupId -> not (outerCleanupIds.Contains cleanupId))

        let local localId =
            Map.tryFind localId captureParameters |> Option.defaultValue localId

        let rec rewriteExpression (expression: BoundExpression) =
            let rewriteMany values = values |> List.map rewriteExpression

            let kind =
                match expression.Kind with
                | BoundLocal localId -> BoundLocal(local localId)
                | BoundTransfer(retires, cleanup, value) ->
                    BoundTransfer(retires, transferredCleanup cleanup, rewriteExpression value)
                | BoundOpaquePack(implementer, value) -> BoundOpaquePack(implementer, rewriteExpression value)
                | BoundErasedPack(implementer, interfaceId, value) ->
                    BoundErasedPack(implementer, interfaceId, rewriteExpression value)
                | BoundPass(index, mode, retires, cleanup, value) ->
                    BoundPass(index, mode, retires, transferredCleanup cleanup, rewriteExpression value)
                | BoundCall(target, failureType, failure, values) ->
                    BoundCall(target, failureType, failure, rewriteMany values)
                | BoundBoxCreate(payloadType, failure, values) ->
                    BoundBoxCreate(payloadType, failure, rewriteMany values)
                | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values, interfaceArguments) ->
                    BoundInterfaceCall(
                        subject,
                        interfaceId,
                        target,
                        failureType,
                        failure,
                        rewriteMany values,
                        interfaceArguments
                    )
                | BoundUnary(operation, value) -> BoundUnary(operation, rewriteExpression value)
                | BoundBinary(left, operation, right) ->
                    BoundBinary(rewriteExpression left, operation, rewriteExpression right)
                | BoundProduct(typeId, fields) ->
                    BoundProduct(typeId, fields |> List.map (fun (field, value) -> field, rewriteExpression value))
                | BoundFixedArray values -> BoundFixedArray(rewriteMany values)
                | BoundFixedArrayRepeat(value, length) -> BoundFixedArrayRepeat(rewriteExpression value, length)
                | BoundField(value, field) -> BoundField(rewriteExpression value, field)
                | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, rewriteMany values)
                | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                    BoundMatch(
                        rewriteExpression subject,
                        subjectLocal,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = arm.Condition |> Option.map rewriteExpression
                                Value = rewriteExpression arm.Value }),
                        resultLocal
                    )
                | BoundIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                    BoundIs(rewriteExpression subject, subjectLocal, pattern, resultLocal, negated)
                | BoundFail(errorLocal, value, failureType, failure) ->
                    BoundFail(errorLocal, rewriteExpression value, failureType, failure)
                | BoundCatch(value, errorLocal, handler, resultLocal) ->
                    BoundCatch(rewriteExpression value, errorLocal, rewriteExpression handler, resultLocal)
                | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                    BoundAttempt(rewriteExpression value, okCase, errorCase, resultLocal, errorLocal)
                | BoundTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                    BoundTryResult(
                        rewriteExpression value,
                        okCase,
                        okField,
                        errorCase,
                        errorField,
                        resultLocal,
                        failureType,
                        failure
                    )
                | other -> other

            { expression with Kind = kind }

        let rec rewriteStatement statement =
            match statement with
            | BoundLocalDeclaration(localId, mutable', value, origin) ->
                BoundLocalDeclaration(localId, mutable', rewriteExpression value, origin)
            | BoundAssignment(localId, value, origin) -> BoundAssignment(local localId, rewriteExpression value, origin)
            | BoundFieldAssignment(target, value, origin) ->
                BoundFieldAssignment(rewriteExpression target, rewriteExpression value, origin)
            | BoundExpressionStatement(value, origin) -> BoundExpressionStatement(rewriteExpression value, origin)
            | BoundReturn(localId, value, origin) -> BoundReturn(localId, rewriteExpression value, origin)
            | BoundIf(condition, yes, no, origin) ->
                BoundIf(
                    rewriteExpression condition,
                    List.map rewriteStatement yes,
                    List.map rewriteStatement no,
                    origin
                )
            | BoundWhile(condition, body, origin) ->
                BoundWhile(rewriteExpression condition, List.map rewriteStatement body, origin)
            | BoundLoop(body, origin) -> BoundLoop(List.map rewriteStatement body, origin)
            | BoundDefer(cleanupId, target, nestedCaptures, origin) ->
                BoundDefer(
                    cleanupId,
                    target,
                    nestedCaptures
                    |> List.map (fun (localId, mode, typeId, cleanup) ->
                        local localId, mode, typeId, transferredCleanup cleanup),
                    origin
                )
            | BoundUse(cleanupId, localId, target, value, origin) ->
                BoundUse(cleanupId, localId, target, rewriteExpression value, origin)
            | BoundBlock(body, origin) -> BoundBlock(List.map rewriteStatement body, origin)
            | other -> other

        boundActions |> List.map rewriteStatement

    // The driver allocated cleanup/function/body/local IDs and rewrote the actions.
    // Defer keeps its existing non-exported, non-cleanup thunk/header contracts;
    // this builder neither registers the thunk nor infers effects from its body.
    let deferThunk (header: FunctionHeader) (range: TextRange) unitType functionId bodyId parameters statements =
        let thunk =
            { FunctionId = functionId
              BodyId = bodyId
              Name = $"defer_at_{range.Start}"
              Exported = false
              CExported = false
              UnsafeCallerObligation = false
              ConcurrencyPrimitive = None
              RuntimeLinkRole = None
              CompilerPrimitive = None
              OwnerTypeId = None
              ConformanceId = None
              HasReceiver = false
              IsCleanup = false
              Pure = false
              NoAlloc = true
              NonBlocking = false
              Effects = Set.empty
              Blocking = BlockingUnknown
              ActualExecution = Direct
              PublishedExecution = Direct
              EntersRuntimeHost = false
              Relations = RelationDescriptor.independent
              AccessSummary = AccessSummary.independent
              Parameters = parameters
              TakeFailureDispositions = []
              ResultType = unitType
              FailureType = None
              Body =
                { ResultType = unitType
                  FailureType = None
                  Parameters = parameters
                  Statements = statements }
              Origin = range }

        let thunkHeader =
            { header with
                FunctionId = functionId
                BodyId = bodyId
                Name = $"defer_at_{range.Start}"
                Exported = false
                OwnerTypeId = None
                ConformanceId = None
                HasReceiver = false
                IsCleanup = false
                ParameterNames = parameters |> List.map _.Name
                ParameterRoles = parameters |> List.map _.Role
                ParameterModes = parameters |> List.map _.Mode
                ParameterTypes = parameters |> List.map _.Type
                ResultType = unitType
                FailureType = None
                DeclaredEffects =
                    { Domains = Set.empty
                      DomainsSpecified = false
                      Blocking = None }
                ExecutionCeiling = Inferred }

        thunk, thunkHeader

    // Conflicts are observed before structural admission, but malformed action
    // shape takes diagnostic precedence. State restoration belongs to the driver.
    // An action dropped because it failed to bind (`actionsFailed`) already reported its
    // root diagnostic; the resulting shorter action list is its cascade, not an empty or
    // malformed defer, so only the spelled shape is judged then.
    let deferProblem
        tree
        range
        (actions: StatementSyntax list)
        (boundActions: BoundStatement list)
        (captureModes: IReadOnlyDictionary<LocalId, PassingMode * bool * CleanupId option>)
        actionsFailed
        =
        let conflicting =
            captureModes
            |> Seq.tryFind (fun pair -> let _, conflict, _ = pair.Value in conflict)

        if
            actions.IsEmpty
            || (boundActions.Length <> actions.Length && not actionsFailed)
            || List.exists deferTransfersControl actions
        then
            Some(
                diagnostic
                    "SEM154"
                    tree
                    range
                    "defer requires a non-empty synchronous action without return, break, or continue"
            )
        elif conflicting.IsSome then
            Some(diagnostic "SEM154" tree range "one defer capture cannot require both Change and Take authority")
        else
            None
