// What this file is:
// BoundRewrite, the one total identity rewriter over bound functions (PERF-IDENTITY-001 T4.7).
// What it does:
// Rebuilds a BoundFunction, its parameters, statements, expressions, patterns, call failures
// and take-failure dispositions with every dense identity passed through one mapping per
// identity domain and every source range through one range mapping.
// Why and how:
// A body product is committed into a snapshot whose frontier can differ from the one it was
// bound against (R67): the commit translates the product's identities through this rewriter,
// and a replayed product goes through the same route; a product replayed in a later request
// also moves its source ranges (FRONT2, T4.7 d). The mapping is a record of functions,
// so the same traversal also enumerates identities (an identity mapping that records what it
// sees). SemanticIdentity's typed record rewrites delegate their shared leaves here.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

/// One identity mapping per dense domain.
type IdentityMapping =
    { Type: TypeId -> TypeId
      Field: FieldId -> FieldId
      Case: CaseId -> CaseId
      Function: FunctionId -> FunctionId
      Body: BodyId -> BodyId
      Local: LocalId -> LocalId
      Cleanup: CleanupId -> CleanupId
      Interface: InterfaceId -> InterfaceId
      Conformance: ConformanceId -> ConformanceId
      Range: TextRange -> TextRange }

/// Definition roles distinguish body slots even when their declaration ordinals match.
[<RequireQualifiedAccess>]
type IdentityLocalDeclaration =
    | ParameterValue
    | PatternValue
    | DefinedValue
    | MatchSubject
    | MatchResult
    | IsSubject
    | IsResult
    | FailValue
    | CatchError
    | CatchResult
    | AttemptSuccess
    | AttemptError
    | TryValue
    | ScratchAllocator
    | ReturnValue
    | UseValue

[<RequireQualifiedAccess>]
type IdentityCleanupDeclaration =
    | UseCleanup
    | DeferCleanup

/// Optional observations at actual definitions, after their single identity mapping.
type IdentityDeclarations =
    { Local: LocalId -> IdentityLocalDeclaration -> unit
      Cleanup: CleanupId -> IdentityCleanupDeclaration -> unit }

[<RequireQualifiedAccess>]
module BoundRewrite =
    // Alternatives name one binding in several branches. Observe that declaration once
    // across branches, but leave duplicate claims within one branch visible to the owner.
    let alternativeDeclarations (declarations: IdentityDeclarations option) =
        match declarations with
        | None -> fun () -> None
        | Some observations ->
            let shared = HashSet<LocalId>()

            fun () ->
                let branch = HashSet<LocalId>()

                Some
                    { observations with
                        Local =
                            fun local role ->
                                if
                                    role <> IdentityLocalDeclaration.PatternValue
                                    || not (branch.Add local)
                                    || shared.Add local
                                then
                                    observations.Local local role }

    let declaredLocal declarations role (mapping: IdentityMapping) local =
        let mapped = mapping.Local local

        declarations
        |> Option.iter (fun (observe: IdentityDeclarations) -> observe.Local mapped role)

        mapped

    let declaredCleanup declarations role (mapping: IdentityMapping) cleanup =
        let mapped = mapping.Cleanup cleanup

        declarations
        |> Option.iter (fun (observe: IdentityDeclarations) -> observe.Cleanup mapped role)

        mapped

    let identity =
        { Type = id
          Field = id
          Case = id
          Function = id
          Body = id
          Local = id
          Cleanup = id
          Interface = id
          Conformance = id
          Range = id }

    let associatedSelection mapping (value: AssociatedConstantSelection) =
        { value with
            Subject = mapping.Type value.Subject
            Interface = mapping.Interface value.Interface
            Arguments = List.map mapping.Type value.Arguments }

    let evidence mapping (value: UnsafeReconstructionEvidence) =
        { value with
            Site = UnsafeSiteId.mapRange mapping.Range value.Site }

    let unary mapping =
        function
        | BoundNegate -> BoundNegate
        | BoundNot -> BoundNot
        | BoundBitNot -> BoundBitNot
        | BoundIntegerConvert value -> BoundIntegerConvert value
        | BoundNullPointer -> BoundNullPointer
        | BoundPointerNullable -> BoundPointerNullable
        | BoundPointerIsNotNull -> BoundPointerIsNotNull
        | BoundViewRead -> BoundViewRead
        | BoundBorrowPlace -> BoundBorrowPlace
        | BoundPointerRead -> BoundPointerRead
        | BoundPointerTake -> BoundPointerTake
        | BoundOwnedArrayAsPointer -> BoundOwnedArrayAsPointer
        | BoundPointerReinterpret -> BoundPointerReinterpret
        | BoundViewFromRaw value -> BoundViewFromRaw(evidence mapping value)
        | BoundMutViewFromRaw value -> BoundMutViewFromRaw(evidence mapping value)
        | BoundAssumeNonNull -> BoundAssumeNonNull
        | BoundOutTake -> BoundOutTake
        | BoundAssumeInit -> BoundAssumeInit
        | BoundUninitCreate -> BoundUninitCreate
        | BoundStringByteCount -> BoundStringByteCount
        | BoundStringAsBytes -> BoundStringAsBytes
        | BoundBoxGet -> BoundBoxGet
        | BoundBoxGetMut -> BoundBoxGetMut
        | BoundBoxIntoInner -> BoundBoxIntoInner
        | BoundSharedGet -> BoundSharedGet
        | BoundSharedRetain -> BoundSharedRetain
        | BoundSharedDowngrade -> BoundSharedDowngrade
        | BoundSharedRelease -> BoundSharedRelease
        | BoundWeakUpgrade -> BoundWeakUpgrade
        | BoundWeakRelease -> BoundWeakRelease
        | BoundSpanCount -> BoundSpanCount
        | BoundMutableSpanCount -> BoundMutableSpanCount
        | BoundMutableSpanAsSpan -> BoundMutableSpanAsSpan
        | BoundSpanAsPointer -> BoundSpanAsPointer
        | BoundMutableSpanAsPointer -> BoundMutableSpanAsPointer
        | BoundSpanUtf8View -> BoundSpanUtf8View
        | BoundSpanIter -> BoundSpanIter
        | BoundMutableSpanIter -> BoundMutableSpanIter
        | BoundMutableSpanMut -> BoundMutableSpanMut
        | BoundSpanNext -> BoundSpanNext
        | BoundMutableSpanNext -> BoundMutableSpanNext
        | BoundFixedArrayCount -> BoundFixedArrayCount
        | BoundFixedArrayAsSpan -> BoundFixedArrayAsSpan
        | BoundFixedArrayAsMutableSpan -> BoundFixedArrayAsMutableSpan
        | BoundListCount -> BoundListCount
        | BoundListCapacity -> BoundListCapacity
        | BoundListIsEmpty -> BoundListIsEmpty
        | BoundListAsSpan -> BoundListAsSpan
        | BoundListAsMutableSpan -> BoundListAsMutableSpan
        | BoundListIntoIter -> BoundListIntoIter
        | BoundListNext -> BoundListNext
        | BoundListDischargeRemaining -> BoundListDischargeRemaining
        | BoundOwnedArrayFromList -> BoundOwnedArrayFromList
        | BoundSmallListCreate -> BoundSmallListCreate
        | BoundSmallListDischargeRemaining -> BoundSmallListDischargeRemaining
        | BoundSmallListCount -> BoundSmallListCount
        | BoundSmallListCapacity -> BoundSmallListCapacity
        | BoundSmallListClear -> BoundSmallListClear
        | BoundSmallListIntoIter -> BoundSmallListIntoIter
        | BoundSmallListAsSpan -> BoundSmallListAsSpan
        | BoundSmallListAsMutableSpan -> BoundSmallListAsMutableSpan
        | BoundRetainedCallbackFinish target -> BoundRetainedCallbackFinish(mapping.Function target)
        | BoundProcessArgumentCount target -> BoundProcessArgumentCount(mapping.Function target)
        | BoundProcessArgument target -> BoundProcessArgument(mapping.Function target)
        | BoundRangeIsEmpty -> BoundRangeIsEmpty
        | BoundRangeTryLength -> BoundRangeTryLength
        | BoundRangeIter -> BoundRangeIter
        | BoundRangeIterNext -> BoundRangeIterNext
        | BoundRangeIterRev -> BoundRangeIterRev

    let binary mapping =
        function
        | BoundAnd -> BoundAnd
        | BoundOr -> BoundOr
        | BoundAdd -> BoundAdd
        | BoundSubtract -> BoundSubtract
        | BoundMultiply -> BoundMultiply
        | BoundDivide -> BoundDivide
        | BoundRemainder -> BoundRemainder
        | BoundBitAnd -> BoundBitAnd
        | BoundBitOr -> BoundBitOr
        | BoundBitXor -> BoundBitXor
        | BoundShiftLeft -> BoundShiftLeft
        | BoundShiftRight -> BoundShiftRight
        | BoundEqual -> BoundEqual
        | BoundNotEqual -> BoundNotEqual
        | BoundLess -> BoundLess
        | BoundLessEqual -> BoundLessEqual
        | BoundGreater -> BoundGreater
        | BoundGreaterEqual -> BoundGreaterEqual
        | BoundPointerWrite -> BoundPointerWrite
        | BoundPointerOffset -> BoundPointerOffset
        | BoundStringGetByteChecked -> BoundStringGetByteChecked
        | BoundSpanPrefix -> BoundSpanPrefix
        | BoundSpanSuffix -> BoundSpanSuffix
        | BoundMutableSpanSplitAt -> BoundMutableSpanSplitAt
        | BoundMutableSpanGetDisjointMut -> BoundMutableSpanGetDisjointMut
        | BoundSpanFromRaw value -> BoundSpanFromRaw(evidence mapping value)
        | BoundMutableSpanFromRaw value -> BoundMutableSpanFromRaw(evidence mapping value)
        | BoundSpanGetChecked -> BoundSpanGetChecked
        | BoundMutableSpanGetChecked -> BoundMutableSpanGetChecked
        | BoundMutableSpanGetMutChecked -> BoundMutableSpanGetMutChecked
        | BoundFixedArrayGetChecked -> BoundFixedArrayGetChecked
        | BoundFixedArrayGetMutChecked -> BoundFixedArrayGetMutChecked
        | BoundFixedArrayIndex -> BoundFixedArrayIndex
        | BoundViewSet -> BoundViewSet
        | BoundViewReplace -> BoundViewReplace
        | BoundFixedArrayIntoIter -> BoundFixedArrayIntoIter
        | BoundListGetChecked -> BoundListGetChecked
        | BoundListAddReserved -> BoundListAddReserved
        | BoundSmallListRemove -> BoundSmallListRemove
        | BoundSmallListDrain -> BoundSmallListDrain
        | BoundRetainedCallbackStart target -> BoundRetainedCallbackStart(mapping.Function target)
        | BoundScopeSpawn target -> BoundScopeSpawn(mapping.Function target)
        | BoundStructuredChildStart target -> BoundStructuredChildStart(mapping.Function target)
        | BoundRangeContains -> BoundRangeContains
        | BoundRangeIterStepBy -> BoundRangeIterStepBy
        | BoundSpanSlice -> BoundSpanSlice
        | BoundMutableSpanSlice -> BoundMutableSpanSlice

    let extent mapping =
        function
        | KnownExtent value -> KnownExtent value
        | DependentExtent value -> DependentExtent(mapping.Type value)

    let callable (mapping: IdentityMapping) (value: CallableContract) =
        { value with
            ParameterTypes = List.map mapping.Type value.ParameterTypes
            ResultType = mapping.Type value.ResultType
            FailureType = Option.map mapping.Type value.FailureType }

    // Constants embed the same operators, associated selections and type identities as bodies.
    // Semantic completion and MIR translation use this one exhaustive leaf owner.
    let rec scalarTerm mapping (value: ScalarConstantTerm) =
        { ValueType = mapping.Type value.ValueType
          Expression =
            match value.Expression with
            | ScalarValue value -> ScalarValue value
            | ScalarParameter value -> ScalarParameter(mapping.Type value)
            | ScalarAssociatedConstant value -> ScalarAssociatedConstant(associatedSelection mapping value)
            | ScalarUnary(operation, value) -> ScalarUnary(unary mapping operation, scalarTerm mapping value)
            | ScalarBinary(left, operation, right) ->
                ScalarBinary(scalarTerm mapping left, binary mapping operation, scalarTerm mapping right) }

    let takeFailure mapping =
        function
        | Returned -> Returned
        | Transferred value -> Transferred(mapping.Type value)
        | Discharged value -> Discharged(mapping.Function value)
        | EnvironmentDischarged value -> EnvironmentDischarged(mapping.Type value)
        | Committed value -> Committed(mapping.Function value)
        | Invoked value -> Invoked(mapping.Type value)
        | Reclaimed value -> Reclaimed(mapping.Type value)

    let takeFailures mapping values =
        values
        |> List.map (fun (index, values) -> index, List.map (takeFailure mapping) values)

    let private conversion mapping =
        function
        | BoundFailureIdentity -> BoundFailureIdentity
        | BoundFailureFrom target -> BoundFailureFrom(mapping.Function target)
        | BoundFailureSet(source, target, members) ->
            BoundFailureSet(
                mapping.Type source,
                mapping.Type target,
                members
                |> List.map (fun (member', conversion) -> mapping.Type member', Option.map mapping.Function conversion)
            )

    let private callFailure mapping =
        function
        | BoundPropagate value -> BoundPropagate(conversion mapping value)
        | BoundCapture -> BoundCapture

    let atomicPlan mapping (plan: AtomicSemanticPlan) =
        { plan with
            ResultCases =
                plan.ResultCases
                |> Option.map (fun cases ->
                    { Exchanged = mapping.Case cases.Exchanged
                      Mismatch = mapping.Case cases.Mismatch
                      Spurious = Option.map mapping.Case cases.Spurious }) }

    let rec private pattern declarations mapping =
        function
        | BoundWildcard -> BoundWildcard
        | BoundBinding(local, mutable', origin) ->
            BoundBinding(
                declaredLocal declarations IdentityLocalDeclaration.PatternValue mapping local,
                mutable',
                mapping.Range origin
            )
        | BoundScalarPattern(typeId, lower, upper) -> BoundScalarPattern(mapping.Type typeId, lower, upper)
        | BoundBooleanPattern value -> BoundBooleanPattern value
        | BoundCasePattern(typeId, caseId, items) ->
            BoundCasePattern(mapping.Type typeId, mapping.Case caseId, List.map (pattern declarations mapping) items)
        | BoundProductPattern(typeId, fields) ->
            BoundProductPattern(
                mapping.Type typeId,
                fields
                |> List.map (fun (field, item) -> mapping.Field field, pattern declarations mapping item)
            )
        | BoundAlternativePattern items ->
            let branch = alternativeDeclarations declarations
            BoundAlternativePattern(items |> List.map (fun item -> pattern (branch ()) mapping item))

    let rec private expressionWithDeclarations declarations mapping (value: BoundExpression) : BoundExpression =
        let expression' = expressionWithDeclarations declarations mapping
        let expressions = List.map expression'
        let failure = callFailure mapping
        let typeOf = mapping.Type
        let fields = List.map (fun (field, item) -> mapping.Field field, expression' item)

        let kind =
            match value.Kind with
            | BoundConstantParameter typeId -> BoundConstantParameter(typeOf typeId)
            | BoundAssociatedConstant selection -> BoundAssociatedConstant(associatedSelection mapping selection)
            | BoundInt32Constant _
            | BoundFloatConstant _
            | BoundInt64Constant _
            | BoundUnsignedConstant _
            | BoundStringConstant _
            | BoundBooleanConstant _
            | BoundUnitConstant
            | BoundPanic
            | BoundTrap -> value.Kind
            | BoundLocal local -> BoundLocal(mapping.Local local)
            | BoundFunctionAddress target -> BoundFunctionAddress(mapping.Function target)
            | BoundInterfaceMethodAddress(subject, interface', target, arguments) ->
                BoundInterfaceMethodAddress(
                    typeOf subject,
                    mapping.Interface interface',
                    mapping.Function target,
                    List.map typeOf arguments
                )
            | BoundTransfer(moved, cleanup, operand) ->
                BoundTransfer(moved, Option.map mapping.Cleanup cleanup, expression' operand)
            | BoundPass(index, mode, flag, cleanup, operand) ->
                BoundPass(index, mode, flag, Option.map mapping.Cleanup cleanup, expression' operand)
            | BoundCall(target, failureType, callFailure', arguments) ->
                BoundCall(
                    mapping.Function target,
                    Option.map typeOf failureType,
                    Option.map failure callFailure',
                    expressions arguments
                )
            | BoundCallableCall(callee, failureType, callFailure', arguments) ->
                BoundCallableCall(
                    expression' callee,
                    Option.map typeOf failureType,
                    Option.map failure callFailure',
                    expressions arguments
                )
            | BoundClosedThunk(target, captures, environment, failureType) ->
                BoundClosedThunk(
                    mapping.Function target,
                    fields captures,
                    typeOf environment,
                    Option.map typeOf failureType
                )
            | BoundBoxCreate(payload, callFailure', arguments) ->
                BoundBoxCreate(typeOf payload, failure callFailure', expressions arguments)
            | BoundListReserve(list, count, callFailure') ->
                BoundListReserve(expression' list, expression' count, failure callFailure')
            | BoundListAdd(flag, list, item, typeId, first, second, callFailure') ->
                BoundListAdd(
                    flag,
                    expression' list,
                    expression' item,
                    typeOf typeId,
                    mapping.Field first,
                    mapping.Field second,
                    failure callFailure'
                )
            | BoundSmallListSet(list, index, item, typeId, first, second, callFailure') ->
                BoundSmallListSet(
                    expression' list,
                    expression' index,
                    expression' item,
                    typeOf typeId,
                    mapping.Field first,
                    mapping.Field second,
                    failure callFailure'
                )
            | BoundInterfaceCall(subject, interface', target, failureType, callFailure', arguments, typeArguments) ->
                BoundInterfaceCall(
                    typeOf subject,
                    mapping.Interface interface',
                    mapping.Function target,
                    Option.map typeOf failureType,
                    Option.map failure callFailure',
                    expressions arguments,
                    List.map typeOf typeArguments
                )
            | BoundOpaquePack(typeId, operand) -> BoundOpaquePack(typeOf typeId, expression' operand)
            | BoundErasedPack(typeId, interface', operand) ->
                BoundErasedPack(typeOf typeId, mapping.Interface interface', expression' operand)
            | BoundUnary(operator, operand) -> BoundUnary(unary mapping operator, expression' operand)
            | BoundBinary(left, operator, right) ->
                BoundBinary(expression' left, binary mapping operator, expression' right)
            | BoundAtomicOperation(operation, plan, arguments) ->
                BoundAtomicOperation(operation, atomicPlan mapping plan, expressions arguments)
            | BoundStructuredCallbackScope(target, arguments) ->
                BoundStructuredCallbackScope(mapping.Function target, expressions arguments)
            | BoundMutableSpanGetDisjointMutChecked(span, indices, typeId, first, second, callFailure') ->
                BoundMutableSpanGetDisjointMutChecked(
                    expression' span,
                    expression' indices,
                    typeOf typeId,
                    mapping.Case first,
                    mapping.Case second,
                    failure callFailure'
                )
            | BoundProduct(typeId, items) -> BoundProduct(typeOf typeId, fields items)
            | BoundFixedArray items -> BoundFixedArray(expressions items)
            | BoundFixedArrayRepeat(item, length) -> BoundFixedArrayRepeat(expression' item, extent mapping length)
            | BoundIntegerNamed(operation, arguments) -> BoundIntegerNamed(operation, expressions arguments)
            | BoundFloatOperation(operation, arguments) -> BoundFloatOperation(operation, expressions arguments)
            | BoundField(operand, field) -> BoundField(expression' operand, mapping.Field field)
            | BoundSumCase(typeId, caseId, arguments) ->
                BoundSumCase(typeOf typeId, mapping.Case caseId, expressions arguments)
            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                BoundMatch(
                    expression' subject,
                    declaredLocal declarations IdentityLocalDeclaration.MatchSubject mapping subjectLocal,
                    arms |> List.map (arm declarations mapping),
                    declaredLocal declarations IdentityLocalDeclaration.MatchResult mapping resultLocal
                )
            | BoundBlockValue(statements, result) ->
                BoundBlockValue(
                    List.map (statementWithDeclarations declarations mapping) statements,
                    expression' result
                )
            | BoundIs(subject, subjectLocal, pattern', resultLocal, negated) ->
                BoundIs(
                    expression' subject,
                    declaredLocal declarations IdentityLocalDeclaration.IsSubject mapping subjectLocal,
                    pattern declarations mapping pattern',
                    declaredLocal declarations IdentityLocalDeclaration.IsResult mapping resultLocal,
                    negated
                )
            | BoundFail(local, operand, typeId, callFailure') ->
                BoundFail(
                    declaredLocal declarations IdentityLocalDeclaration.FailValue mapping local,
                    expression' operand,
                    typeOf typeId,
                    failure callFailure'
                )
            | BoundCatch(operand, errorLocal, handler, resultLocal) ->
                BoundCatch(
                    expression' operand,
                    declaredLocal declarations IdentityLocalDeclaration.CatchError mapping errorLocal,
                    expression' handler,
                    declaredLocal declarations IdentityLocalDeclaration.CatchResult mapping resultLocal
                )
            | BoundAttempt(operand, okCase, errorCase, resultLocal, errorLocal) ->
                BoundAttempt(
                    expression' operand,
                    mapping.Case okCase,
                    mapping.Case errorCase,
                    declaredLocal declarations IdentityLocalDeclaration.AttemptSuccess mapping resultLocal,
                    declaredLocal declarations IdentityLocalDeclaration.AttemptError mapping errorLocal
                )
            | BoundTryResult(operand, okCase, okField, errorCase, errorField, local, typeId, callFailure') ->
                BoundTryResult(
                    expression' operand,
                    mapping.Case okCase,
                    mapping.Field okField,
                    mapping.Case errorCase,
                    mapping.Field errorField,
                    declaredLocal declarations IdentityLocalDeclaration.TryValue mapping local,
                    typeOf typeId,
                    failure callFailure'
                )
            | BoundAwait(site, operand) ->
                let site =
                    match site with
                    | ExplicitAwait -> ExplicitAwait
                    | AwaitForProtocol target -> AwaitForProtocol(mapping.Function target)

                BoundAwait(site, expression' operand)
            | BoundScratchAllocator(local, length) ->
                BoundScratchAllocator(
                    declaredLocal declarations IdentityLocalDeclaration.ScratchAllocator mapping local,
                    extent mapping length
                )

        { Kind = kind
          Type = typeOf value.Type
          Origin = mapping.Range value.Origin }

    and private arm declarations mapping (value: BoundMatchArm) =
        { Pattern = pattern declarations mapping value.Pattern
          Selection = Option.map mapping.Type value.Selection
          Condition = Option.map (expressionWithDeclarations declarations mapping) value.Condition
          Value = expressionWithDeclarations declarations mapping value.Value
          Origin = mapping.Range value.Origin }

    and private statementWithDeclarations declarations mapping (value: BoundStatement) : BoundStatement =
        let expression' = expressionWithDeclarations declarations mapping
        let statements = List.map (statementWithDeclarations declarations mapping)
        let range = mapping.Range

        match value with
        | BoundLocalDeclaration(local, mutable', initializer, origin) ->
            BoundLocalDeclaration(
                declaredLocal declarations IdentityLocalDeclaration.DefinedValue mapping local,
                mutable',
                expression' initializer,
                range origin
            )
        | BoundAssignment(local, value, origin) -> BoundAssignment(mapping.Local local, expression' value, range origin)
        | BoundFieldAssignment(place, value, origin) ->
            BoundFieldAssignment(expression' place, expression' value, range origin)
        | BoundExpressionStatement(value, origin) -> BoundExpressionStatement(expression' value, range origin)
        | BoundReturn(local, value, origin) ->
            BoundReturn(
                declaredLocal declarations IdentityLocalDeclaration.ReturnValue mapping local,
                expression' value,
                range origin
            )
        | BoundIf(condition, whenTrue, whenFalse, origin) ->
            BoundIf(expression' condition, statements whenTrue, statements whenFalse, range origin)
        | BoundWhile(condition, body, origin) -> BoundWhile(expression' condition, statements body, range origin)
        | BoundLoop(body, origin) -> BoundLoop(statements body, range origin)
        | BoundBreak origin -> BoundBreak(range origin)
        | BoundContinue origin -> BoundContinue(range origin)
        | BoundDefer(cleanup, target, captures, origin) ->
            BoundDefer(
                declaredCleanup declarations IdentityCleanupDeclaration.DeferCleanup mapping cleanup,
                mapping.Function target,
                captures
                |> List.map (fun (local, mode, typeId, held) ->
                    mapping.Local local, mode, mapping.Type typeId, Option.map mapping.Cleanup held),
                range origin
            )
        | BoundUse(cleanup, local, target, value, origin) ->
            let target =
                match target with
                | StaticCleanupTarget function' -> StaticCleanupTarget(mapping.Function function')
                | CallableEnvironmentCleanupTarget typeId -> CallableEnvironmentCleanupTarget(mapping.Type typeId)

            BoundUse(
                declaredCleanup declarations IdentityCleanupDeclaration.UseCleanup mapping cleanup,
                declaredLocal declarations IdentityLocalDeclaration.UseValue mapping local,
                target,
                expression' value,
                range origin
            )
        | BoundAwaitFor(body, origin) -> BoundAwaitFor(statements body, range origin)
        | BoundBlock(body, origin) -> BoundBlock(statements body, range origin)

    let private parameter declarations mapping (value: BoundParameter) =
        { value with
            LocalId = declaredLocal declarations IdentityLocalDeclaration.ParameterValue mapping value.LocalId
            Type = mapping.Type value.Type
            Origin = mapping.Range value.Origin }

    /// Rewrites every identity of one bound function.
    let functionWithDeclarations declarations mapping (value: BoundFunction) =
        { value with
            FunctionId = mapping.Function value.FunctionId
            BodyId = mapping.Body value.BodyId
            OwnerTypeId = Option.map mapping.Type value.OwnerTypeId
            ConformanceId = Option.map mapping.Conformance value.ConformanceId
            Parameters = List.map (parameter declarations mapping) value.Parameters
            TakeFailureDispositions = takeFailures mapping value.TakeFailureDispositions
            ResultType = mapping.Type value.ResultType
            FailureType = Option.map mapping.Type value.FailureType
            Body =
                { ResultType = mapping.Type value.Body.ResultType
                  FailureType = Option.map mapping.Type value.Body.FailureType
                  Parameters = List.map (parameter None mapping) value.Body.Parameters
                  Statements = List.map (statementWithDeclarations declarations mapping) value.Body.Statements }
            Origin = mapping.Range value.Origin }

    /// Ordinary rewrites observe no declarations and prepare no retained state.
    let expression mapping value =
        expressionWithDeclarations None mapping value

    let statement mapping value =
        statementWithDeclarations None mapping value

    let function' mapping value =
        functionWithDeclarations None mapping value
