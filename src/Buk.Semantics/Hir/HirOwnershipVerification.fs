// What this file is:
// The HirOwnershipVerification control-flow checker.
// What it does:
// Checks owner transfer, cleanup capture, continuing-edge joins and deferred liveness.
// Why and how:
// Each body owns its nested failure-capture states; condition checks call the earlier expression owner so binding and proof barriers retain one meaning.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

// What these states are:
// Per-body ownership and cleanup failure-capture stacks.
// What they do:
// Preserve nested capture joins while checking represented control flow.
// Why and how:
// A fresh state belongs to one body; nested capture saves and restores the
// current stack rather than sharing a mutable cursor between different bodies.
type internal HirOwnershipState =
    { mutable FailureStates: ResizeArray<Set<LocalId>> option
      mutable CapturedRequired: Set<LocalId> }

type internal HirCleanupState =
    { mutable FailureStates: ResizeArray<Map<CleanupId, LocalId>> option
      CurrentCleanupOwner: (TypeId * LocalId) option
      OpaqueRepresentationTakes: Set<TypeId * FieldId>
      TakeParameterLocals: Set<LocalId> }

type internal HirOwnershipFacts = { GenericParameterTypes: Set<TypeId> }

// One body's ownership verification inputs and the facts derived from them once per body
// (T3.10), shared by every expression and statement sequence of that body.
type internal HirOwnershipBody =
    { Context: HirBodyVerificationContext
      BorrowedNonCopyParameters: Set<LocalId>
      ChangeNonCopyParameters: Set<LocalId>
      OwnershipState: HirOwnershipState
      ExpressionScope: HirExpressionScope
      VerifyingBody: HirBody option
      IsMustDrop: TypeId -> bool
      IsCopy: TypeId -> bool
      IsNever: TypeId -> bool
      DispositionCopy: TypeId -> bool
      ConsumesCompleteOwner: TypeId option -> TypeId -> HirPattern -> bool
      CapturedFailure: HirExpression -> TypeId option
      BorrowedOwnershipLocals: Set<LocalId>
      CapsuleBody: bool
      WriteToken: TypeId -> bool
      VerifyCondition: Map<LocalId, TypeId * bool> -> HirExpression -> Result<Map<LocalId, TypeId * bool>, string> }

module internal HirOwnershipVerification =
    open HirFacts

    let private cleanupReceiver (body: HirBody) =
        match body.IsCleanup, body.OwnerTypeId, body.Parameters with
        | true, Some ownerType, [ parameter ] when parameter.Mode = Take && parameter.Type = ownerType ->
            Some(ownerType, parameter.LocalId)
        | _ -> None

    // Call authority retains field and checked-index projections. Unknown indices
    // overlap conservatively; unequal known indices are disjoint within one array.
    type private ArgumentProjection =
        | ArgumentField of FieldId
        | ArgumentIndex of uint64 option

    // The local and field path an empty-case fact names, when the value is such a place.
    let rec private emptyCasePlace (value: HirExpression) =
        match value.Kind with
        | HirLocal local -> Some(local, [])
        | HirField(receiver, field) ->
            emptyCasePlace receiver
            |> Option.map (fun (local, path) -> local, path @ [ field ])
        | _ -> None

    let private invalidateEmptyCases local facts =
        facts |> Set.filter (fun ((root, _), _) -> root <> local)

    // A callable whose invocation may change its environment invalidates every fact.
    let private changesCallableEnvironment (typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions
        |> Option.exists (fun definition ->
            match definition.Kind with
            | HirCallable contract -> contract.Invocation <> Look
            | _ -> false)

    // The case a field update stores, when its value is a constructed (and transferred) case.
    let rec private constructedCase (value: HirExpression) =
        match value.Kind with
        | HirSumCase(_, caseId, _) -> Some caseId
        | HirTransfer(_, _, nested) -> constructedCase nested
        | _ -> None

    // Whether a pattern matches every value of its type, so the false edge of an `is` test
    // of a case pattern with such payloads excludes that case.
    let rec private irrefutable (pattern: HirPattern) =
        match pattern with
        | HirWildcard
        | HirBinding _ -> true
        | HirProductPattern(_, fields) -> fields |> List.forall (snd >> irrefutable)
        | HirScalarPattern _
        | HirBooleanPattern _
        | HirCasePattern _
        | HirAlternativePattern _ -> false

    // The case an `is` test of a case pattern proves on one of its edges: the tested case on
    // the true edge, and on the false edge of an irrefutable test the other case of a
    // two-case union (OwnershipObligations.emptyCaseComplement).
    let private knownEmptyCase (typeDefinitions: Map<TypeId, HirTypeDefinition>) holds union caseId payload =
        if holds then
            Some caseId
        elif List.forall irrefutable payload then
            Map.tryFind union typeDefinitions
            |> Option.bind (fun definition ->
                OwnershipObligations.emptyCaseComplement (definition.Cases |> List.map _.CaseId) caseId)
        else
            None

    // A field update under the facts `after` its operands: HIR044 when it discards an old
    // value the facts do not prove an empty case, else the facts after it (its root's facts
    // removed, and the constructed case it stores added).
    let private emptyCaseFieldUpdate
        (context: HirBodyVerificationContext)
        (after: Set<(LocalId * FieldId list) * CaseId>)
        (target: HirExpression)
        value
        =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        let dispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let canImplicitlyRetire =
            HirTypes.canImplicitlyRetireWithFacts (builtins, fixedArrays, typeDefinitions) (fun typeId ->
                HirTypes.dispositionCopyUnderWithFacts
                    (builtins, fixedArrays, typeDefinitions, context.CopyBoundTypes)
                    typeId)

        let destination = emptyCasePlace target
        // Indexed stores retain an address. Replacement obligations
        // belong to that address's payload, not to the MutView itself.
        let storedType =
            match target.Kind, Map.tryFind target.Type typeDefinitions with
            | HirBinary(_, HirFixedArrayIndex, _), Some { Kind = HirMutView payload } -> payload
            | _ -> target.Type

        let oldEmpty =
            destination
            |> Option.exists (fun destination ->
                Map.tryFind storedType typeDefinitions
                |> Option.exists (fun definition ->
                    definition.Cases
                    |> List.exists (fun case -> case.Fields.IsEmpty && after.Contains(destination, case.CaseId))))

        if not (canImplicitlyRetire storedType) && not oldEmpty then
            Error "HIR044 field update discarding an obligation requires a proven empty active case"
        elif
            not (dispositionCopy storedType)
            && context.ExactCleanupOwners.Contains storedType
        then
            Error "HIR044 field update cannot discard an independent cleanup owner"
        else
            let updated =
                destination
                |> Option.map (fun (local, _) -> invalidateEmptyCases local after)
                |> Option.defaultValue Set.empty

            match destination, constructedCase value with
            | Some destination, Some caseId -> Ok(Some(Set.add (destination, caseId) updated))
            | _ -> Ok(Some updated)

    // Whether a statement registers an action its scope runs at every exit: a `defer`, or the
    // cleanup of a `use` (OwnershipObligations.EmptyCaseLoopFrames; BoundFlow twin).
    let private registersExitAction statement =
        match statement with
        | HirDefer _
        | HirUse _ -> true
        | HirLocalDeclaration _
        | HirAssignment _
        | HirFieldAssignment _
        | HirExpressionStatement _
        | HirReturn _
        | HirIf _
        | HirWhile _
        | HirLoop _
        | HirBreak _
        | HirContinue _
        | HirAwaitFor _
        | HirBlock _ -> false

    /// The binder's SEM203 twin (BoundFlow.unprovenEmptyCaseUpdates), derived again from HIR
    /// with the same rules (OwnershipObligations.emptyCaseComplement and emptyCaseLoop):
    /// known cases from `is` tests (true edges of `if` conditions and match guards, and the
    /// other case of a two-case union on the false edge of an irrefutable test), an arm after a guarded arm
    /// also from that guard's false edge, blocks keeping their facts unless they register a `defer`
    /// or `use` (EmptyCaseLoopFrames) and loops joined at a
    /// fixpoint of their back edges and at their `break`s (EMPTY-CASE-EVIDENCE-001). An update
    /// the facts do not prove is HIR044.
    let verifyEmptyCaseUpdatesWithFacts (context: HirBodyVerificationContext) statements =
        let typeDefinitions = context.TypeDefinitions
        let place = emptyCasePlace
        let invalidate = invalidateEmptyCases
        let join = OwnershipObligations.emptyCaseJoin
        let changesEnvironment = changesCallableEnvironment typeDefinitions

        // A field update inside a value block, or in a loop pass, is checked like any other;
        // the first such problem is reported after the walk.
        let mutable blockProblem = None

        let record problem =
            if blockProblem.IsNone then
                blockProblem <- Some problem

        let loops =
            OwnershipObligations.EmptyCaseLoopFrames<(LocalId * FieldId list) * CaseId>()

        let rec effects facts (value: HirExpression) =
            match value.Kind with
            | HirBlockValue(statements, tail) ->
                loops.ScopeValue(fun () ->
                    match sequence facts statements with
                    | Ok(Some after) -> effects after tail
                    | Ok None -> Set.empty
                    | Error problem ->
                        record problem
                        Set.empty)
            | HirCallableCall(callable, _, _, _) when changesEnvironment callable.Type -> Set.empty
            | HirPass(_, Take, _, _, nested) when changesEnvironment nested.Type -> Set.empty
            | HirCatch(value, _, handler, _) ->
                let after = effects facts value

                if expressionStops handler then
                    after
                else
                    Set.intersect after (effects after handler)
            | HirMatch(subject, _, arms, _) ->
                // Each arm starts from the facts after the subject, never from another arm's
                // (FR1 C10), and an arm after a guarded arm also from that guard's false edge.
                arms
                |> List.map (fun (arm: HirMatchArm) -> arm.Condition, arm.Value)
                |> OwnershipObligations.emptyCaseArms refine effects expressionStops (effects facts subject)
            | HirPass(_, Change, _, _, _) -> Set.empty
            | HirPass(_, Take, true, _, changed)
            | HirTransfer(true, _, changed) ->
                let after = effects facts changed

                place changed
                |> Option.map (fun (local, _) -> invalidate local after)
                |> Option.defaultValue Set.empty
            | HirAwait _ -> Set.empty
            | _ -> HirExpression.children value |> List.fold effects facts

        and refine truth facts (condition: HirExpression) =
            match truth, condition.Kind with
            | _, HirUnary(HirNot, nested) -> refine (not truth) facts nested
            | true, HirBinary(left, HirAnd, right) -> refine true (refine true facts left) right
            | false, HirBinary(left, HirAnd, right) ->
                Set.intersect (refine false facts left) (refine false (refine true facts left) right)
            | false, HirBinary(left, HirOr, right) -> refine false (refine false facts left) right
            | true, HirBinary(left, HirOr, right) ->
                Set.intersect (refine true facts left) (refine true (refine false facts left) right)
            | truth, HirIs(subject, _, HirCasePattern(union, caseId, payload), _, negated) ->
                let facts = effects facts condition

                Option.map2
                    (fun path caseId -> Set.add (path, caseId) facts)
                    (place subject)
                    (knownEmptyCase typeDefinitions (truth <> negated) union caseId payload)
                |> Option.defaultValue facts
            | _ -> effects facts condition

        // A loop's facts after it (OwnershipObligations.emptyCaseLoop). A problem in any pass
        // is one in the last pass, whose facts are fewer.
        and loopFacts (condition: HirExpression option) body facts =
            OwnershipObligations.emptyCaseLoop
                loops
                ignore
                (fun head -> condition |> Option.map (refine true head) |> Option.defaultValue head)
                (fun head -> condition |> Option.map (refine false head))
                (passStatements body)
                facts
            |> Some

        // A loop pass's statements; a problem is kept for the end of the walk.
        and passStatements body start =
            match sequence start body with
            | Ok ended -> ended
            | Error problem ->
                record problem
                None

        // A statement sequence is one fold with the facts as its state (T1.10: constant
        // stack per statement); a statement that cannot continue ends it with no facts.
        and sequence facts statements =
            // One statement: the facts after it, or None when control stops there.
            let next facts statement =
                if registersExitAction statement then
                    loops.RegisterExitAction()

                match statement with
                | HirFieldAssignment(target, value, _) ->
                    emptyCaseFieldUpdate context (effects (effects facts target) value) target value
                | HirIf(condition, yes, no, _) ->
                    loops.ScopeOutcome(fun () -> sequence (refine true facts condition) yes)
                    |> Result.bind (fun yes ->
                        loops.ScopeOutcome(fun () -> sequence (refine false facts condition) no)
                        |> Result.map (fun no -> join [ yes; no ]))
                | HirBlock(body, _) -> loops.ScopeOutcome(fun () -> sequence facts body)
                | HirWhile(condition, body, _) -> Ok(loopFacts (Some condition) body facts)
                | HirLoop(body, _) -> Ok(loopFacts None body facts)
                | HirAwaitFor(body, _) ->
                    // Each iteration awaits, which removes every fact.
                    loops.Pass (passStatements body) Set.empty |> ignore
                    Ok(Some Set.empty)
                | HirLocalDeclaration(local, _, value, _)
                | HirAssignment(local, value, _)
                | HirUse(_, local, _, value, _) ->
                    let after = effects facts value |> invalidate local
                    if expressionStops value then Ok None else Ok(Some after)
                | HirDefer _ -> Ok(Some facts)
                | HirExpressionStatement(value, _) ->
                    let after = effects facts value
                    if expressionStops value then Ok None else Ok(Some after)
                | HirBreak _ ->
                    loops.Break facts
                    Ok None
                | HirContinue _ ->
                    loops.Continue facts
                    Ok None
                | HirReturn(_, value, _) ->
                    effects facts value |> ignore
                    Ok None

            // A stopped (None) or failed outcome is kept for the remaining statements.
            statements
            |> List.fold
                (fun outcome statement ->
                    outcome
                    |> Result.bind (Option.fold (fun _ facts -> next facts statement) (Ok None)))
                (Ok(Some facts))

        sequence Set.empty statements
        |> Result.bind (fun _ ->
            match blockProblem with
            | Some problem -> Error problem
            | None -> Ok())


    let isCopyWithFacts (context: HirBodyVerificationContext) typeId =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, context.CopyBoundTypes) typeId


    // A type parameter of the program that no `requires T: Copy` bound proves Copy.
    let unboundTypeParameter (context: HirBodyVerificationContext) typeId =
        context.GenericParameterTypes.Contains typeId
        && not (CopyBounds.proves typeId context.CopyBoundTypes)


    let retireOwnedLocalWithFacts
        (borrowedNonCopyParameters: Set<LocalId>, verifyingBody: HirBody option)
        available
        local
        =
        if borrowedNonCopyParameters.Contains local then
            Error
                $"HIR027 borrowed non-Copy parameter cannot transfer ownership body={verifyingBody |> Option.map _.Name} local={local}"
        else
            Ok(Set.remove local available)


    let joinOwnership required left right =
        if Set.intersect required left <> Set.intersect required right then
            Error "HIR046 incoming ownership differs across control-flow join"
        else
            Ok(Set.intersect left right)


    let hasCapturedExit (expression: HirExpression) =
        match expression.Kind with
        | HirCall(_, _, Some HirCapture, _)
        | HirCallableCall(_, _, Some HirCapture, _)
        | HirInterfaceCall(_, _, _, _, Some HirCapture, _, _)
        | HirBoxCreate(_, HirCapture, _)
        | HirListReserve(_, _, HirCapture)
        | HirListAdd(_, _, _, _, _, _, HirCapture)
        | HirSmallListSet(_, _, _, _, _, _, HirCapture)
        | HirFail(_, _, _, HirCapture)
        | HirTryResult(_, _, _, _, _, _, _, HirCapture) -> true
        | _ -> false


    let captureOwnershipWithFacts (ownershipState: HirOwnershipState) required action =
        let previous = ownershipState.FailureStates
        let previousRequired = ownershipState.CapturedRequired
        let states = ResizeArray()
        ownershipState.FailureStates <- Some states
        ownershipState.CapturedRequired <- required
        let result = action ()
        ownershipState.FailureStates <- previous
        ownershipState.CapturedRequired <- previousRequired
        result, Seq.toList states

    let ownershipBody
        (context: HirBodyVerificationContext)
        borrowedNonCopyParameters
        changeNonCopyParameters
        ownershipState
        (expressionScope: HirExpressionScope)
        verifyingBody
        : HirOwnershipBody =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        { Context = context
          BorrowedNonCopyParameters = borrowedNonCopyParameters
          ChangeNonCopyParameters = changeNonCopyParameters
          OwnershipState = ownershipState
          ExpressionScope = expressionScope
          VerifyingBody = verifyingBody
          IsMustDrop = HirTypes.isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)
          IsCopy = isCopyWithFacts context
          IsNever = HirTypes.isNeverWithFacts (context.Program, typeDefinitions)
          DispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)
          ConsumesCompleteOwner =
            HirTypes.consumesCompleteOwnerWithFacts (
                builtins,
                context.ExactCleanupOwners,
                context.Fields,
                fixedArrays,
                typeDefinitions
            )
          CapturedFailure = HirExpressionVerification.capturedFailureWithFacts context
          BorrowedOwnershipLocals =
            Set.union
                borrowedNonCopyParameters
                (HirExpressionVerification.borrowedOwnershipLocalsWithFacts context verifyingBody)
          CapsuleBody = HirExpressionVerification.importedGenericBodyWithFacts context verifyingBody
          WriteToken =
            (HirTypeDefinition.borrowClassifier builtins.StringView context.TypeParameters typeDefinitions fixedArrays)
                .WriteToken
          VerifyCondition = HirExpressionVerification.verifyConditionWithFacts expressionScope }


    let rec ownershipExpressionWithFacts (bodyFacts: HirOwnershipBody) deferred required locals available expression =
        let context = bodyFacts.Context
        let changeNonCopyParameters = bodyFacts.ChangeNonCopyParameters
        let ownershipState = bodyFacts.OwnershipState
        let fixedArrays = context.FixedArrays
        let functionApplicationsById = context.FunctionApplicationsById
        let interfaceMethods = context.InterfaceMethods
        let typeDefinitions = context.TypeDefinitions
        let isMustDrop = bodyFacts.IsMustDrop

        ownershipExpressionCoreWithFacts bodyFacts deferred required locals available expression
        |> Result.bind (fun after ->
            if hasCapturedExit expression then
                ownershipState.FailureStates |> Option.iter (fun states -> states.Add after)

            let propagates =
                match expression.Kind with
                | HirCall(_, _, Some(HirPropagate _), _)
                | HirCallableCall(_, _, Some(HirPropagate _), _)
                | HirInterfaceCall(_, _, _, _, Some(HirPropagate _), _, _)
                | HirBoxCreate(_, HirPropagate _, _)
                | HirListReserve(_, _, HirPropagate _)
                | HirListAdd(_, _, _, _, _, _, HirPropagate _)
                | HirSmallListSet(_, _, _, _, _, _, HirPropagate _)
                | HirFail(_, _, _, HirPropagate _)
                | HirTryResult(_, _, _, _, _, _, _, HirPropagate _)
                | HirPanic -> true
                | _ -> false

            // Built only where its answer is read (T3.10).
            let escapingCapturedOwners () =
                Set.difference (Set.difference required ownershipState.CapturedRequired) deferred

            // The callee's checked published NoPanic: the binder's Panic-edge decision (MP1),
            // shared with SEM170 (VERIFY-CONSOLIDATE-001 item 4). Asked only where a MustDrop
            // owner is live, so every answer decides the outcome (T3.9).
            let mayPanic () =
                match expression.Kind with
                | HirCall(target, _, _, _) -> not (context.CallSummaries.ExitSafe true false target)
                | HirInterfaceCall(_, _, slot, _, _, _, _) ->
                    HirFacts.interfaceSlotMethod functionApplicationsById interfaceMethods slot
                    |> Option.exists (fun (_, _, method') -> not method'.NoPanic)
                | HirCallableCall(callable, _, _, _) ->
                    Map.tryFind callable.Type typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirCallable contract -> not contract.NoPanic
                        | _ -> false)
                // The binder's Panic edges (SEM170) and HIR046 read one table (BA4, MP1).
                | kind ->
                    HirOperation.expressionEffect
                        (fun typeId ->
                            Map.tryFind typeId fixedArrays
                            |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                        kind
                    |> Option.exists PrimitiveEffect.mayPanic

            let liveMustDrop () =
                Set.intersect (Set.difference required deferred) after
                |> Set.exists (fun local ->
                    Map.tryFind local locals |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

            if
                hasCapturedExit expression
                && not (Set.intersect (escapingCapturedOwners ()) after |> Set.isEmpty)
            then
                Error "HIR046 MustDrop payload escapes to an outer failure handler"
            elif liveMustDrop () && mayPanic () then
                Error "HIR046 MustDrop owner escapes a Panic edge"
            elif propagates && not (Set.isSubset changeNonCopyParameters after) then
                Error "HIR027 borrowed non-Copy parameter requires restoration before controlled exit"
            else
                Ok after)


    and ownershipExpressionCoreWithFacts
        (bodyFacts: HirOwnershipBody)
        (deferred: Set<LocalId>)
        (required: Set<LocalId>)
        (locals: Map<LocalId, TypeId * bool>)
        (available: Set<LocalId>)
        (expression: HirExpression)
        =
        let context = bodyFacts.Context
        let borrowedNonCopyParameters = bodyFacts.BorrowedNonCopyParameters
        let changeNonCopyParameters = bodyFacts.ChangeNonCopyParameters
        let ownershipState = bodyFacts.OwnershipState
        let expressionScope = bodyFacts.ExpressionScope
        let verifyingBody = bodyFacts.VerifyingBody

        // A place rooted at a borrowed (Look) or lent (Change) parameter.
        let borrowedRoot (place: HirExpression) =
            HirExpressionVerification.expressionRoot place
            |> Option.exists (fun root ->
                borrowedNonCopyParameters.Contains root || changeNonCopyParameters.Contains root)

        let typeDefinitions = context.TypeDefinitions
        let captureOwnership = captureOwnershipWithFacts ownershipState
        let capturedFailure = bodyFacts.CapturedFailure
        let consumesCompleteOwner = bodyFacts.ConsumesCompleteOwner
        let dispositionCopy = bodyFacts.DispositionCopy
        let expressionRoot = HirExpressionVerification.expressionRoot
        let isCopy = bodyFacts.IsCopy
        let isMustDrop = bodyFacts.IsMustDrop
        let ownershipExpression = ownershipExpressionWithFacts bodyFacts

        let retireOwnedLocal =
            retireOwnedLocalWithFacts (bodyFacts.BorrowedOwnershipLocals, verifyingBody)

        let verifyCondition = bodyFacts.VerifyCondition
        let verifyPattern = expressionScope.BodyFacts.VerifyPattern

        // Built only where a branch reads them (T3.10).
        let exitRequired () = Set.difference required deferred

        let mustDropRequired () =
            exitRequired ()
            |> Set.filter (fun local ->
                Map.tryFind local locals |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

        let fold state (values: HirExpression list) =
            values
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun available -> ownershipExpression deferred required locals available value))
                state

        let singleFieldRoot (value: HirExpression) =
            match value.Kind with
            | HirField({ Kind = HirLocal owner
                         Type = ownerType },
                       field) ->
                Map.tryFind ownerType typeDefinitions
                |> Option.bind (fun definition ->
                    definition.Fields
                    |> List.tryFind (fun owned -> owned.FieldId = field)
                    |> Option.filter (fun _ ->
                        definition.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> isCopy candidate.Type))
                    |> Option.map (fun _ -> owner))
            | _ -> None

        // HIR027's argument rule runs only on imported executable-capsule HIR, which this
        // package's binder did not produce: a partial firewall over the lent facts (write
        // tokens by Look exclusive, OD2b; a Copy Look a Copy read, since HIR does not know
        // whether the callee lends it; a Look of an unbounded type parameter left to MIR,
        // decision ARG-TPARAM-DEFER1). A conflict is an invalid imported fact and fails
        // closed (owner decision 9). Source HIR is left to MIR, whose BorrowArguments
        // reports the same rule, ArgumentAuthority, with every fact as a located SEM125.
        let capsuleBody = bodyFacts.CapsuleBody
        let writeToken = bodyFacts.WriteToken

        let rec rootPlace (value: HirExpression) : (LocalId * ArgumentProjection list) option =
            match value.Kind with
            | HirLocal local -> Some(local, [])
            | HirField(receiver, field) ->
                rootPlace receiver
                |> Option.map (fun (local, projected) -> local, projected @ [ ArgumentField field ])
            | HirBinary(receiver, HirFixedArrayIndex, index) ->
                let known =
                    match index.Kind with
                    | HirUnsignedConstant value -> Some value
                    | _ -> None

                rootPlace receiver
                |> Option.map (fun (local, projected) -> local, projected @ [ ArgumentIndex known ])
            | HirUnary(HirViewRead, receiver) -> rootPlace receiver
            | HirErasedPack(_, _, packed) -> rootPlace packed
            | _ -> None

        // Unknown indices overlap conservatively; unequal known indices are disjoint.
        let overlaps
            ((left: LocalId), (leftPath: ArgumentProjection list))
            ((right: LocalId), (rightPath: ArgumentProjection list))
            =
            let shared = min leftPath.Length rightPath.Length

            left = right
            && List.zip (List.take shared leftPath) (List.take shared rightPath)
               |> List.forall (function
                   | ArgumentIndex left, ArgumentIndex right -> left.IsNone || right.IsNone || left = right
                   | left, right -> left = right)

        let authorityConflict (values: HirExpression list) =
            if not capsuleBody then
                None
            else
                values
                |> List.indexed
                |> List.choose (fun (index, argument) ->
                    match argument.Kind with
                    // A Look of an unbounded type parameter is deferred to MIR's check of each
                    // materialized instance at the consumer (BP-R173, ruling PP-16): a Copy
                    // instance passes a copy, any other is SEM125 there.
                    | HirPass(_, Look, _, _, passed) when unboundTypeParameter context passed.Type -> None
                    | HirPass(_, mode, retires, _, passed) ->
                        rootPlace passed
                        |> Option.map (fun place ->
                            ({ Place = place
                               Authority =
                                 ArgumentAuthority.lent
                                     (writeToken passed.Type)
                                     (isCopy passed.Type)
                                     false
                                     mode
                                     retires
                               Created = false
                               Carried = false
                               Transient = false
                               Argument = index }
                            : ArgumentAuthorityFact<LocalId * ArgumentProjection list>))
                    | _ -> None)
                |> ArgumentAuthority.firstConflict overlaps
                |> Option.map (fun _ -> "HIR027 conflicting call authority")

        // Argument checking starts after any separately evaluated receiver/index.
        // Capturing the enclosing state here would resurrect owners consumed by
        // those expressions before the payload is checked.
        let arguments available (values: HirExpression list) =
            match authorityConflict values with
            | Some problem -> Error problem
            | None ->
                values
                |> List.fold
                    (fun state (argument: HirExpression) ->
                        state
                        |> Result.bind (fun available ->
                            match argument.Kind with
                            | HirPass(_, mode, retires, _, passed) ->
                                let retiringOwner =
                                    match passed.Kind with
                                    | HirLocal local -> Some local
                                    | _ -> singleFieldRoot passed

                                ownershipExpression deferred required locals available passed
                                |> Result.bind (fun available ->
                                    match mode, retires, passed.Kind, retiringOwner with
                                    | Take, true, _, Some local -> retireOwnedLocal available local
                                    // A non-retiring Take of a Copy value copies it: a read.
                                    | Take, false, _, _ when isCopy passed.Type -> Ok available
                                    | Take, false, HirLocal _, _ -> Error "HIR027 implicit Take requires Copy"
                                    | Take, false, HirField _, _ when
                                        HirExpressionVerification.freshProjection
                                            dispositionCopy
                                            writeToken
                                            isMustDrop
                                            passed
                                        ->
                                        Ok available
                                    | Take, _, HirField _, _ -> Error "HIR027 field Take requires place analysis"
                                    | Take, true, _, _ -> Error "HIR027 retiring Take requires a local"
                                    | Look, true, _, _
                                    | Change, true, _, _ -> Error "HIR027 non-Take argument retires"
                                    | _ -> Ok available)
                            | _ -> Error "HIR027 call argument has no passing form"))
                    (Ok available)

        match expression.Kind with
        | HirLocal local when available.Contains local -> Ok available
        | HirLocal _ -> Error "HIR027 use of retired local"
        | HirBlockValue(statements, tail) ->
            verifyOwnershipStatementsWithFacts bodyFacts deferred required required locals available statements
            |> Result.bind (fun (inner, available) -> ownershipExpression deferred required inner available tail)
            |> Result.map (Set.intersect (locals |> Map.keys |> Set.ofSeq))
        | HirTransfer(retires, _, operand) ->
            ownershipExpression deferred required locals available operand
            |> Result.bind (fun available ->
                // Nested matches (decision HS6): a guarded tuple match compiles to a decision tree
                // with a match-failure node that embeds the checkout path.
                if retires then
                    match operand.Kind with
                    | HirLocal local when not (isCopy operand.Type) -> retireOwnedLocal available local
                    | _ ->
                        singleFieldRoot operand
                        |> Option.map (retireOwnedLocal available)
                        |> Option.defaultValue (Error "HIR027 invalid storage transfer")
                else
                    // A transfer that leaves a borrowed place live copies its value: a place of a
                    // type parameter under a Look or Change parameter is copied only under
                    // `requires T: Copy` (decision GC4). Owned roots move through retirement.
                    match operand.Kind with
                    | HirLocal _
                    | HirField _ when borrowedRoot operand && unboundTypeParameter context operand.Type ->
                        Error
                            "HIR027 a non-retiring transfer copies a place of a type parameter that is not bound Copy"
                    | _ -> Ok available)
        | HirOpaquePack(_, operand)
        | HirErasedPack(_, _, operand) -> ownershipExpression deferred required locals available operand
        | HirCall(_, _, failure, values) ->
            arguments available values
            |> Result.bind (fun available ->
                match failure with
                | Some(HirPropagate _) when not (Set.intersect (exitRequired ()) available |> Set.isEmpty) ->
                    Error "HIR046 fallible Take owner escapes call failure"
                | _ -> Ok available)
        | HirCallableCall(callable, _, failure, values) ->
            arguments available (callable :: values)
            |> Result.bind (fun available ->
                match failure with
                | Some(HirPropagate _) when not (Set.intersect (exitRequired ()) available |> Set.isEmpty) ->
                    Error "HIR046 fallible Take owner escapes callable failure"
                | _ -> Ok available)
        | HirBoxCreate(_, failure, values) ->
            (match Map.tryFind expression.Type typeDefinitions, values with
             | Some { Kind = HirOwnedArray _ },
               [ count; allocator; discharge; { Kind = HirCall(_, None, None, captures) } ] ->
                 arguments available ([ count; allocator; discharge ] @ captures)
             | _ -> arguments available values)
            |> Result.bind (fun available ->
                match failure with
                | HirPropagate _ when not (Set.intersect (exitRequired ()) available |> Set.isEmpty) ->
                    Error "HIR046 fallible Take owner escapes allocation failure"
                | _ -> Ok available)
        | HirListReserve(receiver, additional, _) ->
            ownershipExpression deferred required locals available receiver
            |> Result.bind (fun available -> ownershipExpression deferred required locals available additional)
        | HirListAdd(_, receiver, value, _, _, _, _) ->
            ownershipExpression deferred required locals available receiver
            |> Result.bind (fun after -> arguments after [ value ])
        | HirSmallListSet(receiver, index, value, _, _, _, _) ->
            ownershipExpression deferred required locals available receiver
            |> Result.bind (fun available -> ownershipExpression deferred required locals available index)
            |> Result.bind (fun after -> arguments after [ value ])
        | HirInterfaceCall(_, _, _, _, failure, values, _) ->
            arguments available values
            |> Result.bind (fun available ->
                match failure with
                | Some(HirPropagate _) when not (Set.intersect (exitRequired ()) available |> Set.isEmpty) ->
                    Error "HIR046 fallible Take owner escapes interface-call failure"
                | _ -> Ok available)
        | HirUnary(HirOwnedArrayFromList, operand) -> arguments available [ operand ]
        | HirPass _ -> Error "HIR027 passing form outside call"
        | HirUnary(HirNot, operand) ->
            ownershipExpression deferred required locals available operand
            |> Result.bind (fun after ->
                verifyCondition locals operand
                |> Result.bind (fun conditionLocals ->
                    if
                        conditionLocals
                        |> Map.exists (fun local (typeId, _) -> not (locals.ContainsKey local) && isMustDrop typeId)
                    then
                        Error "HIR046 negation discards an owning condition binding"
                    else
                        Ok after))
        | HirUnary(_, operand)
        | HirField(operand, _) -> ownershipExpression deferred required locals available operand
        | HirBinary(left, (HirListAddReserved | HirViewSet | HirViewReplace), right) ->
            ownershipExpression deferred required locals available left
            |> Result.bind (fun after -> arguments after [ right ])
        | HirBinary(left, (HirAnd | HirOr as operation), right) ->
            ownershipExpression deferred required locals available left
            |> Result.bind (fun initial ->
                let rightLocals =
                    if operation = HirAnd then
                        verifyCondition locals left |> Result.defaultValue locals
                    else
                        locals

                let introduced =
                    rightLocals
                    |> Map.toSeq
                    |> Seq.map fst
                    |> Set.ofSeq
                    |> Set.filter (fun local -> not (Map.containsKey local locals))

                let introducedOwners =
                    introduced |> Set.filter (fun local -> isMustDrop (fst rightLocals[local]))

                let discardedConditionOwners condition =
                    verifyCondition locals condition
                    |> Result.map (
                        Map.exists (fun local (typeId, _) -> not (locals.ContainsKey local) && isMustDrop typeId)
                    )

                let discarded =
                    if operation = HirOr then
                        discardedConditionOwners left
                        |> Result.bind (fun left -> discardedConditionOwners right |> Result.map ((||) left))
                    else
                        Ok false

                discarded
                |> Result.bind (fun discarded ->
                    if discarded then
                        Error "HIR046 disjunction discards an owning condition binding"
                    else
                        ownershipExpression
                            deferred
                            (Set.union required introducedOwners)
                            rightLocals
                            (Set.union initial introduced)
                            right)
                |> Result.bind (fun after ->
                    if expressionStops right then
                        Ok initial
                    elif
                        conditionCanReturn false right
                        && not (Set.intersect introducedOwners after |> Set.isEmpty)
                    then
                        Error "HIR046 owning condition binding escapes the false edge"
                    else
                        joinOwnership required initial after))
        | HirBinary(left, _, right) ->
            ownershipExpression deferred required locals available left
            |> Result.bind (fun available -> ownershipExpression deferred required locals available right)
        | HirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
        | HirFixedArray values -> values |> fold (Ok available)
        | HirFixedArrayRepeat(value, _) -> ownershipExpression deferred required locals available value
        | HirSumCase(_, _, values) -> values |> fold (Ok available)
        // The structured scope primitive's operands are evaluated in order; its body and
        // discharge are retiring transfers of the trusted wrapper's parameters (a
        // `must_drop` body is a MustDrop owner the transfer consumes, CE7).
        | HirStructuredCallbackScope(_, values) -> values |> fold (Ok available)
        | HirIs(subject, _, _, _, _) -> ownershipExpression deferred required locals available subject
        | HirMatch(subject, _, arms, _) ->
            let borrowedLocals =
                HirExpressionVerification.borrowedPatternLocalsWithFacts context verifyingBody

            let borrowedSubject =
                expressionRoot subject |> Option.exists borrowedLocals.Contains

            (if
                 borrowedSubject
                 && (arms
                     |> List.exists (fun arm -> HirExpressionVerification.patternHasTake arm.Pattern))
             then
                 Error "HIR027 a borrowed match subject cannot give explicit Take authority"
             else
                 ownershipExpression deferred required locals available subject)
            |> Result.bind (fun initial ->
                match subject.Kind with
                | HirLocal local when not (isCopy subject.Type) ->
                    let observesAggregate =
                        Map.tryFind subject.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            (match definition.Kind with
                             | HirStruct
                             | HirUnion
                             | HirFailureSet _
                             | HirTuple _ -> true
                             | _ -> false)
                            && not (
                                arms
                                |> List.forall (fun arm -> consumesCompleteOwner None subject.Type arm.Pattern)
                            ))

                    // A match through a view (a BA10 exclusive alias matched in place) lends
                    // its bindings out of the viewed place; the view itself stays.
                    let throughView =
                        match Map.tryFind subject.Type typeDefinitions |> Option.map _.Kind with
                        | Some(HirView _)
                        | Some(HirMutView _) -> true
                        | _ -> false

                    if observesAggregate || throughView || borrowedSubject then
                        Ok initial
                    else
                        retireOwnedLocal initial local
                | _ -> Ok initial)
            |> Result.bind (fun initial ->
                let outer = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                // `match true { true if c => a, _ => b }` (a value `if`): the condition runs
                // once before either value, so it may retire outer locals, and the second
                // value starts from the condition's state; a match guard may not retire.
                let valueIf = (HirValueIf.tryParts subject arms).IsSome

                let conditionState = ref None

                arms
                |> List.mapi (fun index arm ->
                    let start =
                        match conditionState.Value with
                        | Some(after: Set<LocalId>) when valueIf && index = 1 -> Set.intersect after initial
                        | _ -> initial

                    verifyPattern subject.Type locals arm.Pattern
                    |> Result.bind (fun armLocals ->
                        let armLocalIds = armLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                        let addedArmLocals =
                            Set.difference armLocalIds (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)

                        let armAvailable = Set.union start addedArmLocals

                        let armOwners =
                            addedArmLocals
                            |> Set.filter (fun local ->
                                not (borrowedLocals.Contains local)
                                && (Map.tryFind local armLocals
                                    |> Option.exists (fun (typeId, _) -> isMustDrop typeId)))

                        let afterCondition =
                            match arm.Condition with
                            | Some condition ->
                                if not (negatedPatternLocalsInExpression condition |> List.distinct).IsEmpty then
                                    Error "HIR019 negated is bindings require a standalone if without else"
                                else
                                    ownershipExpression
                                        deferred
                                        (Set.union required armOwners)
                                        armLocals
                                        armAvailable
                                        condition
                                    |> Result.bind (fun available ->
                                        verifyCondition armLocals condition
                                        |> Result.map (fun conditionLocals ->
                                            let conditionLocalIds =
                                                conditionLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                            Set.union available (Set.difference conditionLocalIds armLocalIds)))
                            | None -> Ok armAvailable

                        let valueLocals =
                            match arm.Condition with
                            | Some condition -> verifyCondition armLocals condition |> Result.defaultValue armLocals
                            | _ -> armLocals

                        let armOwners =
                            valueLocals
                            |> Map.toSeq
                            |> Seq.choose (fun (local, (typeId, _)) ->
                                if
                                    not (locals.ContainsKey local)
                                    && not (borrowedLocals.Contains local)
                                    && isMustDrop typeId
                                then
                                    Some local
                                else
                                    None)
                            |> Set.ofSeq

                        if valueIf && index = 0 then
                            conditionState.Value <- Result.toOption afterCondition

                        afterCondition
                        |> Result.bind (fun afterCondition ->
                            if not valueIf && not (Set.isSubset armAvailable afterCondition) then
                                Error "HIR027 match condition retires a pattern or outer local"
                            else
                                ownershipExpression
                                    deferred
                                    (Set.union required armOwners)
                                    valueLocals
                                    afterCondition
                                    arm.Value
                                |> Result.bind (fun after ->
                                    if
                                        expressionStops arm.Value
                                        || (arm.Condition |> Option.exists expressionStops)
                                    then
                                        Ok None
                                    else
                                        let outgoing =
                                            match arm.Value.Kind with
                                            | HirLocal local
                                            | HirTransfer(false, _, { Kind = HirLocal local }) when
                                                not (isCopy arm.Value.Type)
                                                ->
                                                Set.remove local after
                                            | _ -> after

                                        if Set.intersect armOwners outgoing |> Set.isEmpty then
                                            Ok(Some(Set.intersect outer outgoing))
                                        else
                                            Error "HIR046 MustDrop match payload escapes its arm"))))
                |> List.fold
                    (fun state arm ->
                        state
                        |> Result.bind (fun joined ->
                            arm
                            |> Result.bind (function
                                | None -> Ok joined
                                | Some available ->
                                    match joined with
                                    | None -> Ok(Some available)
                                    | Some previous -> joinOwnership required previous available |> Result.map Some)))
                    (Ok(None: Set<LocalId> option))
                |> Result.bind (function
                    | Some available -> Ok available
                    | None -> Ok initial))
        | HirFail(_, value, _, failure) ->
            ownershipExpression deferred required locals available value
            |> Result.bind (fun after ->
                match value.Kind with
                | HirLocal local when not (isCopy value.Type) -> retireOwnedLocal after local
                | _ -> Ok after)
            |> Result.bind (fun available ->
                if
                    failure = HirCapture
                    || (Set.intersect (exitRequired ()) available |> Set.isEmpty)
                then
                    Ok available
                else
                    Error "HIR046 MustDrop parameter escapes failure")
        | HirPanic ->
            if Set.intersect (mustDropRequired ()) available |> Set.isEmpty then
                Ok available
            else
                Error "HIR046 MustDrop parameter escapes panic"
        | HirCatch(value, errorLocal, handler, _) ->
            let success, failures =
                captureOwnership required (fun () -> ownershipExpression deferred required locals available value)

            success
            |> Result.bind (fun afterValue ->
                let failure =
                    match failures with
                    | [] -> Ok afterValue
                    | first :: rest ->
                        rest
                        |> List.fold
                            (fun state next -> state |> Result.bind (fun state -> joinOwnership required state next))
                            (Ok first)

                failure
                |> Result.bind (fun failure ->
                    match capturedFailure value with
                    | Some failureType ->
                        ownershipExpression
                            deferred
                            required
                            (Map.add errorLocal (failureType, false) locals)
                            (Set.add errorLocal failure)
                            handler
                        |> Result.bind (fun afterHandler ->
                            if expressionStops handler then
                                Ok afterValue
                            else
                                joinOwnership required afterValue (Set.remove errorLocal afterHandler))
                    | _ -> Error "HIR030 catch requires one captured failure edge"))
        | HirAttempt(value, _, _, _, _) ->
            let success, failures =
                captureOwnership required (fun () -> ownershipExpression deferred required locals available value)

            failures
            |> List.fold
                (fun state failure -> state |> Result.bind (fun state -> joinOwnership required state failure))
                success
        | HirTryResult(value, _, _, _, _, _, _, _) ->
            ownershipExpression deferred required locals available value
            |> Result.bind (fun available ->
                if dispositionCopy value.Type then
                    Ok available
                else
                    expressionRoot value
                    |> Option.map (retireOwnedLocal available)
                    |> Option.defaultValue (Ok available))
        | HirAwait(_, value) -> ownershipExpression deferred required locals available value
        | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> arguments available
        | _ -> Ok available


    and ownershipStops statement = statementDiverges statement
    and ownershipSequenceStops statements = sequenceDiverges statements


    and singleFieldOwnerWithFacts
        (context: HirBodyVerificationContext)
        (cleanupOwner: (TypeId * LocalId) option)
        (opaqueRepresentationTakes: Set<TypeId * FieldId>)
        (takeParameterLocals: Set<LocalId>)
        allowTakeParameter
        (expression: HirExpression)
        =
        let typeDefinitions = context.TypeDefinitions
        let isCopy = isCopyWithFacts (context)

        match expression.Kind with
        | HirField({ Kind = HirLocal owner
                     Type = ownerType },
                   field) ->
            Map.tryFind ownerType typeDefinitions
            |> Option.bind (fun definition ->
                definition.Fields
                |> List.tryFind (fun owned -> owned.FieldId = field)
                |> Option.filter (fun _ ->
                    ((not (context.ExactCleanupOwners.Contains ownerType)
                      || cleanupOwner = Some(ownerType, owner))
                     || (allowTakeParameter
                         && takeParameterLocals.Contains owner
                         && opaqueRepresentationTakes.Contains(ownerType, field)))
                    && (definition.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> isCopy candidate.Type)))
                |> Option.map (fun _ -> owner))
        | _ -> None


    and captureCleanupWithFacts (cleanupState: HirCleanupState) action =
        let previous = cleanupState.FailureStates
        let states = ResizeArray()
        cleanupState.FailureStates <- Some states
        let result = action ()
        cleanupState.FailureStates <- previous
        result, Seq.toList states


    and cleanupOwnerUsedWithFacts
        (context: HirBodyVerificationContext)
        (state: Map<CleanupId, LocalId>)
        (expression: HirExpression)
        =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions
        let cleanupOwnerUsed = cleanupOwnerUsedWithFacts (context)

        let dispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let any values =
            values |> List.exists (cleanupOwnerUsed state)

        // The question is ownership: does the value hold an armed cleanup owner itself?
        // A view derived from the owner (a method or field result, a match over it) is a
        // borrow, and the borrow check owns its escape (SEM351 at MIR); it is not an HIR
        // invariant the binder guarantees, so it is not checked here.
        match expression.Kind with
        | HirLocal local -> state |> Map.exists (fun _ owner -> owner = local)
        // A call result is a fresh value: the owner reaches it only through a Take pass,
        // which either disarms the cleanup or is rejected by the pass check above.
        | HirCall _
        | HirInterfaceCall _ -> false
        | HirBoxCreate(_, _, values)
        | HirSumCase(_, _, values) -> any values
        | HirTransfer(_, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirPass(_, _, _, _, value) -> cleanupOwnerUsed state value
        | HirField(value, _) -> not (dispositionCopy expression.Type) && cleanupOwnerUsed state value
        // FromList and Box.IntoInner consume their operand; every other unary operation
        // reads its operand and produces a fresh value (an Upgrade or Retain claim, a
        // length, a view).
        | HirUnary((HirOwnedArrayFromList | HirBoxIntoInner), value) -> cleanupOwnerUsed state value
        | HirUnary _
        | HirIs _
        | HirBinary _ -> false
        | HirProduct(_, fields) -> fields |> List.exists (snd >> cleanupOwnerUsed state)
        | HirFixedArray values -> values |> List.exists (cleanupOwnerUsed state)
        | HirFixedArrayRepeat(value, _) -> cleanupOwnerUsed state value
        // The result holds the subject's ownership only through an arm's pattern binding; an
        // arm that only tests the subject (a wildcard, a literal, a binding-free case) yields
        // its own value, checked as an arm value.
        | HirMatch(subject, _, arms, _) ->
            not (dispositionCopy expression.Type)
            && (arms
                |> List.exists (fun arm -> not (HirFacts.patternLocals arm.Pattern).IsEmpty))
            && cleanupOwnerUsed state subject
            || (arms
                |> List.exists (fun arm ->
                    (arm.Condition |> Option.exists (cleanupOwnerUsed state))
                    || cleanupOwnerUsed state arm.Value))
        | HirFail(_, value, _, _)
        | HirTryResult(value, _, _, _, _, _, _, _)
        | HirAttempt(value, _, _, _, _) -> cleanupOwnerUsed state value
        | HirCatch(value, _, handler, _) -> cleanupOwnerUsed state value || cleanupOwnerUsed state handler
        // A value block yields its tail.
        | HirBlockValue(_, tail) -> cleanupOwnerUsed state tail
        | _ -> false


    and verifyCleanupExpressionWithFacts
        (context: HirBodyVerificationContext, cleanupState: HirCleanupState)
        state
        expression
        =
        let hasCapturedExit = hasCapturedExit

        let verifyCleanupExpressionCore =
            verifyCleanupExpressionCoreWithFacts (context, cleanupState)

        verifyCleanupExpressionCore state expression
        |> Result.map (fun after ->
            if hasCapturedExit expression then
                cleanupState.FailureStates |> Option.iter (fun states -> states.Add after)

            after)


    and verifyCleanupExpressionCoreWithFacts
        (context: HirBodyVerificationContext, cleanupState: HirCleanupState)
        (state: Map<CleanupId, LocalId>)
        (expression: HirExpression)
        =
        let captureCleanup = captureCleanupWithFacts (cleanupState)
        let cleanupOwnerUsed = cleanupOwnerUsedWithFacts (context)

        let singleFieldOwner allowTakeParameter expression =
            singleFieldOwnerWithFacts
                context
                cleanupState.CurrentCleanupOwner
                cleanupState.OpaqueRepresentationTakes
                cleanupState.TakeParameterLocals
                allowTakeParameter
                expression

        let completeCleanupOwnerCarrier =
            HirTypes.completeCleanupOwnerProductCarrierWithFacts (
                context.Builtins,
                context.ExactCleanupOwners,
                context.FixedArrays,
                context.TypeDefinitions,
                context.CopyBoundTypes
            )

        let verifyCleanupExpression =
            verifyCleanupExpressionWithFacts (context, cleanupState)

        let many state values =
            values
            |> List.fold
                (fun result value -> result |> Result.bind (fun state -> verifyCleanupExpression state value))
                (Ok state)

        match expression.Kind with
        | HirTransfer(retires, cleanup, transferred) ->
            verifyCleanupExpression state transferred
            |> Result.bind (fun state ->
                let owner =
                    match transferred.Kind with
                    | HirLocal owner -> Some owner
                    | _ -> singleFieldOwner cleanup.IsNone transferred

                match retires, cleanup, owner with
                | true, Some cleanupId, Some owner when Map.tryFind cleanupId state = Some owner ->
                    Ok(Map.remove cleanupId state)
                | true, None, Some owner when state |> Map.exists (fun _ active -> active = owner) ->
                    Error "HIR047 active cleanup owner transfers without disarm"
                | true, None, Some _ -> Ok state
                | true, Some _, _ -> Error "HIR047 invalid cleanup transfer disarm"
                | false, None, _ -> Ok state
                | _ -> Error "HIR047 invalid storage transfer")
        | HirOpaquePack(_, transferred)
        | HirErasedPack(_, _, transferred) -> verifyCleanupExpression state transferred
        | HirPass(_, mode, retires, cleanup, passed) ->
            verifyCleanupExpression state passed
            |> Result.bind (fun state ->
                let owner =
                    match passed.Kind with
                    | HirLocal local -> Some local
                    | _ -> singleFieldOwner cleanup.IsNone passed

                match mode, retires, cleanup, owner with
                | Take, true, Some cleanupId, Some owner when Map.tryFind cleanupId state = Some owner ->
                    Ok(Map.remove cleanupId state)
                | Take, true, None, Some owner when state |> Map.exists (fun _ active -> active = owner) ->
                    Error "HIR047 active cleanup owner retires without disarm"
                | Take, true, Some _, _
                | _, _, Some _, _ -> Error "HIR047 invalid cleanup disarm"
                | _ -> Ok state)
        | HirBlockValue(statements, tail) ->
            verifyCleanupStatementsWithFacts (context, cleanupState) state statements
            |> Result.bind (fun inner ->
                // An owner armed inside the block is cleaned up when the block ends,
                // so the block cannot yield it.
                let blockOwned =
                    inner |> Map.filter (fun cleanup _ -> not (Map.containsKey cleanup state))

                if cleanupOwnerUsedWithFacts context blockOwned tail then
                    Error "HIR047 value block yields an owner whose cleanup ends with the block"
                else
                    verifyCleanupExpression inner tail)
            |> Result.map (Map.filter (fun cleanup _ -> Map.containsKey cleanup state))
        | HirCall(_, _, _, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _)
        | HirSumCase(_, _, values) -> many state values
        | HirCallableCall(callable, _, _, values) -> many state (callable :: values)
        | HirListReserve(receiver, additional, _) -> many state [ receiver; additional ]
        | HirListAdd(_, receiver, value, _, _, _, _) -> many state [ receiver; value ]
        | HirSmallListSet(receiver, index, value, _, _, _, _) -> many state [ receiver; index; value ]
        | HirClosedThunk(_, captures, _, _) -> many state (captures |> List.map snd)
        | HirUnary(_, value)
        | HirField(value, _)
        | HirIs(value, _, _, _, _)
        | HirAwait(_, value) -> verifyCleanupExpression state value
        | HirBinary(left, (HirAnd | HirOr), right) ->
            verifyCleanupExpression state left
            |> Result.bind (fun initial ->
                verifyCleanupExpression initial right
                |> Result.bind (fun after ->
                    if expressionStops right || initial = after then
                        Ok initial
                    else
                        Error "HIR047 short-circuit conditionally disarms cleanup"))
        | HirBinary(left, _, right) ->
            verifyCleanupExpression state left
            |> Result.bind (fun state -> verifyCleanupExpression state right)
        | HirProduct(_, fields) ->
            match completeCleanupOwnerCarrier expression with
            | Some(carrierField, owner, cleanup, transferred) ->
                fields
                |> List.fold
                    (fun result (field, value) ->
                        result
                        |> Result.bind (fun state ->
                            if field <> carrierField then
                                verifyCleanupExpression state value
                            else
                                verifyCleanupExpression state transferred
                                |> Result.bind (fun state ->
                                    match cleanup with
                                    | Some cleanupId when Map.tryFind cleanupId state = Some owner ->
                                        Ok(Map.remove cleanupId state)
                                    | None when state |> Map.exists (fun _ active -> active = owner) ->
                                        Error "HIR047 active cleanup owner transfers without disarm"
                                    | None -> Ok state
                                    | Some _ -> Error "HIR047 invalid cleanup transfer disarm")))
                    (Ok state)
            | None -> many state (fields |> List.map snd)
        | HirFixedArray values -> many state values
        | HirFixedArrayRepeat(value, _) -> verifyCleanupExpression state value
        | HirMatch(subject, _, arms, _) ->
            // A value `if` condition is an ordinary condition: both branches start from
            // its state, as for a statement `if`. A match guard may not disarm.
            let branches initial =
                match HirValueIf.tryParts subject arms with
                | Some(condition, yes, no) ->
                    verifyCleanupExpression initial condition
                    |> Result.map (fun afterCondition ->
                        [ yes.Value; no.Value ]
                        |> List.map (fun value ->
                            verifyCleanupExpression afterCondition value
                            |> Result.map (fun state ->
                                if expressionStops value || expressionStops condition then
                                    None
                                else
                                    Some state)))
                | None ->
                    arms
                    |> List.map (fun arm ->
                        let condition =
                            arm.Condition
                            |> Option.map (verifyCleanupExpression initial)
                            |> Option.defaultValue (Ok initial)

                        condition
                        |> Result.bind (fun condition ->
                            if condition <> initial then
                                Error "HIR047 match guard conditionally disarms cleanup"
                            else
                                verifyCleanupExpression initial arm.Value
                                |> Result.map (fun value ->
                                    if
                                        expressionStops arm.Value || (arm.Condition |> Option.exists expressionStops)
                                    then
                                        None
                                    else
                                        Some value)))
                    |> Ok

            verifyCleanupExpression state subject
            |> Result.bind (fun initial ->
                branches initial
                |> Result.bind (fun branches ->
                    branches
                    |> List.fold
                        (fun joined next ->
                            joined
                            |> Result.bind (fun joined ->
                                next
                                |> Result.bind (function
                                    | None -> Ok joined
                                    | Some state ->
                                        match joined with
                                        | None -> Ok(Some state)
                                        | Some previous when previous = state -> Ok joined
                                        | _ -> Error "HIR047 match arms have different cleanup")))
                        (Ok None)
                    |> Result.map (Option.defaultValue initial)))
        | HirCatch(value, _, handler, _) ->
            let success, failures =
                captureCleanup (fun () -> verifyCleanupExpression state value)

            success
            |> Result.bind (fun valueState ->
                let failureState = failures |> List.tryHead |> Option.defaultValue valueState

                if failures |> List.exists ((<>) failureState) then
                    Error "HIR047 captured failure edges have different cleanup"
                else
                    verifyCleanupExpression failureState handler
                    |> Result.bind (fun handlerState ->
                        if not (expressionStops handler) && handlerState <> valueState then
                            Error "HIR047 catch handler conditionally disarms cleanup"
                        else
                            Ok valueState))
        | HirFail(_, value, _, _) ->
            verifyCleanupExpression state value
            |> Result.bind (fun after ->
                if cleanupOwnerUsed after value then
                    Error "HIR047 active cleanup owner escapes failure"
                else
                    Ok after)
        | HirTryResult(value, _, _, _, _, _, _, _) -> verifyCleanupExpression state value
        | HirAttempt(value, _, _, _, _) ->
            let success, failures =
                captureCleanup (fun () -> verifyCleanupExpression state value)

            success
            |> Result.bind (fun after ->
                if failures |> List.exists ((<>) after) then
                    Error "HIR047 attempt conditionally disarms cleanup"
                else
                    Ok after)
        | _ -> Ok state


    and verifyCleanupStatementsWithFacts
        (context: HirBodyVerificationContext, cleanupState: HirCleanupState)
        state
        statements
        =
        let cleanupOwnerUsed = cleanupOwnerUsedWithFacts (context)
        let isNever = HirTypes.isNeverWithFacts (context.Program, context.TypeDefinitions)
        let ownershipSequenceStops = sequenceDivergesWithFacts isNever
        let ownershipStops = statementDivergesWithFacts isNever

        let verifyCleanupExpression =
            verifyCleanupExpressionWithFacts (context, cleanupState)

        let verifyCleanupStatements =
            verifyCleanupStatementsWithFacts (context, cleanupState)

        let scoped initial result =
            result
            |> Result.map (fun state -> state |> Map.filter (fun cleanupId _ -> Map.containsKey cleanupId initial))

        // One statement from the cleanup state before it: the state after it.
        let next state statement =
            match statement with
            | HirUse(cleanupId, local, _, value, _) ->
                verifyCleanupExpression state value
                |> Result.bind (fun state ->
                    if
                        Map.containsKey cleanupId state
                        || state |> Map.exists (fun _ owner -> owner = local)
                    then
                        Error "HIR047 duplicate cleanup registration"
                    else
                        Ok(Map.add cleanupId local state))
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> verifyCleanupExpression state value
            | HirFieldAssignment(target, value, _) ->
                verifyCleanupExpression state target
                |> Result.bind (fun state -> verifyCleanupExpression state value)
            | HirReturn(_, value, _) ->
                verifyCleanupExpression state value
                |> Result.bind (fun after ->
                    if cleanupOwnerUsed after value then
                        Error "HIR047 active cleanup owner escapes return"
                    else
                        Ok after)
            | HirIf(condition, yes, no, _) ->
                verifyCleanupExpression state condition
                |> Result.bind (fun afterCondition ->
                    verifyCleanupStatements afterCondition yes
                    |> scoped afterCondition
                    |> Result.bind (fun afterTrue ->
                        verifyCleanupStatements afterCondition no
                        |> scoped afterCondition
                        |> Result.bind (fun afterFalse ->
                            match ownershipSequenceStops yes, ownershipSequenceStops no with
                            | true, false -> Ok afterFalse
                            | false, true -> Ok afterTrue
                            | false, false when afterTrue = afterFalse -> Ok afterTrue
                            | false, false -> Error "HIR047 cleanup state differs across branch"
                            | true, true -> Ok afterCondition)))
            | HirWhile(condition, body, _) ->
                verifyCleanupExpression state condition
                |> Result.bind (fun afterCondition ->
                    verifyCleanupStatements afterCondition body
                    |> scoped afterCondition
                    |> Result.bind (fun afterBody ->
                        if afterCondition = state && afterBody = state then
                            Ok state
                        else
                            Error "HIR047 loop disarms cleanup"))
            | HirLoop(body, _) ->
                verifyCleanupStatements state body
                |> scoped state
                |> Result.bind (fun after ->
                    if after = state then
                        Ok state
                    else
                        Error "HIR047 loop disarms cleanup")
            | HirDefer(_, _, captures, _) ->
                if
                    captures
                    |> List.forall (fun (local, mode, _, cleanup) ->
                        let active = state |> Map.toSeq |> Seq.tryFind (fun (_, owner) -> owner = local)

                        match mode, cleanup, active with
                        | Take, Some cleanupId, Some(activeId, _) -> cleanupId = activeId
                        | Take, None, None -> true
                        | Look, None, _
                        | Change, None, _ -> true
                        | _ -> false)
                then
                    Ok state
                else
                    Error "HIR047 invalid deferred cleanup capture"
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> verifyCleanupStatements state body |> scoped state
            | _ -> Ok state

        // One loop with the cleanup state as its variable (T1.10: the stack depth does not
        // grow with the statement count). A defer's Take captures disarm their cleanups in
        // the state the sequence reports; removing all of them once at the end equals
        // removing each defer's own from the state after the statements that follow it.
        let mutable state = state
        let mutable remaining = statements
        let mutable deferredDisarms = []
        let mutable outcome = None

        while outcome.IsNone do
            match remaining with
            | [] -> outcome <- Some(Ok state)
            | statement :: rest ->
                match next state statement with
                | Error problem -> outcome <- Some(Error problem)
                | Ok next ->
                    match statement with
                    | HirDefer(_, _, captures, _) ->
                        for _, mode, _, cleanup in captures do
                            match mode, cleanup with
                            | Take, Some cleanupId -> deferredDisarms <- cleanupId :: deferredDisarms
                            | _ -> ()
                    | _ -> ()

                    if ownershipStops statement then
                        outcome <- Some(Ok next)
                    else
                        state <- next
                        remaining <- rest

        let deferredDisarms = deferredDisarms

        outcome.Value
        |> Result.map (fun after ->
            deferredDisarms
            |> List.fold (fun state cleanupId -> Map.remove cleanupId state) after)


    and verifyOwnershipStatementsWithFacts
        (bodyFacts: HirOwnershipBody)
        deferred
        required
        loopRequired
        locals
        available
        statements
        =
        let context = bodyFacts.Context
        let borrowedNonCopyParameters = bodyFacts.BorrowedNonCopyParameters
        let changeNonCopyParameters = bodyFacts.ChangeNonCopyParameters
        let verifyingBody = bodyFacts.VerifyingBody
        let isMustDrop = bodyFacts.IsMustDrop
        let joinOwnership = joinOwnership
        let isCopy = bodyFacts.IsCopy
        let ownershipExpression = ownershipExpressionWithFacts bodyFacts
        let isNever = bodyFacts.IsNever
        let expressionStops = expressionStopsWithFacts isNever
        let ownershipSequenceStops = sequenceDivergesWithFacts isNever
        let ownershipStops = statementDivergesWithFacts isNever

        // A loop body that always leaves the function (return, fail, panic) never reaches its
        // backedge or its exit, so what it retires does not bind the next iteration. A
        // `continue` or `break` of this loop does reach them; nested loops keep their own.
        let leavesLoop body =
            // An exit of this loop anywhere, including inside value blocks and while
            // conditions (SE-W1); nested loop bodies own their exits.
            let rec continues statement =
                match statement with
                | HirContinue _
                | HirBreak _ -> true
                | HirDefer _ -> false
                | HirWhile(condition, _, _) -> continuesIn (HirPart.Expression condition)
                | HirLoop _
                | HirAwaitFor _ -> false
                | HirIf _
                | HirBlock _
                | HirLocalDeclaration _
                | HirAssignment _
                | HirExpressionStatement _
                | HirReturn _
                | HirUse _
                | HirFieldAssignment _ -> HirExpression.statementParts statement |> List.exists continuesIn

            and continuesIn part =
                match part with
                | HirPart.Statement statement -> continues statement
                | HirPart.Expression expression -> HirExpression.parts expression |> List.exists continuesIn

            ownershipSequenceStops body && not (List.exists continues body)

        let retireOwnedLocal =
            retireOwnedLocalWithFacts (bodyFacts.BorrowedOwnershipLocals, verifyingBody)

        let verifyCondition = bodyFacts.VerifyCondition
        let verifyOwnershipStatements = verifyOwnershipStatementsWithFacts bodyFacts

        let requiredOwners originalLocals nextLocals =
            Set.difference required (originalLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
            |> Set.filter (fun local ->
                Map.tryFind local nextLocals
                |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

        let checkScope originalLocals (nextLocals, available) =
            if
                not (
                    Set.intersect (requiredOwners originalLocals nextLocals) available
                    |> Set.isEmpty
                )
            then
                Error "HIR046 MustDrop owner escapes its lexical scope"
            else
                Ok(nextLocals, available)

        let scoped originalLocals result =
            result
            |> Result.bind (checkScope originalLocals)
            |> Result.map (fun (_, available) ->
                originalLocals, Set.intersect available (originalLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq))

        let admitIntroducedLocals locals nextLocals available =
            nextLocals
            |> Map.toSeq
            |> Seq.choose (fun (local, _) -> if Map.containsKey local locals then None else Some local)
            |> Set.ofSeq
            |> Set.union available

        let introducedOwners locals nextLocals =
            nextLocals
            |> Map.toSeq
            |> Seq.choose (fun (local, (typeId, _)) ->
                if not (Map.containsKey local locals) && isMustDrop typeId then
                    Some local
                else
                    None)
            |> Set.ofSeq

        // One statement under the sequence's current deferred captures, scope and
        // availability: the scope and availability after it.
        let next deferred (locals: Map<LocalId, TypeId * bool>) available statement =
            match statement with
            | HirLocalDeclaration(local, mutable', value, _) ->
                ownershipExpression deferred required locals available value
                |> Result.map (fun available -> Map.add local (value.Type, mutable') locals, Set.add local available)
            | HirUse(_, local, _, value, _) ->
                ownershipExpression deferred required locals available value
                |> Result.map (fun available -> Map.add local (value.Type, true) locals, Set.add local available)
            | HirAssignment(local, value, _) ->
                ownershipExpression deferred required locals available value
                |> Result.bind (fun available ->
                    // A MustDrop place is assigned only once its owner left (A41): the value
                    // retired it, or the body moved a Change parameter out and restores it.
                    if isMustDrop value.Type && available.Contains local then
                        Error "HIR044 MustDrop owner cannot be assigned while it holds a value"
                    else
                        Ok(locals, Set.add local available))
            | HirFieldAssignment(target, value, _) ->
                ownershipExpression deferred required locals available target
                |> Result.bind (fun available -> ownershipExpression deferred required locals available value)
                |> Result.map (fun available -> locals, available)
            | HirExpressionStatement(value, _) ->
                ownershipExpression deferred required locals available value
                |> Result.map (fun available -> locals, available)
            | HirReturn(_, value, _) ->
                // Returning a place without a transfer copies it: a place of a type parameter is
                // returned that way only under `requires T: Copy` (decision GC4), so a capsule
                // body whose bound was removed cannot copy its parameter out. A place has a root
                // (expressionRoot names only locals and fields); an `if`, not a guarded record
                // pattern, which compiled to a match-failure node (decision HS6).
                if
                    HirExpressionVerification.expressionRoot value
                    |> Option.exists (fun root ->
                        borrowedNonCopyParameters.Contains root || changeNonCopyParameters.Contains root)
                    && unboundTypeParameter context value.Type
                then
                    Error "HIR027 a non-retiring transfer copies a place of a type parameter that is not bound Copy"
                else
                    ownershipExpression deferred required locals available value
                    |> Result.bind (fun available ->
                        let mustDropRequired =
                            Set.difference required deferred
                            |> Set.filter (fun local ->
                                Map.tryFind local locals |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

                        if
                            not (expressionStops value)
                            && not (Set.isSubset changeNonCopyParameters available)
                        then
                            Error "HIR027 borrowed non-Copy parameter requires restoration before return"
                        elif
                            not (expressionStops value)
                            && not (Set.intersect mustDropRequired available |> Set.isEmpty)
                        then
                            Error "HIR046 MustDrop parameter escapes return"
                        else
                            Ok(locals, available))
            | HirIf(condition, yes, no, _) ->
                ownershipExpression deferred required locals available condition
                |> Result.bind (fun afterCondition ->
                    let conditionLocals = verifyCondition locals condition |> Result.defaultValue locals

                    let edgeAvailable truth =
                        match condition.Kind with
                        // A borrowed subject or a lent Change parameter (MIR's subjectBorrowed)
                        // is never retired.
                        | HirIs(({ Kind = HirLocal owner } as subject), _, pattern, _, negated) when
                            not (bodyFacts.BorrowedOwnershipLocals.Contains owner)
                            && not (changeNonCopyParameters.Contains owner)
                            && bodyFacts.ConsumesCompleteOwner None subject.Type pattern
                            && (truth <> negated
                                // MIR retires an unmatched local owner only for `is not`.
                                || negated
                                   && HirTypes.patternResidueFreeWithFacts
                                       context.Builtins
                                       context.TypeDefinitions
                                       isCopy
                                       subject.Type
                                       pattern)
                            ->
                            retireOwnedLocal afterCondition owner
                        | _ -> Ok afterCondition

                    let trueEdge = edgeAvailable true
                    let falseEdge = edgeAvailable false

                    let negativePatternLocals =
                        negatedPatternLocalsInExpression condition |> List.distinct

                    let directNegated =
                        match condition.Kind with
                        | HirIs(_, _, _, _, true) -> not negativePatternLocals.IsEmpty
                        | _ -> false

                    if not negativePatternLocals.IsEmpty && (not directNegated || not no.IsEmpty) then
                        Error "HIR019 negated is bindings require a standalone if without else"
                    else
                        let trueLocals = if directNegated then locals else conditionLocals

                        let trueAvailable afterCondition =
                            if directNegated then
                                afterCondition
                            else
                                admitIntroducedLocals locals conditionLocals afterCondition

                        let patternOwners =
                            if directNegated then
                                Set.empty
                            elif conditionCanReturn true condition then
                                introducedOwners locals conditionLocals
                            else
                                Set.empty

                        trueEdge
                        |> Result.bind (fun afterTrueCondition ->
                            verifyOwnershipStatements
                                deferred
                                (Set.union required patternOwners)
                                loopRequired
                                trueLocals
                                (trueAvailable afterTrueCondition)
                                yes)
                        |> Result.bind (fun trueResult ->
                            checkScope trueLocals trueResult
                            |> Result.bind (fun (_, afterTrue) ->
                                falseEdge
                                |> Result.bind (fun afterFalseCondition ->
                                    verifyOwnershipStatements
                                        deferred
                                        required
                                        loopRequired
                                        locals
                                        afterFalseCondition
                                        no)
                                |> Result.bind (fun falseResult ->
                                    checkScope locals falseResult
                                    |> Result.bind (fun (_, afterFalse) ->
                                        let trueStops = ownershipSequenceStops yes
                                        let falseStops = ownershipSequenceStops no

                                        match trueStops, falseStops, directNegated with
                                        | true, false, true ->
                                            Ok(
                                                conditionLocals,
                                                Set.intersect
                                                    (Set.union afterFalse (Set.ofList negativePatternLocals))
                                                    (conditionLocals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                            )
                                        | true, false, false ->
                                            Ok(
                                                locals,
                                                Set.intersect
                                                    afterFalse
                                                    (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                            )
                                        | false, true, _ ->
                                            Ok(
                                                locals,
                                                Set.intersect
                                                    afterTrue
                                                    (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                            )
                                        | false, false, _ ->
                                            let currentScope = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                            let joinRequired =
                                                Set.union (Set.intersect required currentScope) patternOwners

                                            joinOwnership joinRequired afterTrue afterFalse
                                            |> Result.bind (fun joined ->
                                                if
                                                    not trueStops
                                                    && not (Set.intersect patternOwners afterTrue |> Set.isEmpty)
                                                then
                                                    Error "HIR046 MustDrop conditional payload escapes its branch"
                                                else
                                                    Ok(
                                                        locals,
                                                        Set.intersect
                                                            joined
                                                            (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                                    ))
                                        | true, true, _ ->
                                            if
                                                not trueStops
                                                && not (Set.intersect patternOwners afterTrue |> Set.isEmpty)
                                            then
                                                Error "HIR046 MustDrop conditional payload escapes its branch"
                                            else
                                                Ok(
                                                    locals,
                                                    Set.intersect
                                                        afterCondition
                                                        (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)
                                                ))))))
            | HirWhile(condition, body, _) ->
                ownershipExpression deferred required locals available condition
                |> Result.bind (fun afterCondition ->
                    if not (negatedPatternLocalsInExpression condition |> List.distinct).IsEmpty then
                        Error "HIR019 negated is bindings require a standalone if without else"
                    elif not (Set.isSubset available afterCondition) then
                        Error "HIR027 loop condition retires outer local"
                    else
                        let conditionLocals = verifyCondition locals condition |> Result.defaultValue locals

                        let loopRequired =
                            Set.intersect required (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)

                        let bodyAvailable = admitIntroducedLocals locals conditionLocals afterCondition

                        let patternOwners =
                            conditionLocals
                            |> Map.toSeq
                            |> Seq.choose (fun (local, (typeId, _)) ->
                                if
                                    conditionCanReturn true condition
                                    && not (Map.containsKey local locals)
                                    && isMustDrop typeId
                                then
                                    Some local
                                else
                                    None)
                            |> Set.ofSeq

                        verifyOwnershipStatements
                            deferred
                            (Set.union required patternOwners)
                            loopRequired
                            conditionLocals
                            bodyAvailable
                            body
                        |> Result.bind (fun (bodyLocals, afterBody) ->
                            let loopLocals = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                            let bodyOwners =
                                Set.difference required loopLocals
                                |> Set.filter (fun local ->
                                    Map.tryFind local bodyLocals
                                    |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

                            if
                                not (ownershipSequenceStops body)
                                && not (Set.intersect (Set.union patternOwners bodyOwners) afterBody |> Set.isEmpty)
                            then
                                Error "HIR046 MustDrop loop payload escapes an iteration"
                            elif not (leavesLoop body) && not (Set.isSubset afterCondition afterBody) then
                                Error "HIR027 loop body retires outer local"
                            elif leavesLoop body then
                                // A body that always leaves the function never reaches the
                                // backedge: the loop exits only where the condition first
                                // fails, with the condition's availability (as the binder).
                                Ok(locals, Set.intersect available afterCondition)
                            else
                                Ok(locals, Set.intersect available afterBody)))
            | HirLoop(body, _) ->
                let loopRequired =
                    Set.intersect required (locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq)

                verifyOwnershipStatements deferred required loopRequired locals available body
                |> Result.bind (fun (bodyLocals, afterBody) ->
                    let loopLocals = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                    let bodyOwners =
                        Set.difference required loopLocals
                        |> Set.filter (fun local ->
                            Map.tryFind local bodyLocals
                            |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

                    if
                        not (ownershipSequenceStops body)
                        && not (Set.intersect bodyOwners afterBody |> Set.isEmpty)
                    then
                        Error "HIR046 MustDrop loop payload escapes an iteration"
                    elif not (leavesLoop body) && not (Set.isSubset available afterBody) then
                        Error "HIR027 loop body retires outer local"
                    else
                        Ok(locals, Set.intersect available afterBody))
            | HirDefer(_, _, captures, _) ->
                captures
                |> List.fold
                    (fun state (local, mode, _, _) ->
                        state
                        |> Result.bind (fun available ->
                            if Set.contains local available then
                                if mode = Take then
                                    retireOwnedLocal available local |> Result.map (fun _ -> available)
                                else
                                    Ok available
                            else
                                Error "HIR027 deferred capture is unavailable"))
                    (Ok available)
                |> Result.map (fun available -> locals, available)
            | HirBlock(body, _)
            | HirAwaitFor(body, _) ->
                verifyOwnershipStatements deferred required loopRequired locals available body
                |> scoped locals
            | HirBreak _
            | HirContinue _ ->
                let pending =
                    Set.difference (Set.difference required loopRequired) deferred
                    |> Set.filter (fun local ->
                        Map.tryFind local locals |> Option.exists (fun (typeId, _) -> isMustDrop typeId))

                if Set.intersect pending available |> Set.isEmpty then
                    Ok(locals, available)
                else
                    Error "HIR046 MustDrop payload escapes loop control"

        // The sequence is one loop with explicit scope state, so the stack depth does not
        // grow with the statement count (T1.10). A defer's Take captures are deferred for
        // the statements after it and leave the availability the sequence reports; the
        // union of all of them is removed once at the end, which equals removing each
        // defer's own captures from the result of the statements after it.
        let mutable deferred = deferred
        let mutable locals = locals
        let mutable available = available
        let mutable remaining = statements
        let mutable introducedTakes = Set.empty
        let mutable outcome = None

        while outcome.IsNone do
            match remaining with
            | [] -> outcome <- Some(Ok(locals, available))
            | statement :: rest ->
                match next deferred locals available statement with
                | Error problem -> outcome <- Some(Error problem)
                | Ok(nextLocals, nextAvailable) ->
                    let introduced =
                        match statement with
                        | HirDefer(_, _, captures, _) ->
                            captures
                            |> List.choose (fun (local, mode, _, _) -> if mode = Take then Some local else None)
                            |> Set.ofList
                        | _ -> Set.empty

                    introducedTakes <- Set.union introducedTakes introduced

                    if ownershipStops statement then
                        outcome <- Some(Ok(nextLocals, nextAvailable))
                    else
                        deferred <- Set.union deferred introduced
                        locals <- nextLocals
                        available <- nextAvailable
                        remaining <- rest

        let introducedTakes = introducedTakes

        outcome.Value
        |> Result.map (fun (locals, available) -> locals, Set.difference available introducedTakes)


    let rec deferredReadsWithFacts (context: HirBodyVerificationContext) (expression: HirExpression) =
        let deferredReads = deferredReadsWithFacts (context)
        let many values = values |> List.collect deferredReads

        match expression.Kind with
        | HirLocal local -> [ local ]
        | HirCall(_, _, _, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _)
        | HirSumCase(_, _, values) -> many values
        | HirTransfer(_, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirPass(_, _, _, _, value)
        | HirUnary(_, value)
        | HirField(value, _) -> deferredReads value
        | HirBinary(left, _, right) -> deferredReads left @ deferredReads right
        | HirProduct(_, fields) -> fields |> List.collect (snd >> deferredReads)
        | HirFixedArray values -> many values
        | HirFixedArrayRepeat(value, _) -> deferredReads value
        | HirMatch(subject, _, arms, _) ->
            deferredReads subject
            @ (arms
               |> List.collect (fun arm ->
                   (arm.Condition |> Option.map deferredReads |> Option.defaultValue [])
                   @ deferredReads arm.Value))
        | HirIs(value, _, _, _, _)
        | HirFail(_, value, _, _)
        | HirAttempt(value, _, _, _, _)
        | HirTryResult(value, _, _, _, _, _, _, _) -> deferredReads value
        | HirCatch(value, _, handler, _) -> deferredReads value @ deferredReads handler
        | _ -> []


    let rec retiredLocalsWithFacts
        (context: HirBodyVerificationContext)
        cleanupOwner
        opaqueRepresentationTakes
        takeParameterLocals
        (expression: HirExpression)
        =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        let dispositionCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let expressionRoot = HirExpressionVerification.expressionRoot

        let retiredLocals =
            retiredLocalsWithFacts context cleanupOwner opaqueRepresentationTakes takeParameterLocals

        let singleFieldOwner =
            singleFieldOwnerWithFacts context cleanupOwner opaqueRepresentationTakes takeParameterLocals true

        match expression.Kind with
        | HirTransfer(true, _, { Kind = HirLocal local })
        | HirPass(_, Take, true, _, { Kind = HirLocal local }) -> [ local ]
        | HirTransfer(true, _, value)
        | HirPass(_, Take, true, _, value) -> (singleFieldOwner value |> Option.toList) @ retiredLocals value
        | HirTryResult(value, _, _, _, _, _, _, _) ->
            retiredLocals value
            @ (if dispositionCopy value.Type then
                   []
               else
                   expressionRoot value |> Option.toList)
        | HirProduct _ ->
            let children = HirExpression.children expression |> List.collect retiredLocals

            HirTypes.completeCleanupOwnerProductCarrierWithFacts
                (builtins, context.ExactCleanupOwners, fixedArrays, typeDefinitions, context.CopyBoundTypes)
                expression
            |> Option.map (fun (_, local, _, _) -> local :: children)
            |> Option.defaultValue children
        | _ -> HirExpression.children expression |> List.collect retiredLocals


    let rec verifyDeferredLivenessWithFacts
        (context: HirBodyVerificationContext)
        cleanupOwner
        opaqueRepresentationTakes
        takeParameterLocals
        (pinned: Set<LocalId>)
        (statements: HirStatement list)
        =
        let retiredLocals =
            retiredLocalsWithFacts context cleanupOwner opaqueRepresentationTakes takeParameterLocals

        let verifyDeferredLiveness =
            verifyDeferredLivenessWithFacts context cleanupOwner opaqueRepresentationTakes takeParameterLocals

        // The outermost value blocks of an expression: their statements run under the
        // current pins and may arm defers of their own for the rest of the block.
        let rec valueBlocks (expression: HirExpression) =
            match expression.Kind with
            | HirBlockValue(statements, tail) -> [ statements @ [ HirExpressionStatement(tail, tail.Origin) ] ]
            | _ ->
                HirExpression.parts expression
                |> List.collect (function
                    | HirPart.Expression nested -> valueBlocks nested
                    | HirPart.Statement _ -> [])

        let check (pinned: Set<LocalId>) (expression: HirExpression) =
            if retiredLocals expression |> List.exists pinned.Contains then
                Error "HIR044 active defer local is retired"
            else
                valueBlocks expression
                |> List.fold
                    (fun result block ->
                        result
                        |> Result.bind (fun () -> verifyDeferredLiveness pinned block |> Result.map ignore))
                    (Ok())

        // One statement under the current pins: the pins after it.
        let next pinned statement =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirUse(_, _, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _) -> check pinned value |> Result.map (fun () -> pinned)
            | HirFieldAssignment(target, value, _) ->
                check pinned target
                |> Result.bind (fun () -> check pinned value)
                |> Result.map (fun () -> pinned)
            | HirIf(condition, yes, no, _) ->
                check pinned condition
                |> Result.bind (fun () -> verifyDeferredLiveness pinned yes |> Result.map ignore)
                |> Result.bind (fun () -> verifyDeferredLiveness pinned no |> Result.map (fun _ -> pinned))
            | HirWhile(condition, body, _) ->
                check pinned condition
                |> Result.bind (fun () -> verifyDeferredLiveness pinned body |> Result.map (fun _ -> pinned))
            | HirAwaitFor(body, _)
            | HirLoop(body, _)
            | HirBlock(body, _) -> verifyDeferredLiveness pinned body |> Result.map (fun _ -> pinned)
            | HirDefer(_, _, captures, _) when
                captures
                |> List.exists (fun (local, mode, _, _) -> mode = Take && pinned.Contains local)
                ->
                Error "HIR044 active defer local is captured for retirement again"
            | HirDefer(_, _, captures, _) ->
                captures
                |> List.map (fun (local, _, _, _) -> local)
                |> Set.ofList
                |> Set.union pinned
                |> Ok
            | _ -> Ok pinned

        // One fold with the pins as its state (T1.10: constant stack per statement); the
        // first error is kept for the remaining statements.
        statements
        |> List.fold (fun outcome statement -> outcome |> Result.bind (fun pinned -> next pinned statement)) (Ok pinned)


    let prepareOwnershipFacts (program: HirProgram) : HirOwnershipFacts =
        let genericParameterTypes =
            (program.FunctionTemplates
             |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (program.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            |> Set.ofList

        { GenericParameterTypes = genericParameterTypes }


    // The OD2b shared downgrade on imported executable-capsule HIR, which this package's
    // binder never saw: a write-authority use of a token reached through shared access is
    // an invalid imported fact and fails closed (owner decision 9). Source HIR is left to
    // MIR (BorrowTokenReach), whose located SEM202 the user sees; both read TokenReach.
    let private verifySharedDowngrade context verifyingBody (body: HirBody) =
        if not (HirExpressionVerification.importedGenericBodyWithFacts context verifyingBody) then
            Ok()
        else
            let consumesPattern =
                HirTypes.consumesCompleteOwnerWithFacts
                    (context.Builtins,
                     context.ExactCleanupOwners,
                     context.Fields,
                     context.FixedArrays,
                     context.TypeDefinitions)
                    None

            match
                HirTokenReach.firstSharedWrite context.TypeDefinitions (isCopyWithFacts context) consumesPattern body
            with
            | Some _ -> Error "HIR086 write authority through a shared downgrade of a write token"
            | None -> Ok()

    let private cleanupStateForBody (context: HirBodyVerificationContext) (body: HirBody) =
        { FailureStates = None
          CurrentCleanupOwner = cleanupReceiver body
          OpaqueRepresentationTakes =
            HirTypes.authenticatedOpaqueRepresentationTakesWithFacts
                context.TypeDefinitions
                context.Applications
                context.FunctionApplicationsById
                context.OpaqueAccessRows
                body.FunctionId
          TakeParameterLocals =
            body.Parameters
            |> List.choose (fun parameter ->
                if parameter.Mode = Take then
                    Some parameter.LocalId
                else
                    None)
            |> Set.ofList }

    let private verifyDeferredLivenessForBody context cleanupState =
        verifyDeferredLivenessWithFacts
            context
            cleanupState.CurrentCleanupOwner
            cleanupState.OpaqueRepresentationTakes
            cleanupState.TakeParameterLocals


    // A surviving negated `is` binding that owns a MustDrop value (or a non-Copy one
    // in a fallible body) carries the same obligation as an incoming Take owner.
    let private negatedPatternOwners context verifyingBody isMustDrop isCopy (body: HirBody) (borrowed: Set<LocalId>) =
        HirFacts.bodyExpressions body
        |> List.collect (fun expression ->
            match expression.Kind with
            | HirIs(subject, _, pattern, _, true) ->
                HirExpressionVerification.verifyPatternWithFacts
                    context
                    (HirExpressionVerification.importedBodyWithFacts context verifyingBody)
                    (HirExpressionVerification.importedGenericBodyWithFacts context verifyingBody)
                    subject.Type
                    Map.empty
                    pattern
                |> Result.map (fun bindings ->
                    bindings
                    |> Map.toList
                    |> List.choose (fun (local, (typeId, _)) ->
                        if
                            not (borrowed.Contains local)
                            && (isMustDrop typeId || (body.FailureType.IsSome && not (isCopy typeId)))
                        then
                            Some local
                        else
                            None))
                |> Result.defaultValue []
            | _ -> [])
        |> Set.ofList

    // The owners a non-cleanup body must dispose of before it completes: incoming Take
    // parameters that are MustDrop (or non-Copy in a fallible body) and surviving
    // negated `is` bindings with the same obligation.
    let private bodyRequiredOwners context verifyingBody isMustDrop isCopy (body: HirBody) =
        if body.IsCleanup then
            Set.empty
        else
            let parameters =
                body.Parameters
                |> List.filter (fun parameter ->
                    parameter.Mode = Take
                    && (isMustDrop parameter.Type
                        || (body.FailureType.IsSome && not (isCopy parameter.Type))))
                |> List.map _.LocalId
                |> Set.ofList

            // A surviving negated binding has the same obligation as an
            // incoming Take owner. Copy bindings carry no failure disposition.
            let borrowed =
                HirExpressionVerification.borrowedOwnershipLocalsWithFacts context verifyingBody

            let patternOwners =
                negatedPatternOwners context verifyingBody isMustDrop isCopy body borrowed

            Set.union parameters patternOwners

    let verifyBody (context: HirBodyVerificationContext) (body: HirBody) =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions
        let userTypes = context.UserTypes
        let isCopy = isCopyWithFacts (context)
        let verifyingBody = Some body

        // A borrowed parameter whose type is not proven Copy (a type parameter only by a
        // `requires T: Copy` bound) never gives its value away (decision GC4).
        let borrowedNonCopyParameters =
            body.Parameters
            |> List.filter (fun parameter -> parameter.Mode = Look && not (isCopy parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        let changeNonCopyParameters =
            body.Parameters
            |> List.filter (fun parameter -> parameter.Mode = Change && not (isCopy parameter.Type))
            |> List.map _.LocalId
            |> Set.ofList

        let usedUnsafeCalls = HashSet<HirUnsafeCallSite>()

        let expressionScope =
            HirExpressionVerification.expressionScope context usedUnsafeCalls verifyingBody

        let ownershipState: HirOwnershipState =
            { FailureStates = None
              CapturedRequired = Set.empty }

        let cleanupState: HirCleanupState = cleanupStateForBody context body

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)
        let isCopy = isCopyWithFacts (context)

        let isMustDrop =
            HirTypes.isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)

        let ownershipSequenceStops =
            sequenceDivergesWithFacts (HirTypes.isNeverWithFacts (context.Program, context.TypeDefinitions))

        let validOrigin = HirCallContracts.validOrigin
        let validType = HirTypes.validTypeWithFacts (builtins, userTypes)

        let verifyCleanupStatements =
            verifyCleanupStatementsWithFacts (context, cleanupState)

        let verifyDeferredLiveness = verifyDeferredLivenessForBody context cleanupState

        let verifyEmptyCaseUpdates = verifyEmptyCaseUpdatesWithFacts (context)

        let verifyFailureStatements =
            fun ambient statements ->
                HirExpressionVerification.verifyFailureStatementsWithFacts
                    context
                    (Some body.FunctionId)
                    ambient
                    false
                    statements

        let verifyOwnershipStatements =
            verifyOwnershipStatementsWithFacts (
                ownershipBody
                    context
                    borrowedNonCopyParameters
                    changeNonCopyParameters
                    ownershipState
                    expressionScope
                    verifyingBody
            )

        let verifyStatements =
            HirExpressionVerification.verifyStatementsWithFacts expressionScope


        if
            not (validType body.ResultType)
            || body.ResultType = builtins.Allocator
            || not (validOrigin body.Origin)
            || (body.IsCleanup
                && (body.OwnerTypeId.IsNone
                    || body.Parameters.Length <> 1
                    || body.Parameters.Head.Mode <> Take
                    || body.Parameters.Head.Type <> body.OwnerTypeId.Value
                    || body.ResultType <> builtins.Unit
                    || body.FailureType.IsSome))
            || (body.IsCleanup
                && not (HirExpressionVerification.cleanupActionSafeWithFacts context body.FunctionId))
        then
            Error "HIR007 invalid body"
        elif
            body.Parameters
            |> List.exists (fun parameter ->
                (parameter.Role <> Ordinary && parameter.Mode <> Look)
                || (parameter.Type = builtins.Allocator
                    && (parameter.Role = UsingCapability || parameter.Mode <> Look)))
        then
            Error "HIR025 invalid using parameter"
        elif
            body.FailureType
            |> Option.exists (fun typeId -> typeId = builtins.Allocator || isBox typeId)
        then
            Error "HIR007 invalid body"
        else
            let locals =
                body.Parameters
                |> List.fold
                    (fun state parameter -> Map.add parameter.LocalId (parameter.Type, parameter.Mode <> Look) state)
                    Map.empty

            let available = body.Parameters |> List.map _.LocalId |> Set.ofList

            let required = bodyRequiredOwners context verifyingBody isMustDrop isCopy body

            verifyStatements body.ResultType body.FailureType locals 0 body.Statements
            |> Result.bind (fun _ ->
                if usedUnsafeCalls.Count = body.UnsafeCalls.Length then
                    Ok()
                else
                    Error "HIR080 invalid unsafe call evidence")
            |> Result.bind (fun _ -> verifyFailureStatements body.FailureType body.Statements)
            |> Result.bind (fun _ -> verifyCleanupStatements Map.empty body.Statements)
            |> Result.bind (fun _ -> verifyEmptyCaseUpdates body.Statements)
            |> Result.bind (fun _ ->
                verifyOwnershipStatements Set.empty required required locals available body.Statements)
            |> Result.bind (fun (_, after) ->
                if
                    not (ownershipSequenceStops body.Statements)
                    && not (Set.isSubset changeNonCopyParameters after)
                then
                    Error "HIR027 borrowed non-Copy parameter requires restoration before body completion"
                else
                    Ok())
            |> Result.bind (fun _ -> verifyDeferredLiveness Set.empty body.Statements)
            |> Result.bind (fun _ -> verifySharedDowngrade context verifyingBody body)
            |> Result.mapError id
            |> Result.map ignore
