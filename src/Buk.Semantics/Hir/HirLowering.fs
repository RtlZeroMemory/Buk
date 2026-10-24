// What this file is:
// The HirLowering raw producer.
// What it does:
// Maps bound executable or library semantics into ordered typed HIR.
// Why and how:
// It preserves semantic identities, origin and evaluation order and obtains primitive authority from the trusted seal owner.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

module internal HirLowering =
    // A raw lowering product carries no admission. Both trees and the exact unsafe
    // lookup answers retain their complete stable reference meaning alongside ranks.
    type private LoweredBodyProduct =
        | CapturedBody of
            body: HirBody *
            bodyReferences: HirIdentityCatalog.ObservedReferences *
            unsafeReads: (TextRange * string option) list *
            readReferences: HirIdentityCatalog.ObservedReferences
        | UnretainedBody of HirBody

    let private unsafeReadMapping (mapping: IdentityMapping) reads =
        reads |> List.map (fun (range, reason) -> mapping.Range range, reason)

    let private bodyFingerprint =
        function
        | CapturedBody(body, references, reads, readReferences) ->
            StructuralFingerprint.ofValue (
                "buk.hir.lowered-body.v1",
                body,
                HirIdentityCatalog.referenceFingerprint references,
                reads,
                HirIdentityCatalog.referenceFingerprint readReferences
            )
        | UnretainedBody body -> StructuralFingerprint.ofValue ("buk.hir.unretained-body.v1", body)

    open HirAuthority

    let private lowerConversion conversion =
        match conversion with
        | BoundFailureIdentity -> HirFailureIdentity
        | BoundFailureFrom functionId -> HirFailureFrom functionId
        | BoundFailureSet(source, target, members) -> HirFailureSetConversion(source, target, members)

    let private lowerCallFailure failure =
        match failure with
        | BoundPropagate conversion -> HirPropagate(lowerConversion conversion)
        | BoundCapture -> HirCapture

    let rec private lowerPattern pattern =
        match pattern with
        | BoundWildcard -> HirWildcard
        | BoundBinding(local, take, origin) -> HirBinding(local, take, origin)
        | BoundScalarPattern(typeId, lower, upper) -> HirScalarPattern(typeId, lower, upper)
        | BoundBooleanPattern value -> HirBooleanPattern value
        | BoundAlternativePattern members -> HirAlternativePattern(List.map lowerPattern members)
        | BoundCasePattern(typeId, caseId, payload) -> HirCasePattern(typeId, caseId, payload |> List.map lowerPattern)
        | BoundProductPattern(typeId, fields) ->
            HirProductPattern(typeId, fields |> List.map (fun (field, pattern) -> field, lowerPattern pattern))

    let rec private lowerExpression (expression: BoundExpression) : HirExpression =
        let kind =
            match expression.Kind with
            | BoundConstantParameter parameter -> HirConstantParameter parameter
            | BoundAssociatedConstant selection -> HirAssociatedConstant selection
            | BoundInt32Constant value -> HirInt32Constant value
            | BoundFloatConstant bits -> HirFloatConstant bits
            | BoundInt64Constant value -> HirInt64Constant value
            | BoundUnsignedConstant value -> HirUnsignedConstant value
            | BoundStringConstant value -> HirStringConstant value
            | BoundBooleanConstant value -> HirBooleanConstant value
            | BoundUnitConstant -> HirUnitConstant
            | BoundLocal local -> HirLocal local
            | BoundFunctionAddress target -> HirFunctionAddress target
            | BoundInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                HirInterfaceMethodAddress(subject, interfaceId, target, arguments)
            | BoundTransfer(retires, disarm, value) -> HirTransfer(retires, disarm, lowerExpression value)
            | BoundPass(index, mode, retires, disarm, value) ->
                HirPass(index, mode, retires, disarm, lowerExpression value)
            | BoundCall(target, failureType, failure, arguments) ->
                HirCall(
                    target,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression
                )
            | BoundCallableCall(callable, failureType, failure, arguments) ->
                HirCallableCall(
                    lowerExpression callable,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression
                )
            | BoundClosedThunk(target, captures, resultType, failureType) ->
                HirClosedThunk(
                    target,
                    captures |> List.map (fun (field, value) -> field, lowerExpression value),
                    resultType,
                    failureType
                )
            | BoundBoxCreate(payloadType, failure, arguments) ->
                HirBoxCreate(payloadType, lowerCallFailure failure, arguments |> List.map lowerExpression)
            | BoundListReserve(receiver, additional, failure) ->
                HirListReserve(lowerExpression receiver, lowerExpression additional, lowerCallFailure failure)
            | BoundListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) ->
                HirListAdd(
                    smallList,
                    lowerExpression receiver,
                    lowerExpression value,
                    rejectedType,
                    valueField,
                    errorField,
                    lowerCallFailure failure
                )
            | BoundSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) ->
                HirSmallListSet(
                    lowerExpression receiver,
                    lowerExpression index,
                    lowerExpression value,
                    rejectedType,
                    valueField,
                    errorField,
                    lowerCallFailure failure
                )
            | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, arguments, interfaceArguments) ->
                HirInterfaceCall(
                    subject,
                    interfaceId,
                    target,
                    failureType,
                    failure |> Option.map lowerCallFailure,
                    arguments |> List.map lowerExpression,
                    interfaceArguments
                )
            | BoundOpaquePack(implementer, value) -> HirOpaquePack(implementer, lowerExpression value)
            | BoundErasedPack(implementer, interfaceId, value) ->
                HirErasedPack(implementer, interfaceId, lowerExpression value)
            | BoundUnary(BoundNegate, operand) -> HirUnary(HirNegate, lowerExpression operand)
            | BoundUnary(BoundNot, operand) -> HirUnary(HirNot, lowerExpression operand)
            | BoundUnary(BoundBitNot, operand) -> HirUnary(HirBitNot, lowerExpression operand)
            | BoundUnary(BoundIntegerConvert mode, operand) -> HirUnary(HirIntegerConvert mode, lowerExpression operand)
            | BoundUnary(BoundNullPointer, operand) -> HirUnary(HirNullPointer, lowerExpression operand)
            | BoundUnary(BoundPointerNullable, operand) -> HirUnary(HirPointerNullable, lowerExpression operand)
            | BoundUnary(BoundPointerIsNotNull, operand) -> HirUnary(HirPointerIsNotNull, lowerExpression operand)
            | BoundUnary(BoundBorrowPlace, operand) -> HirUnary(HirBorrowPlace, lowerExpression operand)
            | BoundUnary(BoundViewRead, operand) -> HirUnary(HirViewRead, lowerExpression operand)
            | BoundUnary(BoundPointerRead, operand) -> HirUnary(HirPointerRead, lowerExpression operand)
            | BoundUnary(BoundPointerTake, operand) -> HirUnary(HirPointerTake, lowerExpression operand)
            | BoundUnary(BoundOwnedArrayAsPointer, operand) -> HirUnary(HirOwnedArrayAsPointer, lowerExpression operand)
            | BoundUnary(BoundPointerReinterpret, operand) -> HirUnary(HirPointerReinterpret, lowerExpression operand)
            | BoundUnary(BoundViewFromRaw evidence, operand) ->
                HirUnary(HirViewFromRaw evidence, lowerExpression operand)
            | BoundUnary(BoundMutViewFromRaw evidence, operand) ->
                HirUnary(HirMutViewFromRaw evidence, lowerExpression operand)
            | BoundUnary(BoundAssumeNonNull, operand) -> HirUnary(HirAssumeNonNull, lowerExpression operand)
            | BoundUnary(BoundOutTake, operand) -> HirUnary(HirOutTake, lowerExpression operand)
            | BoundUnary(BoundAssumeInit, operand) -> HirUnary(HirAssumeInit, lowerExpression operand)
            | BoundUnary(BoundUninitCreate, operand) -> HirUnary(HirUninitCreate, lowerExpression operand)
            | BoundUnary(BoundStringByteCount, operand) -> HirUnary(HirStringByteCount, lowerExpression operand)
            | BoundUnary(BoundStringAsBytes, operand) -> HirUnary(HirStringAsBytes, lowerExpression operand)
            | BoundUnary(BoundBoxGet, operand) -> HirUnary(HirBoxGet, lowerExpression operand)
            | BoundUnary(BoundBoxGetMut, operand) -> HirUnary(HirBoxGetMut, lowerExpression operand)
            | BoundUnary(BoundBoxIntoInner, operand) -> HirUnary(HirBoxIntoInner, lowerExpression operand)
            | BoundUnary(BoundSharedGet, operand) -> HirUnary(HirSharedGet, lowerExpression operand)
            | BoundUnary(BoundSharedRetain, operand) -> HirUnary(HirSharedRetain, lowerExpression operand)
            | BoundUnary(BoundSharedDowngrade, operand) -> HirUnary(HirSharedDowngrade, lowerExpression operand)
            | BoundUnary(BoundSharedRelease, operand) -> HirUnary(HirSharedRelease, lowerExpression operand)
            | BoundUnary(BoundWeakUpgrade, operand) -> HirUnary(HirWeakUpgrade, lowerExpression operand)
            | BoundUnary(BoundWeakRelease, operand) -> HirUnary(HirWeakRelease, lowerExpression operand)
            | BoundUnary(BoundSpanCount, operand) -> HirUnary(HirSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanCount, operand) -> HirUnary(HirMutableSpanCount, lowerExpression operand)
            | BoundUnary(BoundMutableSpanAsSpan, operand) -> HirUnary(HirMutableSpanAsSpan, lowerExpression operand)
            | BoundUnary(BoundSpanAsPointer, operand) -> HirUnary(HirSpanAsPointer, lowerExpression operand)
            | BoundUnary(BoundMutableSpanAsPointer, operand) ->
                HirUnary(HirMutableSpanAsPointer, lowerExpression operand)
            | BoundUnary(BoundSpanUtf8View, operand) -> HirUnary(HirSpanUtf8View, lowerExpression operand)
            | BoundUnary(BoundSpanIter, operand) -> HirUnary(HirSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanIter, operand) -> HirUnary(HirMutableSpanIter, lowerExpression operand)
            | BoundUnary(BoundMutableSpanMut, operand) -> HirUnary(HirMutableSpanMut, lowerExpression operand)
            | BoundUnary(BoundSpanNext, operand) -> HirUnary(HirSpanNext, lowerExpression operand)
            | BoundUnary(BoundMutableSpanNext, operand) -> HirUnary(HirMutableSpanNext, lowerExpression operand)
            | BoundUnary(BoundFixedArrayCount, operand) -> HirUnary(HirFixedArrayCount, lowerExpression operand)
            | BoundUnary(BoundFixedArrayAsSpan, operand) -> HirUnary(HirFixedArrayAsSpan, lowerExpression operand)
            | BoundUnary(BoundFixedArrayAsMutableSpan, operand) ->
                HirUnary(HirFixedArrayAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundListCount, operand) -> HirUnary(HirListCount, lowerExpression operand)
            | BoundUnary(BoundListCapacity, operand) -> HirUnary(HirListCapacity, lowerExpression operand)
            | BoundUnary(BoundListIsEmpty, operand) -> HirUnary(HirListIsEmpty, lowerExpression operand)
            | BoundUnary(BoundListAsSpan, operand) -> HirUnary(HirListAsSpan, lowerExpression operand)
            | BoundUnary(BoundListAsMutableSpan, operand) -> HirUnary(HirListAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundListIntoIter, operand) -> HirUnary(HirListIntoIter, lowerExpression operand)
            | BoundUnary(BoundListNext, operand) -> HirUnary(HirListNext, lowerExpression operand)
            | BoundUnary(BoundOwnedArrayFromList, operand) -> HirUnary(HirOwnedArrayFromList, lowerExpression operand)
            | BoundUnary(BoundSmallListCreate, operand) -> HirUnary(HirSmallListCreate, lowerExpression operand)
            | BoundUnary(BoundSmallListDischargeRemaining, operand) ->
                HirUnary(HirSmallListDischargeRemaining, lowerExpression operand)
            | BoundUnary(BoundListDischargeRemaining, operand) ->
                HirUnary(HirListDischargeRemaining, lowerExpression operand)
            | BoundUnary(BoundSmallListCount, operand) -> HirUnary(HirSmallListCount, lowerExpression operand)
            | BoundUnary(BoundSmallListCapacity, operand) -> HirUnary(HirSmallListCapacity, lowerExpression operand)
            | BoundUnary(BoundSmallListClear, operand) -> HirUnary(HirSmallListClear, lowerExpression operand)
            | BoundUnary(BoundSmallListIntoIter, operand) -> HirUnary(HirSmallListIntoIter, lowerExpression operand)
            | BoundUnary(BoundSmallListAsSpan, operand) -> HirUnary(HirSmallListAsSpan, lowerExpression operand)
            | BoundUnary(BoundSmallListAsMutableSpan, operand) ->
                HirUnary(HirSmallListAsMutableSpan, lowerExpression operand)
            | BoundUnary(BoundRetainedCallbackFinish target, operand) ->
                HirUnary(HirRetainedCallbackFinish target, lowerExpression operand)
            | BoundUnary(BoundProcessArgumentCount target, operand) ->
                HirUnary(HirProcessArgumentCount target, lowerExpression operand)
            | BoundUnary(BoundProcessArgument target, operand) ->
                HirUnary(HirProcessArgument target, lowerExpression operand)
            | BoundUnary(BoundRangeIsEmpty, operand) -> HirUnary(HirRangeIsEmpty, lowerExpression operand)
            | BoundUnary(BoundRangeTryLength, operand) -> HirUnary(HirRangeTryLength, lowerExpression operand)
            | BoundUnary(BoundRangeIter, operand) -> HirUnary(HirRangeIter, lowerExpression operand)
            | BoundUnary(BoundRangeIterNext, operand) -> HirUnary(HirRangeIterNext, lowerExpression operand)
            | BoundUnary(BoundRangeIterRev, operand) -> HirUnary(HirRangeIterRev, lowerExpression operand)
            | BoundAtomicOperation(operation, plan, operands) ->
                HirAtomicOperation(operation, plan, operands |> List.map lowerExpression)
            | BoundIntegerNamed(operation, operands) -> HirIntegerNamed(operation, operands |> List.map lowerExpression)
            | BoundFloatOperation(operation, operands) ->
                HirFloatOperation(operation, operands |> List.map lowerExpression)
            | BoundStructuredCallbackScope(target, operands) ->
                HirStructuredCallbackScope(target, operands |> List.map lowerExpression)
            | BoundMutableSpanGetDisjointMutChecked(left, right, errorType, outOfBounds, duplicate, failure) ->
                HirMutableSpanGetDisjointMutChecked(
                    lowerExpression left,
                    lowerExpression right,
                    errorType,
                    outOfBounds,
                    duplicate,
                    failure |> lowerCallFailure
                )
            | BoundBinary(left, operation, right) ->
                let operation =
                    match operation with
                    | BoundAnd -> HirAnd
                    | BoundOr -> HirOr
                    | BoundAdd -> HirAdd
                    | BoundSubtract -> HirSubtract
                    | BoundMultiply -> HirMultiply
                    | BoundDivide -> HirDivide
                    | BoundRemainder -> HirRemainder
                    | BoundBitAnd -> HirBitAnd
                    | BoundBitOr -> HirBitOr
                    | BoundBitXor -> HirBitXor
                    | BoundShiftLeft -> HirShiftLeft
                    | BoundShiftRight -> HirShiftRight
                    | BoundEqual -> HirEqual
                    | BoundNotEqual -> HirNotEqual
                    | BoundLess -> HirLess
                    | BoundLessEqual -> HirLessEqual
                    | BoundGreater -> HirGreater
                    | BoundGreaterEqual -> HirGreaterEqual
                    | BoundPointerWrite -> HirPointerWrite
                    | BoundPointerOffset -> HirPointerOffset
                    | BoundStringGetByteChecked -> HirStringGetByteChecked
                    | BoundSpanPrefix -> HirSpanPrefix
                    | BoundSpanSuffix -> HirSpanSuffix
                    | BoundMutableSpanSplitAt -> HirMutableSpanSplitAt
                    | BoundMutableSpanGetDisjointMut -> HirMutableSpanGetDisjointMut
                    | BoundSpanFromRaw evidence -> HirSpanFromRaw evidence
                    | BoundMutableSpanFromRaw evidence -> HirMutableSpanFromRaw evidence
                    | BoundSpanGetChecked -> HirSpanGetChecked
                    | BoundMutableSpanGetChecked -> HirMutableSpanGetChecked
                    | BoundMutableSpanGetMutChecked -> HirMutableSpanGetMutChecked
                    | BoundFixedArrayGetChecked -> HirFixedArrayGetChecked
                    | BoundFixedArrayGetMutChecked -> HirFixedArrayGetMutChecked
                    | BoundFixedArrayIndex -> HirFixedArrayIndex
                    | BoundViewSet -> HirViewSet
                    | BoundViewReplace -> HirViewReplace
                    | BoundFixedArrayIntoIter -> HirFixedArrayIntoIter
                    | BoundListGetChecked -> HirListGetChecked
                    | BoundListAddReserved -> HirListAddReserved
                    | BoundSmallListRemove -> HirSmallListRemove
                    | BoundSmallListDrain -> HirSmallListDrain
                    | BoundRetainedCallbackStart target -> HirRetainedCallbackStart target
                    | BoundScopeSpawn target -> HirScopeSpawn target
                    | BoundStructuredChildStart target -> HirStructuredChildStart target
                    | BoundRangeContains -> HirRangeContains
                    | BoundRangeIterStepBy -> HirRangeIterStepBy
                    | BoundSpanSlice -> HirSpanSlice
                    | BoundMutableSpanSlice -> HirMutableSpanSlice

                HirBinary(lowerExpression left, operation, lowerExpression right)
            | BoundProduct(typeId, fields) ->
                HirProduct(typeId, fields |> List.map (fun (field, value) -> field, lowerExpression value))
            | BoundFixedArray values -> HirFixedArray(values |> List.map lowerExpression)
            | BoundFixedArrayRepeat(value, length) -> HirFixedArrayRepeat(lowerExpression value, length)
            | BoundField(receiver, field) -> HirField(lowerExpression receiver, field)
            | BoundSumCase(typeId, caseId, payload) -> HirSumCase(typeId, caseId, payload |> List.map lowerExpression)
            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                HirMatch(
                    lowerExpression subject,
                    subjectLocal,
                    arms
                    |> List.map (fun arm ->
                        { Pattern = lowerPattern arm.Pattern
                          Selection = arm.Selection
                          Condition = arm.Condition |> Option.map lowerExpression
                          Value = lowerExpression arm.Value
                          Origin = arm.Origin }),
                    resultLocal
                )
            | BoundIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                HirIs(lowerExpression subject, subjectLocal, lowerPattern pattern, resultLocal, negated)
            | BoundFail(local, value, failureType, failure) ->
                HirFail(local, lowerExpression value, failureType, lowerCallFailure failure)
            | BoundPanic -> HirPanic
            | BoundTrap -> HirTrap
            | BoundCatch(value, errorLocal, handler, resultLocal) ->
                HirCatch(lowerExpression value, errorLocal, lowerExpression handler, resultLocal)
            | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                HirAttempt(lowerExpression value, okCase, errorCase, resultLocal, errorLocal)
            | BoundTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                HirTryResult(
                    lowerExpression value,
                    okCase,
                    okField,
                    errorCase,
                    errorField,
                    resultLocal,
                    failureType,
                    lowerCallFailure failure
                )
            | BoundAwait(site, value) -> HirAwait(site, lowerExpression value)
            | BoundScratchAllocator(local, capacity) -> HirScratchAllocator(local, capacity)
            | BoundBlockValue(statements, tail) ->
                HirBlockValue(List.map lowerStatement statements, lowerExpression tail)

        { Kind = kind
          Type = expression.Type
          Origin = expression.Origin }

    and private lowerStatement (statement: BoundStatement) : HirStatement =
        match statement with
        | BoundLocalDeclaration(local, mutable', value, origin) ->
            HirLocalDeclaration(local, mutable', lowerExpression value, origin)
        | BoundAssignment(local, value, origin) -> HirAssignment(local, lowerExpression value, origin)
        | BoundFieldAssignment(target, value, origin) ->
            HirFieldAssignment(lowerExpression target, lowerExpression value, origin)
        | BoundExpressionStatement(value, origin) -> HirExpressionStatement(lowerExpression value, origin)
        | BoundReturn(local, value, origin) -> HirReturn(local, lowerExpression value, origin)
        | BoundIf(condition, whenTrue, whenFalse, origin) ->
            HirIf(
                lowerExpression condition,
                List.map lowerStatement whenTrue,
                List.map lowerStatement whenFalse,
                origin
            )
        | BoundWhile(condition, body, origin) ->
            HirWhile(lowerExpression condition, List.map lowerStatement body, origin)
        | BoundLoop(body, origin) -> HirLoop(List.map lowerStatement body, origin)
        | BoundBreak origin -> HirBreak origin
        | BoundContinue origin -> HirContinue origin
        | BoundDefer(cleanupId, target, captures, origin) -> HirDefer(cleanupId, target, captures, origin)
        | BoundUse(cleanupId, local, target, value, origin) ->
            HirUse(cleanupId, local, target, lowerExpression value, origin)
        | BoundAwaitFor(body, origin) -> HirAwaitFor(List.map lowerStatement body, origin)
        | BoundBlock(body, origin) -> HirBlock(List.map lowerStatement body, origin)

    let lowerTypeDefinition (definition: SemanticTypeDefinition) =
        { TypeId = definition.TypeId
          Name = definition.Name
          Representation = definition.Representation
          Sealed = definition.Sealed
          InlineOpaque = definition.InlineOpaque
          ModuleOwned = definition.ModuleOwned
          MoveOnlyRoot = definition.MoveOnlyRoot
          MustDropRoot = definition.MustDropRoot
          NoSendRoot = definition.NoSendRoot
          NoSuspendRoot = definition.NoSuspendRoot
          EmptyCaseUpdateEligible = OwnershipObligations.semanticEmptyCaseUpdateEligible definition
          Kind =
            match definition.Kind with
            | StructType -> HirStruct
            | ViewStructType -> HirViewStruct
            | TupleType elements -> HirTuple elements
            | EnumType -> HirEnum
            | FlagsEnumType -> HirFlagsEnum
            | UnionType -> HirUnion
            | FailureSetType members -> HirFailureSet members
            | OpaqueType representation -> HirOpaque representation
            | ErasedInterfaceType interfaceId -> HirErasedInterface interfaceId
            | BoxType payload -> HirBox payload
            | ViewType payload -> HirView payload
            | MutViewType payload -> HirMutView payload
            | SpanType payload -> HirSpan payload
            | MutableSpanType payload -> HirMutableSpan payload
            | ListType payload -> HirList payload
            | SmallListType(payload, storage, capacity) -> HirSmallList(payload, storage, capacity)
            | SmallListIteratorType owner -> HirSmallListIterator owner
            | OwnedArrayType payload -> HirOwnedArray payload
            | SharedType payload -> HirShared payload
            | WeakType payload -> HirWeak payload
            | AtomicType payload -> HirAtomic payload
            | RawPointerType(kind, payload) -> HirRawPointer(kind, payload)
            | CFunctionPointerType(convention, parameters, result) ->
                HirCFunctionPointer(convention, parameters, result)
            | CallableType contract -> HirCallable contract
          Fields =
            definition.Fields
            |> List.map (fun field ->
                { FieldId = field.FieldId
                  Name = field.Name
                  Type = field.Type })
          Cases =
            definition.Cases
            |> List.map (fun case ->
                { CaseId = case.CaseId
                  Name = case.Name
                  Fields =
                    case.Fields
                    |> List.map (fun field ->
                        { FieldId = field.FieldId
                          Name = field.Name
                          Type = field.Type })
                  DiscriminantBits = case.DiscriminantBits
                  FlagsRole = case.FlagsRole })
          FiniteScalar = definition.FiniteScalar }

    let private lowerCore (reuse: (BodyReuseInputs * BuiltinTypes) option) (program: ExecutableProgram) : HirProgram =
        let reuse = reuse |> Option.filter (fun (inputs, _) -> inputs.Queries.Retained)

        match reuse with
        | Some(inputs, _) -> inputs.Cancellation.ThrowIfCancellationRequested()
        | None -> ()

        let catalog =
            reuse
            |> Option.map (fun (_, builtins) -> HirIdentityCatalog.prepareBound builtins program.Module)

        let sourceCoordinates = BodyReuse.coordinates program.Module

        let applicationEffects =
            [ yield!
                  program.Module.FunctionTemplates
                  |> List.map (fun template ->
                      template.Function.FunctionId, (template.Function.Effects, template.Function.Blocking))
              yield!
                  program.Module.ImportedFunctionTemplates
                  |> List.map (fun template -> template.FunctionId, (template.Effects, template.Blocking))
              yield!
                  program.Module.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, (method'.Effects, method'.Blocking)) ]
            |> Map.ofList

        // Unsafe operations are final program facts. Every body reads the same table;
        // preserve source order so a repeated site keeps the existing last reason.
        let unsafeReasons = Dictionary<TextRange, string>()

        program.Module.UnsafeOperations
        |> List.iter (fun operation ->
            if operation.Category = UnsafeCall then
                unsafeReasons[operation.Origin] <- operation.Reason)

        let unsafeCallSites observe statements =
            let rec statementExpressions =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> [ value ]
                | HirFieldAssignment(target, value, _) -> [ target; value ]
                | HirIf(condition, whenTrue, whenFalse, _) ->
                    condition
                    :: (List.collect statementExpressions whenTrue
                        @ List.collect statementExpressions whenFalse)
                | HirWhile(condition, body, _) -> condition :: List.collect statementExpressions body
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> List.collect statementExpressions body
                | _ -> []

            let pending = Stack<HirExpression>()
            let sites = ResizeArray<HirUnsafeCallSite>()
            statements |> List.collect statementExpressions |> List.iter pending.Push

            while pending.Count > 0 do
                let expression = pending.Pop()

                let reason = unsafeReasons.TryGetValue expression.Origin

                match observe with
                | Some capture ->
                    match expression.Kind with
                    | HirFunctionAddress _
                    | HirCall _
                    | HirCallableCall _ ->
                        capture (
                            expression.Origin,
                            match reason with
                            | true, reason -> Some reason
                            | _ -> None
                        )
                    | _ -> ()
                | None -> ()

                match reason, expression.Kind with
                | (true, reason), HirFunctionAddress target
                | (true, reason), HirCall(target, _, _, _) ->
                    sites.Add
                        { Target = HirUnsafeFunction target
                          Origin = expression.Origin
                          Reason = reason }
                | (true, reason), HirCallableCall(callable, _, _, _) ->
                    sites.Add
                        { Target = HirUnsafeCallable callable.Type
                          Origin = expression.Origin
                          Reason = reason }
                | _ -> ()

                HirExpression.children expression |> List.iter pending.Push

            sites |> Seq.toList

        let functionKeys = lazy (FunctionKeys.programFunctionKeys program.Module)

        let freshBody observe (function': BoundFunction) =
            let statements = function'.Body.Statements |> List.map lowerStatement

            { BodyId = function'.BodyId
              FunctionId = function'.FunctionId
              // The declaring module the binder recorded (MD1); unsafe sites are keyed by it. A missing
              // record is an invariant failure, never a primary-module guess.
              ModuleName =
                match Map.tryFind function'.FunctionId program.Module.Modules.Functions with
                | Some module' -> module'
                | None -> invalidOp $"no declaring module is recorded for function {function'.Name}"
              Name = function'.Name
              StableKey =
                match Map.tryFind function'.FunctionId functionKeys.Value with
                | Some key -> key
                | None -> invalidOp $"no stable key is derived for function {function'.Name}"
              OwnerTypeId = function'.OwnerTypeId
              HasReceiver = function'.HasReceiver
              IsCleanup = function'.IsCleanup
              UnsafeCallerObligation = function'.UnsafeCallerObligation
              Pure = function'.Pure
              NoAlloc = function'.NoAlloc
              NonBlocking = function'.NonBlocking
              Infallible = function'.Infallible
              NoPanic = function'.NoPanic
              NoTrap = function'.NoTrap
              Effects = function'.Effects
              Blocking = function'.Blocking
              CompilerPrimitive = function'.CompilerPrimitive
              ConcurrencyPrimitive = function'.ConcurrencyPrimitive
              RuntimeLinkRole = function'.RuntimeLinkRole
              ActualExecution = function'.ActualExecution
              PublishedExecution = function'.PublishedExecution
              EntersRuntimeHost = function'.EntersRuntimeHost
              Relations = function'.Relations
              AccessSummary = function'.AccessSummary
              Parameters =
                function'.Parameters
                |> List.map (fun parameter ->
                    { LocalId = parameter.LocalId
                      Role = parameter.Role
                      Mode = parameter.Mode
                      Type = parameter.Type
                      Origin = parameter.Origin })
              TakeFailureDispositions = function'.TakeFailureDispositions
              TakeRetentions = function'.TakeRetentions
              ResultType = function'.ResultType
              FailureType = function'.FailureType
              UnsafeCalls = unsafeCallSites observe statements
              Statements = statements
              Origin = function'.Origin }

        let lowerBody (function': BoundFunction) =
            match reuse, catalog with
            | Some(inputs, _), Some catalog ->
                inputs.Cancellation.ThrowIfCancellationRequested()
                inputs.Queries.Count "hir-bodies-lower-demanded"

                let prepared =
                    HirIdentityCatalog.boundScope catalog function'
                    |> Result.bind (fun scope ->
                        HirIdentityCatalog.capture scope BoundRewrite.function' function'
                        |> Result.map (fun (normalized, references) -> scope, normalized, references))

                match prepared with
                | Error _ ->
                    inputs.Queries.Count "hir-bodies-lower-refused"
                    inputs.Queries.Count "hir-bodies-lowered"
                    freshBody None function'
                | Ok(scope, normalized, references) ->
                    let input =
                        StructuralFingerprint.ofValue (
                            "buk.hir.lower-input.v1",
                            normalized,
                            HirIdentityCatalog.referenceFingerprint references,
                            Map.tryFind function'.FunctionId program.Module.Modules.Functions,
                            Map.tryFind function'.FunctionId functionKeys.Value,
                            inputs.Environment
                        )

                    let key =
                        let owner =
                            match Map.tryFind function'.FunctionId functionKeys.Value with
                            | Some owner -> FunctionKeys.text owner
                            | None -> invalidOp $"no stable key is derived for function {function'.Name}"

                        QueryKey.create<LoweredBodyProduct> ("HirLowered:" + owner + "@" + ContentHash.value input)

                    let mutable fresh = None
                    let mutable currentBody = None

                    let current =
                        function
                        | UnretainedBody _ -> false
                        | CapturedBody(body, bodyReferences, reads, readReferences) ->
                            match
                                HirIdentityCatalog.recommit scope HirIdentityRewrite.body body bodyReferences,
                                HirIdentityCatalog.recommit scope unsafeReadMapping reads readReferences
                            with
                            | Ok body, Ok reads when
                                reads
                                |> List.forall (fun (range, expected) ->
                                    let actual =
                                        match unsafeReasons.TryGetValue range with
                                        | true, reason -> Some reason
                                        | _ -> None

                                    actual = expected)
                                ->
                                currentBody <- Some body
                                true
                            | _ -> false

                    let compute () =
                        inputs.Queries.Count "hir-bodies-lowered"
                        let reads = ResizeArray<TextRange * string option>()
                        let body = freshBody (Some reads.Add) function'
                        fresh <- Some body

                        // Lowering maps the final BoundFunction's declarations without
                        // allocating new locals. Its explicit source scope therefore owns
                        // both sides; the two walkers visit parameters in different orders.
                        let captured =
                            HirIdentityCatalog.capture scope HirIdentityRewrite.body body
                            |> Result.bind (fun (normalized, bodyReferences) ->
                                HirIdentityCatalog.capture scope unsafeReadMapping (List.ofSeq reads)
                                |> Result.map (fun (reads, readReferences) ->
                                    CapturedBody(normalized, bodyReferences, reads, readReferences)))

                        match captured with
                        | Ok product -> Ok product
                        | Error _ ->
                            inputs.Queries.Count "hir-bodies-lower-refused"
                            inputs.Queries.MarkTransient()
                            Ok(UnretainedBody body)

                    match
                        inputs.Queries.Evaluate<LoweredBodyProduct, unit>(
                            key,
                            inputs.Cancellation,
                            compute,
                            bodyFingerprint,
                            QueryAccounting.Internal,
                            current = current
                        )
                    with
                    | Ok _ when fresh.IsSome -> fresh.Value
                    | Ok(CapturedBody _) ->
                        inputs.Queries.Count "hir-bodies-lower-replayed"
                        currentBody.Value
                    | Ok(UnretainedBody _) -> invalidOp "an unretained HIR body was reused"
                    | Error QueryError.Cancelled -> raise (System.OperationCanceledException inputs.Cancellation)
                    | Error(QueryError.Capacity capacity) -> QueryWork.raiseCapacity capacity
                    | Error(QueryError.Cycle _) -> invalidOp "HIR body lowering query cycle"
                    | Error(QueryError.Failed _) -> invalidOp "HIR body lowering failed outside its owner"
            | _ -> freshBody None function'

        let applicationConcurrencyPrimitives =
            [ yield!
                  program.Module.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, template.Function.ConcurrencyPrimitive)
              yield!
                  program.Module.ImportedFunctionTemplates
                  |> List.map (fun function' -> function'.FunctionId, function'.ConcurrencyPrimitive) ]
            |> Map.ofList

        let lowerImportedFunction (import: ImportedFunction) : HirImportedFunction =
            { FunctionId = import.FunctionId
              Name = import.Name
              LinkName = import.LinkName
              Ffi = import.Ffi
              UnsafeCallerObligation = import.UnsafeCallerObligation
              OwnerTypeId = import.OwnerTypeId
              ConcurrencyPrimitive = import.ConcurrencyPrimitive
              RuntimeLinkRole = import.RuntimeLinkRole
              IsCleanup = import.IsCleanup
              HasReceiver = import.HasReceiver
              ParameterRoles = import.ParameterRoles
              ParameterModes = import.ParameterModes
              ParameterTypes = import.ParameterTypes
              TakeFailureDispositions = import.TakeFailureDispositions
              TakeRetentions = import.TakeRetentions
              ResultType = import.ResultType
              FailureType = import.FailureType
              Pure = import.Pure
              NoAlloc = import.NoAlloc
              NonBlocking = import.NonBlocking
              Effects = import.Effects
              Blocking = import.Blocking
              MayPanic = import.MayPanic
              MayTrap = import.MayTrap
              ActualExecution = import.ActualExecution
              Execution = import.Execution
              EntersRuntimeHost = import.EntersRuntimeHost
              AsyncAbiDigest = import.AsyncAbiDigest
              Relations = import.Relations
              AccessSummary = import.AccessSummary
              OpaqueAccess =
                import.OpaqueAccess
                |> Option.map (fun access ->
                    { Construction = access.Construction
                      Fields = access.Fields
                      Operations = access.Operations })
              StatedRelations = import.StatedRelations }

        { Context = program.Module.Context
          SourceCoordinates = sourceCoordinates
          ModuleName = program.Module.Name
          IdentityPackage = program.Module.IdentityPackage
          AuthenticatedTypes = program.Module.AuthenticatedTypes
          AuthenticatedProtocols = program.Module.AuthenticatedProtocols
          MainFunctionId = program.Main |> Option.map _.FunctionId
          CExports = program.Module.CExports
          Types = program.Module.Types |> List.map lowerTypeDefinition
          StableTypeKeys = FunctionKeys.programTypeKeys program.Module
          StableInterfaceKeys = FunctionKeys.programInterfaceKeys program.Module
          StableFunctionKeys = functionKeys.Value
          TypeTemplates =
            program.Module.TypeTemplates
            |> List.map (fun template ->
                { Definition = lowerTypeDefinition template.Definition
                  Parameters =
                    template.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  Constraints =
                    template.Constraints
                    |> List.map (fun constraint' ->
                        { Subject = constraint'.Subject
                          InterfaceId = constraint'.InterfaceId
                          Arguments = constraint'.Arguments }) })
          TypeApplications =
            program.Module.TypeApplications
            |> List.map (fun application ->
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments
                  FieldIds = application.FieldIds
                  CaseIds = application.CaseIds
                  Concrete = application.Concrete })
          TypeConstructors = program.Module.TypeConstructors
          TypeAliases = program.Module.TypeAliases
          ConstantArguments = program.Module.ConstantArguments
          FixedArrays =
            program.Module.FixedArrays
            |> List.map (fun array ->
                { TypeId = array.TypeId
                  ElementTypeId = array.ElementTypeId
                  Length = array.Length })
          FunctionTemplates =
            program.Module.FunctionTemplates
            |> List.map (fun template ->
                { Body = lowerBody template.Function
                  Parameters =
                    template.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  GenerativeParameter = template.GenerativeParameter
                  Constraints = template.Constraints })
          FunctionApplications =
            program.Module.FunctionApplications
            |> List.map (fun application ->
                { FunctionId = application.FunctionId
                  BodyId = application.BodyId
                  TemplateFunctionId = application.TemplateFunctionId
                  ConcurrencyPrimitive =
                    Map.tryFind application.TemplateFunctionId applicationConcurrencyPrimitives
                    |> Option.defaultValue None
                  Effects =
                    Map.tryFind application.TemplateFunctionId applicationEffects
                    |> Option.map fst
                    |> Option.defaultValue Set.empty
                  Blocking =
                    Map.tryFind application.TemplateFunctionId applicationEffects
                    |> Option.map snd
                    |> Option.defaultValue BlockingUnknown
                  Arguments = application.Arguments
                  GenerativeDomain = application.GenerativeDomain
                  LocalIds = application.LocalIds
                  InstantiationOrigin = None
                  Concrete = application.Concrete
                  Relations = RelationDescriptor.unspecified })
          ImportedFunctions = program.Module.ImportedFunctions |> List.map lowerImportedFunction
          ImportedFunctionTemplates = program.Module.ImportedFunctionTemplates |> List.map lowerImportedFunction
          ImportedFunctionTemplateBodyIds = Set.empty
          Interfaces =
            program.Module.Interfaces
            |> List.map (fun interface' ->
                { InterfaceId = interface'.InterfaceId
                  SelfTypeId = interface'.SelfTypeId
                  SelfKind = interface'.SelfKind
                  FailureConversion =
                    Map.tryFind FromProtocol program.Module.AuthenticatedProtocols = Some interface'.InterfaceId
                    && interface'.Parameters.Length = 1
                  Parameters =
                    interface'.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  Constraints =
                    interface'.Constraints
                    |> List.map (fun constraint' ->
                        { Subject = constraint'.Subject
                          InterfaceId = constraint'.InterfaceId
                          Arguments = constraint'.Arguments })
                  AssociatedTypes =
                    interface'.AssociatedTypes
                    |> List.map (fun (_, identity, defaultType) -> identity, defaultType)
                  AssociatedConstructors =
                    interface'.AssociatedConstructors
                    |> List.map (fun (_, parameter, defaultType) ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind },
                        defaultType)
                  AssociatedConsts =
                    interface'.AssociatedConsts
                    |> List.map (fun (name, typeId, value) -> name, typeId, (value |> Option.map lowerExpression))
                  AssociatedRelations = interface'.AssociatedRelations
                  Methods =
                    interface'.Methods
                    |> List.map (fun method' ->
                        { FunctionId = method'.FunctionId
                          StableKey =
                            match Map.tryFind method'.FunctionId functionKeys.Value with
                            | Some key -> key
                            | None -> invalidOp $"no stable key is derived for interface slot {method'.Name}"
                          Origin = method'.Origin
                          HasReceiver = method'.HasReceiver
                          Parameters =
                            method'.GenericParameters
                            |> List.map (fun parameter ->
                                { TypeId = parameter.TypeId
                                  Kind = parameter.Kind })
                          Constraints =
                            method'.Constraints
                            |> List.map (fun constraint' ->
                                { Subject = constraint'.Subject
                                  InterfaceId = constraint'.InterfaceId
                                  Arguments = constraint'.Arguments })
                          ParameterNames = method'.ParameterNames
                          ParameterRoles = method'.ParameterRoles
                          ParameterModes = method'.ParameterModes
                          ParameterTypes = method'.ParameterTypes
                          TakeFailureDispositions = method'.TakeFailureDispositions
                          ResultType = method'.ResultType
                          FailureType = method'.FailureType
                          Pure = method'.Pure
                          NoAlloc = method'.NoAlloc
                          NonBlocking = method'.NonBlocking
                          Effects = method'.Effects
                          Blocking = method'.Blocking
                          NoPanic = method'.NoPanic
                          NoTrap = method'.NoTrap
                          Execution = method'.Execution
                          EntersRuntimeHost = method'.EntersRuntimeHost
                          Relations = method'.Relations
                          AccessSummary = method'.AccessSummary
                          RelationApplications = method'.RelationApplications
                          DefaultImplementation = method'.DefaultImplementation
                          HasDefault = method'.HasDefault }) })
          Conformances =
            program.Module.Conformances
            |> List.map (fun conformance ->
                { ConformanceId = conformance.ConformanceId
                  ParentConformanceId = conformance.ParentConformanceId
                  Parameters =
                    conformance.Parameters
                    |> List.map (fun parameter ->
                        { TypeId = parameter.TypeId
                          Kind = parameter.Kind })
                  TargetTypeId = conformance.TargetTypeId
                  Constraints =
                    conformance.Constraints
                    |> List.map (fun value ->
                        { Subject = value.Subject
                          InterfaceId = value.InterfaceId
                          Arguments = value.Arguments })
                  InterfaceId = conformance.InterfaceId
                  InterfaceArguments = conformance.InterfaceArguments
                  AssociatedTypes = conformance.AssociatedTypes |> List.map snd
                  AssociatedConstructors = conformance.AssociatedConstructors |> List.map snd
                  AssociatedConsts = conformance.AssociatedConsts |> List.map (snd >> lowerExpression)
                  AssociatedRelations = conformance.AssociatedRelations
                  MethodBindings = conformance.MethodBindings })
          OpaqueInterfaces =
            program.Module.OpaqueInterfaces
            |> List.map (fun opaque ->
                { TypeId = opaque.TypeId
                  FunctionId = opaque.FunctionId
                  InterfaceId = opaque.InterfaceId
                  InterfaceArguments = opaque.InterfaceArguments
                  ImplementerTypeId = opaque.ImplementerTypeId })
          ErasedInterfaces =
            program.Module.ErasedInterfaces
            |> List.map (fun erased ->
                { TypeId = erased.TypeId
                  InterfaceId = erased.InterfaceId
                  InterfaceArguments = erased.InterfaceArguments })
          EntryFailureReports = program.Module.EntryFailureReports
          CanonicalDisjointFunctionId = program.Module.CanonicalDisjointFunctionId
          TypeModules = HirTypeModules.ofBound program.Module
          PrimitiveAuthority =
            HirPrimitiveAuthority.create
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Set.empty
                Set.empty
                Set.empty
          Bodies = program.Module.Functions |> List.map lowerBody }
        |> sealPrimitiveAuthority

    let lower program = lowerCore None program

    let lowerWithReuse inputs builtins program =
        lowerCore (inputs |> Option.map (fun inputs -> inputs, builtins)) program

    let createUnchecked context moduleName main types bodies =
        { Context = context
          SourceCoordinates = BodyReuse.emptySourceCoordinates
          ModuleName = moduleName
          IdentityPackage = "buk.source"
          AuthenticatedTypes = Map.empty
          AuthenticatedProtocols = Map.empty
          MainFunctionId = Some main
          CExports = []
          Types = types
          StableTypeKeys = Map.empty
          StableInterfaceKeys = Map.empty
          StableFunctionKeys = Map.empty
          TypeTemplates = []
          TypeApplications = []
          TypeConstructors = []
          TypeAliases = []
          ConstantArguments = []
          FixedArrays = []
          FunctionTemplates = []
          FunctionApplications = []
          ImportedFunctions = []
          ImportedFunctionTemplates = []
          ImportedFunctionTemplateBodyIds = Set.empty
          Interfaces = []
          Conformances = []
          OpaqueInterfaces = []
          ErasedInterfaces = []
          EntryFailureReports = Map.empty
          CanonicalDisjointFunctionId = None
          TypeModules =
            types
            |> List.map (fun (definition: HirTypeDefinition) -> definition.TypeId, moduleName)
            |> Map.ofList
          PrimitiveAuthority =
            HirPrimitiveAuthority.create
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Map.empty
                Set.empty
                Set.empty
                Set.empty
          Bodies = bodies }
