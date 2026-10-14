// What this file is:
// HirIdentityRewrite, the total typed identity walk of raw HIR bodies and type metadata.
// What it does:
// Rewrites body headers, parameters, statements, expressions, patterns and cleanup/failure
// facts and type/member/application/array metadata through IdentityMapping. Observing
// mappings enumerate the same identities; metadata transport constructs no admission.
// Why and how:
// Retained HIR/MIR inputs must move into the current snapshot without retaining old dense
// identities or absolute positions. One explicit work stack completes children before their
// parents, including mixed statement/value-block trees, so depth does not consume call stack.
// Semantic leaves use BoundRewrite. No admitted value is constructed here; a refused mapping
// propagates before any complete body is returned to its owning product/admission boundary.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

[<RequireQualifiedAccess>]
module HirIdentityRewrite =
    let fieldDefinition (mapping: IdentityMapping) (value: HirFieldDefinition) =
        { value with
            FieldId = mapping.Field value.FieldId
            Type = mapping.Type value.Type }

    let caseDefinition (mapping: IdentityMapping) (value: HirCaseDefinition) =
        { value with
            CaseId = mapping.Case value.CaseId
            Fields = List.map (fieldDefinition mapping) value.Fields }

    let private typeKind (mapping: IdentityMapping) =
        function
        | HirStruct -> HirStruct
        | HirViewStruct -> HirViewStruct
        | HirEnum -> HirEnum
        | HirFlagsEnum -> HirFlagsEnum
        | HirUnion -> HirUnion
        | HirFailureSet values -> HirFailureSet(List.map mapping.Type values)
        | HirTuple values -> HirTuple(List.map mapping.Type values)
        | HirOpaque value -> HirOpaque(mapping.Type value)
        | HirErasedInterface value -> HirErasedInterface(mapping.Interface value)
        | HirBox value -> HirBox(mapping.Type value)
        | HirView value -> HirView(mapping.Type value)
        | HirMutView value -> HirMutView(mapping.Type value)
        | HirSpan value -> HirSpan(mapping.Type value)
        | HirMutableSpan value -> HirMutableSpan(mapping.Type value)
        | HirList value -> HirList(mapping.Type value)
        | HirSmallList(value, policy, length) ->
            HirSmallList(mapping.Type value, mapping.Type policy, BoundRewrite.extent mapping length)
        | HirSmallListIterator value -> HirSmallListIterator(mapping.Type value)
        | HirOwnedArray value -> HirOwnedArray(mapping.Type value)
        | HirShared value -> HirShared(mapping.Type value)
        | HirWeak value -> HirWeak(mapping.Type value)
        | HirAtomic value -> HirAtomic(mapping.Type value)
        | HirRawPointer(pointer, value) -> HirRawPointer(pointer, mapping.Type value)
        | HirCFunctionPointer(convention, values, result) ->
            HirCFunctionPointer(convention, List.map mapping.Type values, mapping.Type result)
        | HirCallable value -> HirCallable(BoundRewrite.callable mapping value)

    let typeDefinition (mapping: IdentityMapping) (value: HirTypeDefinition) =
        { value with
            TypeId = mapping.Type value.TypeId
            Kind = typeKind mapping value.Kind
            Fields = List.map (fieldDefinition mapping) value.Fields
            Cases = List.map (caseDefinition mapping) value.Cases
            FiniteScalar =
                value.FiniteScalar
                |> Option.map (fun facts ->
                    { facts with
                        IntegerType = mapping.Type facts.IntegerType }) }

    let typeApplication (mapping: IdentityMapping) (value: HirTypeApplication) =
        { value with
            TypeId = mapping.Type value.TypeId
            TemplateTypeId = mapping.Type value.TemplateTypeId
            Arguments = List.map mapping.Type value.Arguments
            FieldIds =
                value.FieldIds
                |> List.map (fun (source, target) -> mapping.Field source, mapping.Field target)
            CaseIds =
                value.CaseIds
                |> List.map (fun (source, target) -> mapping.Case source, mapping.Case target) }

    let fixedArray (mapping: IdentityMapping) (value: HirFixedArray) =
        { value with
            TypeId = mapping.Type value.TypeId
            ElementTypeId = mapping.Type value.ElementTypeId
            Length = BoundRewrite.extent mapping value.Length }

    let private unary (mapping: IdentityMapping) =
        function
        | HirViewFromRaw evidence -> HirViewFromRaw(BoundRewrite.evidence mapping evidence)
        | HirMutViewFromRaw evidence -> HirMutViewFromRaw(BoundRewrite.evidence mapping evidence)
        | HirRetainedCallbackFinish target -> HirRetainedCallbackFinish(mapping.Function target)
        | HirProcessArgumentCount target -> HirProcessArgumentCount(mapping.Function target)
        | HirProcessArgument target -> HirProcessArgument(mapping.Function target)
        | HirNegate -> HirNegate
        | HirNot -> HirNot
        | HirBitNot -> HirBitNot
        | HirIntegerConvert mode -> HirIntegerConvert mode
        | HirNullPointer -> HirNullPointer
        | HirPointerNullable -> HirPointerNullable
        | HirPointerIsNotNull -> HirPointerIsNotNull
        | HirViewRead -> HirViewRead
        | HirBorrowPlace -> HirBorrowPlace
        | HirPointerRead -> HirPointerRead
        | HirPointerTake -> HirPointerTake
        | HirOwnedArrayAsPointer -> HirOwnedArrayAsPointer
        | HirPointerReinterpret -> HirPointerReinterpret
        | HirAssumeNonNull -> HirAssumeNonNull
        | HirOutTake -> HirOutTake
        | HirAssumeInit -> HirAssumeInit
        | HirUninitCreate -> HirUninitCreate
        | HirStringByteCount -> HirStringByteCount
        | HirStringAsBytes -> HirStringAsBytes
        | HirBoxGet -> HirBoxGet
        | HirBoxGetMut -> HirBoxGetMut
        | HirBoxIntoInner -> HirBoxIntoInner
        | HirSharedGet -> HirSharedGet
        | HirSharedRetain -> HirSharedRetain
        | HirSharedDowngrade -> HirSharedDowngrade
        | HirSharedRelease -> HirSharedRelease
        | HirWeakUpgrade -> HirWeakUpgrade
        | HirWeakRelease -> HirWeakRelease
        | HirSpanCount -> HirSpanCount
        | HirMutableSpanCount -> HirMutableSpanCount
        | HirMutableSpanAsSpan -> HirMutableSpanAsSpan
        | HirSpanAsPointer -> HirSpanAsPointer
        | HirMutableSpanAsPointer -> HirMutableSpanAsPointer
        | HirSpanUtf8View -> HirSpanUtf8View
        | HirSpanIter -> HirSpanIter
        | HirMutableSpanIter -> HirMutableSpanIter
        | HirMutableSpanMut -> HirMutableSpanMut
        | HirSpanNext -> HirSpanNext
        | HirMutableSpanNext -> HirMutableSpanNext
        | HirFixedArrayCount -> HirFixedArrayCount
        | HirFixedArrayAsSpan -> HirFixedArrayAsSpan
        | HirFixedArrayAsMutableSpan -> HirFixedArrayAsMutableSpan
        | HirListCount -> HirListCount
        | HirListCapacity -> HirListCapacity
        | HirListIsEmpty -> HirListIsEmpty
        | HirListAsSpan -> HirListAsSpan
        | HirListAsMutableSpan -> HirListAsMutableSpan
        | HirListIntoIter -> HirListIntoIter
        | HirListNext -> HirListNext
        | HirListDischargeRemaining -> HirListDischargeRemaining
        | HirOwnedArrayFromList -> HirOwnedArrayFromList
        | HirSmallListCreate -> HirSmallListCreate
        | HirSmallListDischargeRemaining -> HirSmallListDischargeRemaining
        | HirSmallListCount -> HirSmallListCount
        | HirSmallListCapacity -> HirSmallListCapacity
        | HirSmallListClear -> HirSmallListClear
        | HirSmallListIntoIter -> HirSmallListIntoIter
        | HirSmallListAsSpan -> HirSmallListAsSpan
        | HirSmallListAsMutableSpan -> HirSmallListAsMutableSpan
        | HirRangeIsEmpty -> HirRangeIsEmpty
        | HirRangeTryLength -> HirRangeTryLength
        | HirRangeIter -> HirRangeIter
        | HirRangeIterNext -> HirRangeIterNext
        | HirRangeIterRev -> HirRangeIterRev

    let private binary (mapping: IdentityMapping) =
        function
        | HirSpanFromRaw evidence -> HirSpanFromRaw(BoundRewrite.evidence mapping evidence)
        | HirMutableSpanFromRaw evidence -> HirMutableSpanFromRaw(BoundRewrite.evidence mapping evidence)
        | HirRetainedCallbackStart target -> HirRetainedCallbackStart(mapping.Function target)
        | HirScopeSpawn target -> HirScopeSpawn(mapping.Function target)
        | HirStructuredChildStart target -> HirStructuredChildStart(mapping.Function target)
        | HirAnd -> HirAnd
        | HirOr -> HirOr
        | HirAdd -> HirAdd
        | HirSubtract -> HirSubtract
        | HirMultiply -> HirMultiply
        | HirDivide -> HirDivide
        | HirRemainder -> HirRemainder
        | HirBitAnd -> HirBitAnd
        | HirBitOr -> HirBitOr
        | HirBitXor -> HirBitXor
        | HirShiftLeft -> HirShiftLeft
        | HirShiftRight -> HirShiftRight
        | HirEqual -> HirEqual
        | HirNotEqual -> HirNotEqual
        | HirLess -> HirLess
        | HirLessEqual -> HirLessEqual
        | HirGreater -> HirGreater
        | HirGreaterEqual -> HirGreaterEqual
        | HirPointerWrite -> HirPointerWrite
        | HirPointerOffset -> HirPointerOffset
        | HirStringGetByteChecked -> HirStringGetByteChecked
        | HirSpanPrefix -> HirSpanPrefix
        | HirSpanSuffix -> HirSpanSuffix
        | HirMutableSpanSplitAt -> HirMutableSpanSplitAt
        | HirMutableSpanGetDisjointMut -> HirMutableSpanGetDisjointMut
        | HirSpanGetChecked -> HirSpanGetChecked
        | HirMutableSpanGetChecked -> HirMutableSpanGetChecked
        | HirMutableSpanGetMutChecked -> HirMutableSpanGetMutChecked
        | HirFixedArrayGetChecked -> HirFixedArrayGetChecked
        | HirFixedArrayGetMutChecked -> HirFixedArrayGetMutChecked
        | HirFixedArrayIndex -> HirFixedArrayIndex
        | HirViewSet -> HirViewSet
        | HirViewReplace -> HirViewReplace
        | HirFixedArrayIntoIter -> HirFixedArrayIntoIter
        | HirListGetChecked -> HirListGetChecked
        | HirListAddReserved -> HirListAddReserved
        | HirSmallListRemove -> HirSmallListRemove
        | HirSmallListDrain -> HirSmallListDrain
        | HirRangeContains -> HirRangeContains
        | HirRangeIterStepBy -> HirRangeIterStepBy
        | HirSpanSlice -> HirSpanSlice
        | HirMutableSpanSlice -> HirMutableSpanSlice

    let private conversion (mapping: IdentityMapping) =
        function
        | HirFailureIdentity -> HirFailureIdentity
        | HirFailureFrom target -> HirFailureFrom(mapping.Function target)
        | HirFailureSetConversion(source, target, members) ->
            HirFailureSetConversion(
                mapping.Type source,
                mapping.Type target,
                members
                |> List.map (fun (member', target) -> mapping.Type member', Option.map mapping.Function target)
            )

    let private failure mapping =
        function
        | HirPropagate value -> HirPropagate(conversion mapping value)
        | HirCapture -> HirCapture

    // A slot has no source-value default. Its getter is reached only by the parent's completion
    // after all scheduled children finished; an exception leaves no partially rewritten result.
    let private child (steps: ResizeArray<unit -> unit>) rewrite value =
        let mutable result = None
        steps.Add(fun () -> rewrite value (fun rewritten -> result <- Some rewritten))
        fun () -> Option.get result

    let private children steps rewrite values =
        let slots = values |> List.map (child steps rewrite)
        fun () -> slots |> List.map (fun get -> get ())

    let private complete (pending: Stack<unit -> unit>) (steps: ResizeArray<unit -> unit>) compute accept =
        pending.Push(fun () -> accept (compute ()))

        for index = steps.Count - 1 downto 0 do
            pending.Push steps[index]

    /// Rewrites a raw body through the supplied total mappings. This does no retained-product
    /// bookkeeping itself; its caller decides whether normalization/replay is required.
    let bodyWithDeclarations declarations (mapping: IdentityMapping) (value: HirBody) =
        let pending = Stack<unit -> unit>()

        let rec pattern declarations (value: HirPattern) accept =
            let steps = ResizeArray<unit -> unit>()

            let rewritten =
                match value with
                | HirWildcard -> fun () -> HirWildcard
                | HirBooleanPattern value -> fun () -> HirBooleanPattern value
                | HirBinding(local, mutable', origin) ->
                    fun () ->
                        HirBinding(
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.PatternValue mapping local,
                            mutable',
                            mapping.Range origin
                        )
                | HirScalarPattern(typeId, lower, upper) ->
                    fun () -> HirScalarPattern(mapping.Type typeId, lower, upper)
                | HirCasePattern(typeId, caseId, payload) ->
                    let payload = children steps (pattern declarations) payload
                    fun () -> HirCasePattern(mapping.Type typeId, mapping.Case caseId, payload ())
                | HirProductPattern(typeId, fields) ->
                    let fields =
                        fields
                        |> List.map (fun (field, value) -> field, child steps (pattern declarations) value)

                    fun () ->
                        HirProductPattern(
                            mapping.Type typeId,
                            fields |> List.map (fun (field, get) -> mapping.Field field, get ())
                        )
                | HirAlternativePattern members ->
                    let branch = BoundRewrite.alternativeDeclarations declarations

                    let members =
                        members |> List.map (fun member' -> child steps (pattern (branch ())) member')

                    fun () -> HirAlternativePattern(members |> List.map (fun get -> get ()))

            complete pending steps rewritten accept

        and expression (value: HirExpression) accept =
            let steps = ResizeArray<unit -> unit>()
            let pattern = pattern declarations
            let nested = child steps expression
            let many = children steps expression

            let fields values =
                values |> List.map (fun (field, value) -> field, nested value)

            let fields' values =
                values |> List.map (fun (field, get) -> mapping.Field field, get ())

            let kind =
                match value.Kind with
                | HirConstantParameter typeId -> fun () -> HirConstantParameter(mapping.Type typeId)
                | HirAssociatedConstant selection ->
                    fun () -> HirAssociatedConstant(BoundRewrite.associatedSelection mapping selection)
                | HirInt32Constant value -> fun () -> HirInt32Constant value
                | HirFloatConstant value -> fun () -> HirFloatConstant value
                | HirInt64Constant value -> fun () -> HirInt64Constant value
                | HirUnsignedConstant value -> fun () -> HirUnsignedConstant value
                | HirStringConstant value -> fun () -> HirStringConstant value
                | HirBooleanConstant value -> fun () -> HirBooleanConstant value
                | HirUnitConstant -> fun () -> HirUnitConstant
                | HirLocal local -> fun () -> HirLocal(mapping.Local local)
                | HirFunctionAddress target -> fun () -> HirFunctionAddress(mapping.Function target)
                | HirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                    fun () ->
                        HirInterfaceMethodAddress(
                            mapping.Type subject,
                            mapping.Interface interfaceId,
                            mapping.Function target,
                            List.map mapping.Type arguments
                        )
                | HirTransfer(retires, owner, value) ->
                    let value = nested value
                    fun () -> HirTransfer(retires, Option.map mapping.Cleanup owner, value ())
                | HirPass(index, mode, retires, owner, value) ->
                    let value = nested value
                    fun () -> HirPass(index, mode, retires, Option.map mapping.Cleanup owner, value ())
                | HirCall(target, failureType, edge, arguments) ->
                    let arguments = many arguments

                    fun () ->
                        HirCall(
                            mapping.Function target,
                            Option.map mapping.Type failureType,
                            Option.map (failure mapping) edge,
                            arguments ()
                        )
                | HirCallableCall(callable, failureType, edge, arguments) ->
                    let callable, arguments = nested callable, many arguments

                    fun () ->
                        HirCallableCall(
                            callable (),
                            Option.map mapping.Type failureType,
                            Option.map (failure mapping) edge,
                            arguments ()
                        )
                | HirClosedThunk(target, captures, result, failureType) ->
                    let captures = fields captures

                    fun () ->
                        HirClosedThunk(
                            mapping.Function target,
                            fields' captures,
                            mapping.Type result,
                            Option.map mapping.Type failureType
                        )
                | HirBoxCreate(payload, edge, arguments) ->
                    let arguments = many arguments
                    fun () -> HirBoxCreate(mapping.Type payload, failure mapping edge, arguments ())
                | HirListReserve(receiver, additional, edge) ->
                    let receiver, additional = nested receiver, nested additional
                    fun () -> HirListReserve(receiver (), additional (), failure mapping edge)
                | HirListAdd(small, receiver, value, rejected, valueField, errorField, edge) ->
                    let receiver, value = nested receiver, nested value

                    fun () ->
                        HirListAdd(
                            small,
                            receiver (),
                            value (),
                            mapping.Type rejected,
                            mapping.Field valueField,
                            mapping.Field errorField,
                            failure mapping edge
                        )
                | HirSmallListSet(receiver, index, value, rejected, valueField, errorField, edge) ->
                    let receiver, index, value = nested receiver, nested index, nested value

                    fun () ->
                        HirSmallListSet(
                            receiver (),
                            index (),
                            value (),
                            mapping.Type rejected,
                            mapping.Field valueField,
                            mapping.Field errorField,
                            failure mapping edge
                        )
                | HirInterfaceCall(subject, interfaceId, target, failureType, edge, arguments, interfaceArguments) ->
                    let arguments = many arguments

                    fun () ->
                        HirInterfaceCall(
                            mapping.Type subject,
                            mapping.Interface interfaceId,
                            mapping.Function target,
                            Option.map mapping.Type failureType,
                            Option.map (failure mapping) edge,
                            arguments (),
                            List.map mapping.Type interfaceArguments
                        )
                | HirOpaquePack(typeId, value) ->
                    let value = nested value
                    fun () -> HirOpaquePack(mapping.Type typeId, value ())
                | HirErasedPack(typeId, interfaceId, value) ->
                    let value = nested value
                    fun () -> HirErasedPack(mapping.Type typeId, mapping.Interface interfaceId, value ())
                | HirUnary(operation, value) ->
                    let value = nested value
                    fun () -> HirUnary(unary mapping operation, value ())
                | HirBinary(left, operation, right) ->
                    let left, right = nested left, nested right
                    fun () -> HirBinary(left (), binary mapping operation, right ())
                | HirAtomicOperation(operation, plan, values) ->
                    let values = many values
                    fun () -> HirAtomicOperation(operation, BoundRewrite.atomicPlan mapping plan, values ())
                | HirIntegerNamed(operation, values) ->
                    let values = many values
                    fun () -> HirIntegerNamed(operation, values ())
                | HirFloatOperation(operation, values) ->
                    let values = many values
                    fun () -> HirFloatOperation(operation, values ())
                | HirStructuredCallbackScope(target, values) ->
                    let values = many values
                    fun () -> HirStructuredCallbackScope(mapping.Function target, values ())
                | HirMutableSpanGetDisjointMutChecked(left, right, failureType, okCase, errorCase, edge) ->
                    let left, right = nested left, nested right

                    fun () ->
                        HirMutableSpanGetDisjointMutChecked(
                            left (),
                            right (),
                            mapping.Type failureType,
                            mapping.Case okCase,
                            mapping.Case errorCase,
                            failure mapping edge
                        )
                | HirProduct(typeId, values) ->
                    let values = fields values
                    fun () -> HirProduct(mapping.Type typeId, fields' values)
                | HirFixedArray values ->
                    let values = many values
                    fun () -> HirFixedArray(values ())
                | HirFixedArrayRepeat(value, extent) ->
                    let value = nested value
                    fun () -> HirFixedArrayRepeat(value (), BoundRewrite.extent mapping extent)
                | HirField(receiver, field) ->
                    let receiver = nested receiver
                    fun () -> HirField(receiver (), mapping.Field field)
                | HirSumCase(typeId, caseId, values) ->
                    let values = many values
                    fun () -> HirSumCase(mapping.Type typeId, mapping.Case caseId, values ())
                | HirMatch(subject, local, arms, result) ->
                    let subject = nested subject

                    let arms =
                        arms
                        |> List.map (fun arm ->
                            let pattern = child steps pattern arm.Pattern
                            let condition = Option.map nested arm.Condition
                            let value = nested arm.Value

                            fun () ->
                                { Pattern = pattern ()
                                  Selection = Option.map mapping.Type arm.Selection
                                  Condition = Option.map (fun get -> get ()) condition
                                  Value = value ()
                                  Origin = mapping.Range arm.Origin })

                    fun () ->
                        HirMatch(
                            subject (),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.MatchSubject mapping local,
                            arms |> List.map (fun get -> get ()),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.MatchResult mapping result
                        )
                | HirBlockValue(statements, tail) ->
                    let statements, tail = children steps statement statements, nested tail
                    fun () -> HirBlockValue(statements (), tail ())
                | HirIs(value, subject, selected, result, negated) ->
                    let value, selected = nested value, child steps pattern selected

                    fun () ->
                        HirIs(
                            value (),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.IsSubject mapping subject,
                            selected (),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.IsResult mapping result,
                            negated
                        )
                | HirFail(local, value, failureType, edge) ->
                    let value = nested value

                    fun () ->
                        HirFail(
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.FailValue mapping local,
                            value (),
                            mapping.Type failureType,
                            failure mapping edge
                        )
                | HirCatch(value, caught, handler, result) ->
                    let value, handler = nested value, nested handler

                    fun () ->
                        HirCatch(
                            value (),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.CatchError mapping caught,
                            handler (),
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.CatchResult mapping result
                        )
                | HirAttempt(value, okCase, errorCase, success, failure') ->
                    let value = nested value

                    fun () ->
                        HirAttempt(
                            value (),
                            mapping.Case okCase,
                            mapping.Case errorCase,
                            BoundRewrite.declaredLocal
                                declarations
                                IdentityLocalDeclaration.AttemptSuccess
                                mapping
                                success,
                            BoundRewrite.declaredLocal
                                declarations
                                IdentityLocalDeclaration.AttemptError
                                mapping
                                failure'
                        )
                | HirTryResult(value, okCase, okField, errorCase, errorField, local, failureType, edge) ->
                    let value = nested value

                    fun () ->
                        HirTryResult(
                            value (),
                            mapping.Case okCase,
                            mapping.Field okField,
                            mapping.Case errorCase,
                            mapping.Field errorField,
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.TryValue mapping local,
                            mapping.Type failureType,
                            failure mapping edge
                        )
                | HirAwait(site, value) ->
                    let value = nested value

                    fun () ->
                        let site =
                            match site with
                            | ExplicitAwait -> ExplicitAwait
                            | AwaitForProtocol target -> AwaitForProtocol(mapping.Function target)

                        HirAwait(site, value ())
                | HirScratchAllocator(local, extent) ->
                    fun () ->
                        HirScratchAllocator(
                            BoundRewrite.declaredLocal
                                declarations
                                IdentityLocalDeclaration.ScratchAllocator
                                mapping
                                local,
                            BoundRewrite.extent mapping extent
                        )
                | HirPanic -> fun () -> HirPanic
                | HirTrap -> fun () -> HirTrap

            complete
                pending
                steps
                (fun () ->
                    { Kind = kind ()
                      Type = mapping.Type value.Type
                      Origin = mapping.Range value.Origin })
                accept

        and statement (value: HirStatement) accept =
            let steps = ResizeArray<unit -> unit>()
            let nested = child steps expression
            let statements = children steps statement

            let rewritten =
                match value with
                | HirLocalDeclaration(local, mutable', value, origin) ->
                    let value = nested value

                    fun () ->
                        HirLocalDeclaration(
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.DefinedValue mapping local,
                            mutable',
                            value (),
                            mapping.Range origin
                        )
                | HirAssignment(local, value, origin) ->
                    let value = nested value
                    fun () -> HirAssignment(mapping.Local local, value (), mapping.Range origin)
                | HirFieldAssignment(target, value, origin) ->
                    let target, value = nested target, nested value
                    fun () -> HirFieldAssignment(target (), value (), mapping.Range origin)
                | HirExpressionStatement(value, origin) ->
                    let value = nested value
                    fun () -> HirExpressionStatement(value (), mapping.Range origin)
                | HirReturn(local, value, origin) ->
                    let value = nested value

                    fun () ->
                        HirReturn(
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.ReturnValue mapping local,
                            value (),
                            mapping.Range origin
                        )
                | HirIf(condition, yes, no, origin) ->
                    let condition, yes, no = nested condition, statements yes, statements no
                    fun () -> HirIf(condition (), yes (), no (), mapping.Range origin)
                | HirWhile(condition, values, origin) ->
                    let condition, values = nested condition, statements values
                    fun () -> HirWhile(condition (), values (), mapping.Range origin)
                | HirLoop(values, origin) ->
                    let values = statements values
                    fun () -> HirLoop(values (), mapping.Range origin)
                | HirAwaitFor(values, origin) ->
                    let values = statements values
                    fun () -> HirAwaitFor(values (), mapping.Range origin)
                | HirBreak origin -> fun () -> HirBreak(mapping.Range origin)
                | HirContinue origin -> fun () -> HirContinue(mapping.Range origin)
                | HirBlock(values, origin) ->
                    let values = statements values
                    fun () -> HirBlock(values (), mapping.Range origin)
                | HirUse(cleanup, local, todo, value, origin) ->
                    let value = nested value

                    fun () ->
                        HirUse(
                            BoundRewrite.declaredCleanup
                                declarations
                                IdentityCleanupDeclaration.UseCleanup
                                mapping
                                cleanup,
                            BoundRewrite.declaredLocal declarations IdentityLocalDeclaration.UseValue mapping local,
                            action todo,
                            value (),
                            mapping.Range origin
                        )
                | HirDefer(cleanup, target, captures, origin) ->
                    fun () ->
                        HirDefer(
                            BoundRewrite.declaredCleanup
                                declarations
                                IdentityCleanupDeclaration.DeferCleanup
                                mapping
                                cleanup,
                            mapping.Function target,
                            captures
                            |> List.map (fun (local, mode, typeId, owner) ->
                                mapping.Local local, mode, mapping.Type typeId, Option.map mapping.Cleanup owner),
                            mapping.Range origin
                        )

            complete pending steps rewritten accept

        and action =
            function
            | StaticCleanupTarget target -> StaticCleanupTarget(mapping.Function target)
            | CallableEnvironmentCleanupTarget typeId -> CallableEnvironmentCleanupTarget(mapping.Type typeId)

        let steps = ResizeArray<unit -> unit>()
        let statements = children steps statement value.Statements
        let mutable result = None

        complete
            pending
            steps
            (fun () ->
                { value with
                    FunctionId = mapping.Function value.FunctionId
                    BodyId = mapping.Body value.BodyId
                    OwnerTypeId = Option.map mapping.Type value.OwnerTypeId
                    Parameters =
                        value.Parameters
                        |> List.map (fun parameter ->
                            { parameter with
                                LocalId =
                                    BoundRewrite.declaredLocal
                                        declarations
                                        IdentityLocalDeclaration.ParameterValue
                                        mapping
                                        parameter.LocalId
                                Type = mapping.Type parameter.Type
                                Origin = mapping.Range parameter.Origin })
                    TakeFailureDispositions = BoundRewrite.takeFailures mapping value.TakeFailureDispositions
                    ResultType = mapping.Type value.ResultType
                    FailureType = Option.map mapping.Type value.FailureType
                    UnsafeCalls =
                        value.UnsafeCalls
                        |> List.map (fun site ->
                            { site with
                                Target =
                                    match site.Target with
                                    | HirUnsafeFunction target -> HirUnsafeFunction(mapping.Function target)
                                    | HirUnsafeCallable typeId -> HirUnsafeCallable(mapping.Type typeId)
                                Origin = mapping.Range site.Origin })
                    Statements = statements ()
                    Origin = mapping.Range value.Origin })
            (fun rewritten -> result <- Some rewritten)

        while pending.Count > 0 do
            pending.Pop () ()

        Option.get result

    /// The ordinary path uses this same traversal without declaration observations.
    let body mapping value = bodyWithDeclarations None mapping value
