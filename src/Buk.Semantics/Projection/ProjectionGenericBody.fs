// What this file is:
// ProjectionGenericBody serializes autonomous verified HIR.
// What it does:
// Produces generic body nodes and executable definitions with one body-local ordinal map.
// Why and how:
// Pattern/expression/statement recursion stays together; serialized ordinals never become live receiving-context IDs.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionGenericBody =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify
    open ProjectionCompanions

    let rec expressionFacts (functions: HashSet<FunctionId>) (types: HashSet<TypeId>) (expression: BoundExpression) =
        types.Add expression.Type |> ignore

        BoundFlow.conversionTargets expression
        |> List.iter (fun target -> functions.Add target |> ignore)

        match BoundFlow.failureDisposition expression with
        | Some(BoundPropagate(BoundFailureSet(source, target, members))) ->
            source :: target :: List.map fst members
            |> List.iter (fun typeId -> types.Add typeId |> ignore)
        | _ -> ()

        let nested = expressionFacts functions types

        match expression.Kind with
        | BoundAssociatedConstant selection ->
            (selection.Subject :: selection.Arguments)
            |> List.iter (fun typeId -> types.Add typeId |> ignore)
        | BoundConstantParameter parameter -> types.Add parameter |> ignore
        | BoundFunctionAddress functionId -> functions.Add functionId |> ignore
        | BoundInterfaceMethodAddress(subject, _, functionId, arguments) ->
            functions.Add functionId |> ignore
            subject :: arguments |> List.iter (fun typeId -> types.Add typeId |> ignore)
        | BoundClosedThunk(functionId, captures, resultType, failureType) ->
            functions.Add functionId |> ignore
            types.Add resultType |> ignore
            failureType |> Option.iter (fun typeId -> types.Add typeId |> ignore)
            captures |> List.iter (fun (_, value) -> nested value)
        | BoundUnary((BoundRetainedCallbackFinish target | BoundProcessArgumentCount target | BoundProcessArgument target),
                     value) ->
            functions.Add target |> ignore
            nested value
        | BoundTransfer(_, _, value)
        | BoundPass(_, _, _, _, value)
        | BoundOpaquePack(_, value)
        | BoundErasedPack(_, _, value)
        | BoundUnary(_, value)
        | BoundField(value, _)
        | BoundFail(_, value, _, _)
        | BoundAttempt(value, _, _, _, _) -> nested value
        | BoundAwait(_, value) -> nested value
        | BoundAtomicOperation(_, _, values)
        | BoundFloatOperation(_, values)
        | BoundIntegerNamed(_, values) -> values |> List.iter nested
        | BoundStructuredCallbackScope(functionId, values) ->
            functions.Add functionId |> ignore
            values |> List.iter nested
        | BoundMutableSpanGetDisjointMutChecked(left, right, errorType, _, _, _) ->
            types.Add errorType |> ignore
            nested left
            nested right
        | BoundCall(functionId, _, _, arguments) ->
            functions.Add functionId |> ignore
            arguments |> List.iter nested
        | BoundCallableCall(callable, _, _, arguments) ->
            nested callable
            arguments |> List.iter nested
        | BoundBoxCreate(typeId, _, arguments) ->
            types.Add typeId |> ignore
            arguments |> List.iter nested
        | BoundListReserve(receiver, additional, _) ->
            nested receiver
            nested additional
        | BoundListAdd(_, receiver, value, rejectedType, _, _, _) ->
            types.Add rejectedType |> ignore
            nested receiver
            nested value
        | BoundSmallListSet(receiver, index, value, rejectedType, _, _, _) ->
            types.Add rejectedType |> ignore
            nested receiver
            nested index
            nested value
        | BoundInterfaceCall(_, _, functionId, _, _, arguments, interfaceArguments) ->
            interfaceArguments |> List.iter (fun typeId -> types.Add typeId |> ignore)
            functions.Add functionId |> ignore
            arguments |> List.iter nested
        | BoundBinary(left,
                      (BoundRetainedCallbackStart target | BoundScopeSpawn target | BoundStructuredChildStart target),
                      right) ->
            functions.Add target |> ignore
            nested left
            nested right
        | BoundBinary(left, _, right)
        | BoundCatch(left, _, right, _) ->
            nested left
            nested right
        | BoundProduct(typeId, fields) ->
            types.Add typeId |> ignore
            fields |> List.iter (snd >> nested)
        | BoundFixedArray values -> values |> List.iter nested
        | BoundFixedArrayRepeat(value, extent) ->
            ConstantExtent.dependencies extent
            |> List.iter (fun identity -> types.Add identity |> ignore)

            nested value
        | BoundScratchAllocator(_, extent) ->
            ConstantExtent.dependencies extent
            |> List.iter (fun identity -> types.Add identity |> ignore)
        | BoundSumCase(typeId, _, values) ->
            types.Add typeId |> ignore
            values |> List.iter nested
        | BoundMatch(subject, _, arms, _) ->
            nested subject

            arms
            |> List.iter (fun arm ->
                arm.Condition |> Option.iter nested
                nested arm.Value)
        | BoundBlockValue(statements, tail) ->
            List.iter (statementFacts functions types) statements
            nested tail
        | BoundIs(subject, _, _, _, _) -> nested subject
        | BoundTryResult(value, _, _, _, _, _, typeId, _) ->
            types.Add typeId |> ignore
            nested value
        | BoundFloatConstant _
        | BoundInt32Constant _
        | BoundInt64Constant _
        | BoundUnsignedConstant _
        | BoundStringConstant _
        | BoundBooleanConstant _
        | BoundUnitConstant
        | BoundLocal _
        | BoundPanic
        | BoundTrap -> ()

    and statementFacts (functions: HashSet<FunctionId>) (types: HashSet<TypeId>) (statement: BoundStatement) =
        let expressionFacts = expressionFacts

        match statement with
        | BoundLocalDeclaration(_, _, value, _)
        | BoundAssignment(_, value, _)
        | BoundExpressionStatement(value, _)
        | BoundReturn(_, value, _) -> expressionFacts functions types value
        | BoundUse(_, _, target, value, _) ->
            target |> CleanupTarget.functionId |> Option.iter (functions.Add >> ignore)

            target |> CleanupTarget.typeId |> Option.iter (types.Add >> ignore)
            expressionFacts functions types value
        | BoundFieldAssignment(target, value, _) ->
            expressionFacts functions types target
            expressionFacts functions types value
        | BoundIf(condition, thenBody, elseBody, _) ->
            expressionFacts functions types condition
            thenBody |> List.iter (statementFacts functions types)
            elseBody |> List.iter (statementFacts functions types)
        | BoundWhile(condition, body, _) ->
            expressionFacts functions types condition
            body |> List.iter (statementFacts functions types)
        | BoundLoop(body, _)
        | BoundAwaitFor(body, _)
        | BoundBlock(body, _) -> body |> List.iter (statementFacts functions types)
        | BoundDefer(_, functionId, _, _) -> functions.Add functionId |> ignore
        | BoundBreak _
        | BoundContinue _ -> ()

    // A capsule position is relative to its definition's origin (decision ID1b), so an edit before
    // the definition leaves the capsule unchanged; a synthetic position stays synthetic.
    let private definitionRelative (definition: TextRange) (range: TextRange) =
        if Buk.SourceSyntax.SyntheticOrigin.isSynthetic range then
            range
        else
            TextRange.create (range.Start - definition.Start) range.Length

    let genericHirBody
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (builtins: BuiltinTypes)
        (definition: TextRange)
        (body: HirBody)
        =
        let typeKeys = source.TypeKeys
        let interfaceKeys = source.InterfaceKeys
        let functionKeys = source.FunctionKeys
        let fieldKeys = source.FieldKeys
        let caseKeys = source.CaseKeys
        let resolveType = ProjectionSourceIndex.resolveType source
        let locals = Dictionary<LocalId, int64>()
        let cleanups = Dictionary<CleanupId, int64>()

        let ordinal (values: Dictionary<'id, int64>) value =
            match values.TryGetValue value with
            | true, index -> index
            | false, _ ->
                let index = int64 values.Count
                values.Add(value, index)
                index

        body.Parameters
        |> List.iter (fun parameter -> ordinal locals parameter.LocalId |> ignore)

        let local value = ordinal locals value
        let cleanup value = ordinal cleanups value
        let optionalCleanup = Option.map cleanup >> Option.defaultValue -1L
        let unitKey = typeKeys[builtins.Unit]

        let node kind typeKey keys numbers flags texts children =
            { Kind = kind
              NodeTypeKey = typeKey
              Keys = keys
              Numbers = numbers
              Flags = flags
              Texts = texts
              Children = children }

        let typed kind typeId keys numbers flags texts children =
            resolveType typeId
            |> Result.map (fun typeKey -> node kind typeKey keys numbers flags texts children)

        let functionKey functionId =
            Map.tryFind functionId functionKeys
            |> Option.map Ok
            |> Option.defaultValue (Error(VerificationFailed "BKI226 generic HIR call has no stable owner"))

        let interfaceKey interfaceId =
            Map.tryFind interfaceId interfaceKeys
            |> Option.map Ok
            |> Option.defaultValue (Error(VerificationFailed "BKI212 generic HIR interface has no stable owner"))

        let fieldKey fieldId =
            match fieldKeys.TryGetValue fieldId with
            | true, value -> Ok value
            | _ -> Error(VerificationFailed "BKI226 generic HIR field has no stable owner")

        let caseKey caseId =
            match caseKeys.TryGetValue caseId with
            | true, value -> Ok value
            | _ -> Error(VerificationFailed "BKI226 generic HIR case has no stable owner")

        let mode =
            function
            | Look -> "look"
            | Change -> "change"
            | Take -> "take"

        let unsafeEvidence (evidence: UnsafeReconstructionEvidence) =
            let range = UnsafeSiteId.range evidence.Site |> definitionRelative definition

            let asserted proof =
                evidence.AssertedProofClasses.Contains proof

            [ int64 range.Start; int64 range.Length ],
            [ asserted ProvenanceProof
              asserted AlignmentProof
              asserted ExtentProof
              asserted InitializationProof ],
            [ UnsafeSiteId.moduleName evidence.Site
              UnsafeSiteId.declarationName evidence.Site
              Ffi.unsafeCategoryName (UnsafeSiteId.category evidence.Site)
              evidence.Reason ]

        let unsafeCallEvidence target targetKey category origin =
            body.UnsafeCalls
            |> List.tryFind (fun site -> site.Target = target && site.Origin = origin)
            |> Option.map (fun site ->
                let origin = definitionRelative definition site.Origin

                [ int64 origin.Start; int64 origin.Length ],
                [ StableKey.value functionKeys[body.FunctionId]
                  StableKey.value targetKey
                  category
                  site.Reason ])
            |> Option.defaultValue ([], [])

        let unary =
            function
            | HirNegate -> "negate"
            | HirNot -> "not"
            | HirBitNot -> "bitnot"
            | HirIntegerConvert ExactIntegerConversion -> "integer-exact"
            | HirIntegerConvert TruncatingIntegerConversion -> "integer-truncate"
            | HirNullPointer -> "null-pointer"
            | HirPointerNullable -> "pointer-nullable"
            | HirPointerIsNotNull -> "pointer-is-not-null"
            | HirViewRead -> "view-read"
            | HirBorrowPlace -> "borrow-place"
            | HirPointerRead -> "pointer-read"
            | HirPointerTake -> "pointer-take"
            | HirOwnedArrayAsPointer -> "owned-array-pointer"
            | HirPointerReinterpret -> "pointer-reinterpret"
            | HirViewFromRaw _ -> "view-from-raw"
            | HirMutViewFromRaw _ -> "mut-view-from-raw"
            | HirAssumeNonNull -> "assume-non-null"
            | HirOutTake -> "out-take"
            | HirAssumeInit -> "assume-init"
            | HirUninitCreate -> "uninit-create"
            | HirStringByteCount -> "string-byte-count"
            | HirBoxGet -> "box-get"
            | HirBoxGetMut -> "box-get-mut"
            | HirBoxIntoInner -> "box-into-inner"
            | HirSharedGet -> "shared-get"
            | HirSharedRetain -> "shared-retain"
            | HirSharedDowngrade -> "shared-downgrade"
            | HirSharedRelease -> "shared-release"
            | HirWeakUpgrade -> "weak-upgrade"
            | HirWeakRelease -> "weak-release"
            | HirSpanCount -> "span-count"
            | HirMutableSpanCount -> "mutable-span-count"
            | HirMutableSpanAsSpan -> "mutable-span-as-span"
            | HirSpanAsPointer -> "span-as-pointer"
            | HirMutableSpanAsPointer -> "mutable-span-as-pointer"
            | HirStringAsBytes -> "string-as-bytes"
            | HirSpanUtf8View -> "span-utf8-view"
            | HirSpanIter -> "span-iter"
            | HirMutableSpanIter -> "mutable-span-iter"
            | HirMutableSpanMut -> "mutable-span-mut"
            | HirSpanNext -> "span-next"
            | HirMutableSpanNext -> "mutable-span-next"
            | HirFixedArrayCount -> "fixed-array-count"
            | HirFixedArrayAsSpan -> "fixed-array-as-span"
            | HirFixedArrayAsMutableSpan -> "fixed-array-as-mutable-span"
            | HirListCount -> "list-count"
            | HirListCapacity -> "list-capacity"
            | HirListIsEmpty -> "list-is-empty"
            | HirListAsSpan -> "list-as-span"
            | HirListAsMutableSpan -> "list-as-mutable-span"
            | HirListIntoIter -> "list-into-iter"
            | HirListNext -> "list-next"
            | HirListDischargeRemaining -> "list-discharge-remaining"
            | HirOwnedArrayFromList -> "owned-array-from-list"
            | HirSmallListCreate -> "small-list-create"
            | HirSmallListDischargeRemaining -> "small-list-discharge-remaining"
            | HirSmallListCount -> "small-list-count"
            | HirSmallListCapacity -> "small-list-capacity"
            | HirSmallListClear -> "small-list-clear"
            | HirSmallListIntoIter -> "small-list-into-iter"
            | HirSmallListAsSpan -> "small-list-as-span"
            | HirSmallListAsMutableSpan -> "small-list-as-mutable-span"
            | HirRetainedCallbackFinish _ -> "retained-callback-finish"
            | HirProcessArgumentCount _ -> "process-argument-count"
            | HirProcessArgument _ -> "process-argument"
            | HirRangeIsEmpty -> "range-is-empty"
            | HirRangeTryLength -> "range-try-length"
            | HirRangeIter -> "range-iter"
            | HirRangeIterNext -> "range-iter-next"
            | HirRangeIterRev -> "range-iter-rev"

        let binary =
            function
            | HirAnd -> "and"
            | HirOr -> "or"
            | HirAdd -> "add"
            | HirSubtract -> "subtract"
            | HirMultiply -> "multiply"
            | HirDivide -> "divide"
            | HirRemainder -> "remainder"
            | HirBitAnd -> "bitand"
            | HirBitOr -> "bitor"
            | HirBitXor -> "bitxor"
            | HirShiftLeft -> "shift-left"
            | HirShiftRight -> "shift-right"
            | HirEqual -> "equal"
            | HirNotEqual -> "not-equal"
            | HirLess -> "less"
            | HirLessEqual -> "less-equal"
            | HirGreater -> "greater"
            | HirGreaterEqual -> "greater-equal"
            | HirPointerWrite -> "pointer-write"
            | HirPointerOffset -> "pointer-offset"
            | HirStringGetByteChecked -> "string-get-byte-checked"
            | HirSpanPrefix -> "span-prefix"
            | HirSpanSuffix -> "span-suffix"
            | HirMutableSpanSplitAt -> "mutable-span-split-at"
            | HirMutableSpanGetDisjointMut -> "mutable-span-get-disjoint-mut"
            | HirSpanFromRaw _ -> "span-from-raw"
            | HirMutableSpanFromRaw _ -> "mutable-span-from-raw"
            | HirSpanGetChecked -> "span-get-checked"
            | HirMutableSpanGetChecked -> "mutable-span-get-checked"
            | HirMutableSpanGetMutChecked -> "mutable-span-get-mut-checked"
            | HirFixedArrayGetChecked -> "fixed-array-get-checked"
            | HirFixedArrayGetMutChecked -> "fixed-array-get-mut-checked"
            | HirFixedArrayIndex -> "fixed-array-index"
            | HirViewSet -> "view-set"
            | HirViewReplace -> "view-replace"
            | HirFixedArrayIntoIter -> "fixed-array-into-iter"
            | HirListGetChecked -> "list-get-checked"
            | HirListAddReserved -> "list-add-reserved"
            | HirSmallListRemove -> "small-list-remove"
            | HirSmallListDrain -> "small-list-drain"
            | HirRetainedCallbackStart _ -> "retained-callback-start"
            | HirScopeSpawn _ -> "scope-spawn"
            | HirStructuredChildStart _ -> "structured-child-start"
            | HirRangeContains -> "range-contains"
            | HirRangeIterStepBy -> "range-iter-step-by"
            | HirSpanSlice -> "span-slice"
            | HirMutableSpanSlice -> "mutable-span-slice"

        let failure =
            function
            | HirCapture -> Ok(node "failure.capture" unitKey [] [] [] [] [])
            | HirPropagate HirFailureIdentity -> Ok(node "failure.identity" unitKey [] [] [] [] [])
            | HirPropagate(HirFailureFrom functionId) ->
                functionKey functionId
                |> Result.map (fun key -> node "failure.from" unitKey [ key ] [] [] [] [])
            | HirPropagate(HirFailureSetConversion(source, target, members)) ->
                [ source; target ]
                |> List.map resolveType
                |> collect
                |> Result.bind (fun keys ->
                    members
                    |> List.map (fun (member', conversion) ->
                        resolveType member'
                        |> Result.bind (fun memberKey ->
                            match conversion with
                            | None -> Ok(node "failure.member" memberKey [] [] [] [] [])
                            | Some target ->
                                functionKey target
                                |> Result.map (fun key -> node "failure.member" memberKey [ key ] [] [] [] [])))
                    |> collect
                    |> Result.map (fun members -> node "failure.set" unitKey keys [] [] [] members))

        let rec pattern value =
            match value with
            | HirWildcard -> Ok(node "pattern.wildcard" unitKey [] [] [] [] [])
            | HirBinding(localId, take, _) -> Ok(node "pattern.binding" unitKey [] [ local localId ] [ take ] [] [])
            // Signed bounds travel as numbers and unsigned (integer and Rune) bounds as
            // decimal texts; rehydration keeps the carrier and the HIR verifier rechecks
            // the type, signedness, fit and order.
            | HirScalarPattern(typeId, SignedPatternValue lower, SignedPatternValue upper) ->
                resolveType typeId
                |> Result.map (fun typeKey ->
                    node "pattern.scalar-signed" unitKey [ typeKey ] [ lower; upper ] [] [] [])
            | HirScalarPattern(typeId, UnsignedPatternValue lower, UnsignedPatternValue upper) ->
                resolveType typeId
                |> Result.map (fun typeKey ->
                    node "pattern.scalar-unsigned" unitKey [ typeKey ] [] [] [ string lower; string upper ] [])
            | HirScalarPattern _ -> Error(VerificationFailed "BKI229 mixed scalar pattern bounds")
            | HirBooleanPattern value -> Ok(node "pattern.bool" unitKey [] [] [ value ] [] [])
            | HirAlternativePattern members ->
                members
                |> List.map pattern
                |> collect
                |> Result.map (node "pattern.alternative" unitKey [] [] [] [])
            | HirCasePattern(typeId, caseId, payload) ->
                resolveType typeId
                |> Result.bind (fun typeKey ->
                    caseKey caseId
                    |> Result.bind (fun caseKey ->
                        payload
                        |> List.map pattern
                        |> collect
                        |> Result.map (fun children ->
                            node "pattern.case" unitKey [ typeKey; caseKey ] [] [] [] children)))
            | HirProductPattern(typeId, fields) ->
                resolveType typeId
                |> Result.bind (fun typeKey ->
                    fields
                    |> List.map (fun (fieldId, value) ->
                        fieldKey fieldId
                        |> Result.bind (fun key ->
                            pattern value
                            |> Result.map (fun child -> node "pattern.field" unitKey [ key ] [] [] [] [ child ])))
                    |> collect
                    |> Result.map (fun children -> node "pattern.product" unitKey [ typeKey ] [] [] [] children))

        and expression (value: HirExpression) =
            let typed' kind keys numbers flags texts children =
                typed kind value.Type keys numbers flags texts children

            let expressions values =
                values |> List.map expression |> collect

            match value.Kind with
            | HirAssociatedConstant selection ->
                interfaceKey selection.Interface
                |> Result.bind (fun interfaceKey ->
                    (selection.Subject :: selection.Arguments)
                    |> List.map resolveType
                    |> collect
                    |> Result.bind (fun keys ->
                        typed' "const-associated" (interfaceKey :: keys) [] [] [ selection.Name ] []))
            | HirConstantParameter parameter ->
                resolveType parameter
                |> Result.bind (fun parameter -> typed' "const-parameter" [ parameter ] [] [] [] [])
            | HirInt32Constant number -> typed' "i32" [] [ int64 number ] [] [] []
            | HirFloatConstant bits ->
                typed' "float-bits" [] [] [] [ bits.ToString(System.Globalization.CultureInfo.InvariantCulture) ] []
            | HirInt64Constant number -> typed' "i64" [] [ number ] [] [] []
            | HirUnsignedConstant number -> typed' "unsigned" [] [] [] [ string number ] []
            | HirStringConstant bytes ->
                typed' "string" [] [ for index in 0 .. bytes.Length - 1 -> int64 bytes[index] ] [] [] []
            | HirBooleanConstant boolean -> typed' "bool" [] [] [ boolean ] [] []
            | HirUnitConstant -> typed' "unit" [] [] [] [] []
            | HirLocal localId -> typed' "local" [] [ local localId ] [] [] []
            | HirFunctionAddress target ->
                functionKey target
                |> Result.bind (fun key ->
                    let numbers, texts =
                        unsafeCallEvidence (HirUnsafeFunction target) key "function" value.Origin

                    typed' "function.address" [ key ] numbers [] texts [])
            | HirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                resolveType subject
                |> Result.bind (fun subjectKey ->
                    interfaceKey interfaceId
                    |> Result.bind (fun interfaceKey ->
                        functionKey target
                        |> Result.bind (fun targetKey ->
                            arguments
                            |> List.map resolveType
                            |> collect
                            |> Result.bind (fun keys ->
                                typed'
                                    "interface-method-address"
                                    (subjectKey :: interfaceKey :: targetKey :: keys)
                                    []
                                    []
                                    []
                                    []))))
            | HirAtomicOperation(operation, plan, operands) ->
                let cases =
                    match plan.ResultCases with
                    | None -> []
                    | Some cases ->
                        [ yield cases.Exchanged
                          yield cases.Mismatch
                          yield! cases.Spurious |> Option.toList ]

                cases
                |> List.map caseKey
                |> collect
                |> Result.bind (fun keys ->
                    expressions operands
                    |> Result.bind (fun children ->
                        typed'
                            "atomic"
                            keys
                            []
                            []
                            (string operation :: (plan.Orders |> List.map AtomicSemantics.encodeOrder))
                            children))
            | HirIntegerNamed(operation, operands) ->
                expressions operands
                |> Result.bind (typed' "integer-named" [] [] [] [ IntegerNamedOperation.encode operation ])
            | HirFloatOperation(operation, operands) ->
                expressions operands
                |> Result.bind (typed' "float-operation" [] [] [] [ FloatOperation.name operation ])
            | HirStructuredCallbackScope(target, operands) ->
                functionKey target
                |> Result.bind (fun targetKey ->
                    expressions operands
                    |> Result.bind (typed' "structured-callback-scope" [ targetKey ] [] [] []))
            | HirClosedThunk(target, captures, resultType, failureType) ->
                functionKey target
                |> Result.bind (fun targetKey ->
                    resolveType resultType
                    |> Result.bind (fun resultKey ->
                        (failureType |> Option.map resolveType |> Option.defaultValue (Ok unitKey))
                        |> Result.bind (fun failureKey ->
                            captures
                            |> List.map (fun (field, capture) ->
                                fieldKey field
                                |> Result.bind (fun fieldKey ->
                                    expression capture
                                    |> Result.map (fun capture ->
                                        node "closed-thunk.capture" unitKey [ fieldKey ] [] [] [] [ capture ])))
                            |> collect
                            |> Result.bind (fun children ->
                                typed'
                                    "closed-thunk"
                                    [ targetKey; resultKey; failureKey ]
                                    []
                                    [ failureType.IsSome ]
                                    []
                                    children))))
            | HirTransfer(retires, disarm, child) ->
                expression child
                |> Result.bind (fun child -> typed' "transfer" [] [ optionalCleanup disarm ] [ retires ] [] [ child ])
            | HirPass(index, passing, retires, disarm, child) ->
                expression child
                |> Result.bind (fun child ->
                    typed' "pass" [] [ int64 index; optionalCleanup disarm ] [ retires ] [ mode passing ] [ child ])
            | HirCall(target, failureType, callFailure, arguments) ->
                functionKey target
                |> Result.bind (fun targetKey ->
                    (match failureType with
                     | Some typeId -> resolveType typeId |> Result.map Some
                     | None -> Ok None)
                    |> Result.bind (fun failureTypeKey ->
                        (match callFailure with
                         | Some callFailure -> failure callFailure |> Result.map List.singleton
                         | None -> Ok [])
                        |> Result.bind (fun failureNode ->
                            expressions arguments
                            |> Result.bind (fun arguments ->
                                let numbers, texts =
                                    unsafeCallEvidence (HirUnsafeFunction target) targetKey "function" value.Origin

                                typed'
                                    "call"
                                    (targetKey :: Option.toList failureTypeKey)
                                    numbers
                                    [ failureTypeKey.IsSome; callFailure.IsSome ]
                                    texts
                                    (failureNode @ arguments)))))
            | HirCallableCall(callable, failureType, callFailure, arguments) ->
                let callableType = callable.Type

                expression callable
                |> Result.bind (fun callable ->
                    (match failureType with
                     | Some typeId -> resolveType typeId |> Result.map Some
                     | None -> Ok None)
                    |> Result.bind (fun failureTypeKey ->
                        (match callFailure with
                         | Some callFailure -> failure callFailure |> Result.map List.singleton
                         | None -> Ok [])
                        |> Result.bind (fun failureNode ->
                            expressions arguments
                            |> Result.bind (fun arguments ->
                                let numbers, texts =
                                    unsafeCallEvidence
                                        (HirUnsafeCallable callableType)
                                        callable.NodeTypeKey
                                        "callable"
                                        value.Origin

                                typed'
                                    "callable.call"
                                    (Option.toList failureTypeKey)
                                    numbers
                                    [ failureTypeKey.IsSome; callFailure.IsSome ]
                                    texts
                                    (callable :: failureNode @ arguments)))))
            | HirBoxCreate(payload, callFailure, arguments) ->
                resolveType payload
                |> Result.bind (fun payloadKey ->
                    failure callFailure
                    |> Result.bind (fun failureNode ->
                        expressions arguments
                        |> Result.bind (fun arguments ->
                            typed' "box-create" [ payloadKey ] [] [] [] (failureNode :: arguments))))
            | HirListReserve(receiver, additional, callFailure) ->
                failure callFailure
                |> Result.bind (fun failureNode ->
                    expressions [ receiver; additional ]
                    |> Result.bind (fun arguments -> typed' "list-reserve" [] [] [] [] (failureNode :: arguments)))
            | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, callFailure) ->
                resolveType rejectedType
                |> Result.bind (fun rejectedKey ->
                    fieldKey valueField
                    |> Result.bind (fun valueFieldKey ->
                        fieldKey errorField
                        |> Result.bind (fun errorFieldKey ->
                            failure callFailure
                            |> Result.bind (fun failureNode ->
                                expressions [ receiver; value ]
                                |> Result.bind (fun arguments ->
                                    typed'
                                        "list-add"
                                        [ rejectedKey; valueFieldKey; errorFieldKey ]
                                        []
                                        [ smallList ]
                                        []
                                        (failureNode :: arguments))))))
            | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, callFailure) ->
                resolveType rejectedType
                |> Result.bind (fun rejectedKey ->
                    fieldKey valueField
                    |> Result.bind (fun valueFieldKey ->
                        fieldKey errorField
                        |> Result.bind (fun errorFieldKey ->
                            failure callFailure
                            |> Result.bind (fun failureNode ->
                                expressions [ receiver; index; value ]
                                |> Result.bind (fun arguments ->
                                    typed'
                                        "small-list-set"
                                        [ rejectedKey; valueFieldKey; errorFieldKey ]
                                        []
                                        []
                                        []
                                        (failureNode :: arguments))))))
            | HirInterfaceCall(subject, interfaceId, target, failureType, callFailure, arguments, interfaceArguments) ->
                resolveType subject
                |> Result.bind (fun subjectKey ->
                    interfaceKey interfaceId
                    |> Result.bind (fun interfaceKey ->
                        functionKey target
                        |> Result.bind (fun targetKey ->
                            interfaceArguments
                            |> List.map resolveType
                            |> collect
                            |> Result.bind (fun interfaceArgumentKeys ->
                                (match failureType with
                                 | Some typeId -> resolveType typeId |> Result.map Some
                                 | None -> Ok None)
                                |> Result.bind (fun failureTypeKey ->
                                    (match callFailure with
                                     | Some callFailure -> failure callFailure |> Result.map List.singleton
                                     | None -> Ok [])
                                    |> Result.bind (fun failureNode ->
                                        expressions arguments
                                        |> Result.bind (fun arguments ->
                                            typed'
                                                "interface-call"
                                                ([ subjectKey; interfaceKey; targetKey ]
                                                 @ interfaceArgumentKeys
                                                 @ Option.toList failureTypeKey)
                                                [ int64 interfaceArgumentKeys.Length ]
                                                [ failureTypeKey.IsSome; callFailure.IsSome ]
                                                []
                                                (failureNode @ arguments))))))))
            | HirOpaquePack(implementer, child) ->
                resolveType implementer
                |> Result.bind (fun key ->
                    expression child
                    |> Result.bind (fun child -> typed' "opaque-pack" [ key ] [] [] [] [ child ]))
            | HirErasedPack(implementer, interfaceId, child) ->
                resolveType implementer
                |> Result.bind (fun implementerKey ->
                    interfaceKey interfaceId
                    |> Result.bind (fun interfaceKey ->
                        expression child
                        |> Result.bind (fun child ->
                            typed' "erased-pack" [ implementerKey; interfaceKey ] [] [] [] [ child ])))
            | HirUnary(((HirRetainedCallbackFinish target | HirProcessArgumentCount target | HirProcessArgument target) as operation),
                       child) ->
                functionKey target
                |> Result.bind (fun target ->
                    expression child
                    |> Result.bind (fun child -> typed' ("unary." + unary operation) [ target ] [] [] [] [ child ]))
            | HirUnary((HirViewFromRaw evidence | HirMutViewFromRaw evidence as operation), child) ->
                expression child
                |> Result.bind (fun child ->
                    let integers, booleans, texts = unsafeEvidence evidence

                    typed' ("unary." + unary operation) [] integers booleans texts [ child ])
            | HirUnary(operation, child) ->
                expression child
                |> Result.bind (fun child -> typed' ("unary." + unary operation) [] [] [] [] [ child ])
            | HirMutableSpanGetDisjointMutChecked(left, right, errorType, outOfBounds, duplicate, callFailure) ->
                resolveType errorType
                |> Result.bind (fun errorKey ->
                    caseKey outOfBounds
                    |> Result.bind (fun outOfBoundsKey ->
                        caseKey duplicate
                        |> Result.bind (fun duplicateKey ->
                            failure callFailure
                            |> Result.bind (fun failureNode ->
                                expressions [ left; right ]
                                |> Result.bind (fun arguments ->
                                    typed'
                                        "mutable-span-get-disjoint-mut"
                                        [ errorKey; outOfBoundsKey; duplicateKey ]
                                        []
                                        []
                                        []
                                        (failureNode :: arguments))))))
            | HirBinary(left, HirScopeSpawn target, right) ->
                functionKey target
                |> Result.bind (fun target ->
                    expressions [ left; right ]
                    |> Result.bind (typed' "binary.runtime-scope-spawn" [ target ] [] [] []))
            | HirBinary(left, HirRetainedCallbackStart target, right) ->
                functionKey target
                |> Result.bind (fun target ->
                    expressions [ left; right ]
                    |> Result.bind (typed' "binary.retained-callback-start" [ target ] [] [] []))
            | HirBinary(left, HirStructuredChildStart target, right) ->
                functionKey target
                |> Result.bind (fun target ->
                    expressions [ left; right ]
                    |> Result.bind (typed' "binary.structured-child-start" [ target ] [] [] []))
            | HirBinary(left, (HirSpanFromRaw evidence | HirMutableSpanFromRaw evidence as operation), right) ->
                expressions [ left; right ]
                |> Result.bind (fun children ->
                    let integers, booleans, texts = unsafeEvidence evidence

                    typed' ("binary." + binary operation) [] integers booleans texts children)
            | HirBinary(left, operation, right) ->
                expressions [ left; right ]
                |> Result.bind (typed' ("binary." + binary operation) [] [] [] [])
            | HirProduct(typeId, fields) ->
                resolveType typeId
                |> Result.bind (fun typeKey ->
                    fields
                    |> List.map (fun (fieldId, value) ->
                        fieldKey fieldId
                        |> Result.bind (fun key ->
                            expression value
                            |> Result.map (fun value -> node "field" unitKey [ key ] [] [] [] [ value ])))
                    |> collect
                    |> Result.bind (typed' "product" [ typeKey ] [] [] []))
            | HirFixedArray values -> expressions values |> Result.bind (typed' "fixed-array" [] [] [] [])
            | HirFixedArrayRepeat(value, length) ->
                expression value
                |> Result.bind (fun value ->
                    match length with
                    | KnownExtent length -> typed' "fixed-array-repeat" [] [] [] [ string length ] [ value ]
                    | DependentExtent identity ->
                        resolveType identity
                        |> Result.bind (fun key -> typed' "fixed-array-repeat" [ key ] [] [] [] [ value ]))
            | HirScratchAllocator(localId, capacity) ->
                match capacity with
                | KnownExtent capacity -> typed' "scratch-allocator" [] [ local localId ] [] [ string capacity ] []
                | DependentExtent identity ->
                    resolveType identity
                    |> Result.bind (fun key -> typed' "scratch-allocator" [ key ] [ local localId ] [] [] [])
            | HirField(receiver, fieldId) ->
                fieldKey fieldId
                |> Result.bind (fun key ->
                    expression receiver
                    |> Result.bind (fun receiver -> typed' "field-get" [ key ] [] [] [] [ receiver ]))
            | HirSumCase(typeId, caseId, values) ->
                resolveType typeId
                |> Result.bind (fun typeKey ->
                    caseKey caseId
                    |> Result.bind (fun caseKey ->
                        expressions values
                        |> Result.bind (typed' "sum-case" [ typeKey; caseKey ] [] [] [])))
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                expression subject
                |> Result.bind (fun subject ->
                    arms
                    |> List.map (fun arm ->
                        pattern arm.Pattern
                        |> Result.bind (fun pattern ->
                            (match arm.Selection with
                             | Some selection -> resolveType selection |> Result.map List.singleton
                             | None -> Ok [])
                            |> Result.bind (fun selection ->
                                (match arm.Condition with
                                 | Some condition -> expression condition |> Result.map List.singleton
                                 | None -> Ok [])
                                |> Result.bind (fun condition ->
                                    expression arm.Value
                                    |> Result.map (fun value ->
                                        node
                                            "match-arm"
                                            unitKey
                                            selection
                                            []
                                            [ arm.Condition.IsSome ]
                                            []
                                            (pattern :: condition @ [ value ]))))))
                    |> collect
                    |> Result.bind (fun arms ->
                        typed' "match" [] [ local subjectLocal; local resultLocal ] [] [] (subject :: arms)))
            | HirIs(subject, subjectLocal, valuePattern, resultLocal, negated) ->
                expression subject
                |> Result.bind (fun subject ->
                    pattern valuePattern
                    |> Result.bind (fun pattern ->
                        typed' "is" [] [ local subjectLocal; local resultLocal ] [ negated ] [] [ subject; pattern ]))
            | HirFail(localId, child, failureType, callFailure) ->
                resolveType failureType
                |> Result.bind (fun failureKey ->
                    expression child
                    |> Result.bind (fun child ->
                        failure callFailure
                        |> Result.bind (fun failureNode ->
                            typed' "fail" [ failureKey ] [ local localId ] [] [] [ child; failureNode ])))
            | HirCatch(value, localId, handler, resultLocal) ->
                expressions [ value; handler ]
                |> Result.bind (typed' "catch" [] [ local localId; local resultLocal ] [] [])
            | HirAttempt(value, success, failureCase, payloadLocal, resultLocal) ->
                caseKey success
                |> Result.bind (fun successKey ->
                    caseKey failureCase
                    |> Result.bind (fun failureKey ->
                        expression value
                        |> Result.bind (fun value ->
                            typed'
                                "attempt"
                                [ successKey; failureKey ]
                                [ local payloadLocal; local resultLocal ]
                                []
                                []
                                [ value ])))
            | HirTryResult(value,
                           success,
                           successField,
                           failureCase,
                           failureField,
                           payloadLocal,
                           failureType,
                           callFailure) ->
                [ caseKey success
                  fieldKey successField
                  caseKey failureCase
                  fieldKey failureField ]
                |> collect
                |> Result.bind (fun keys ->
                    resolveType failureType
                    |> Result.bind (fun failureKey ->
                        expression value
                        |> Result.bind (fun value ->
                            failure callFailure
                            |> Result.bind (fun failureNode ->
                                typed'
                                    "try-result"
                                    (keys @ [ failureKey ])
                                    [ local payloadLocal ]
                                    []
                                    []
                                    [ value; failureNode ]))))
            | HirPanic -> typed' "panic" [] [] [] [] []
            | HirBlockValue(statements, tail) ->
                statements
                |> List.map statement
                |> collect
                |> Result.bind (fun statements ->
                    expression tail
                    |> Result.bind (fun tail -> typed' "block.value" [] [] [] [] (statements @ [ tail ])))
            | HirTrap -> typed' "trap" [] [] [] [] []
            | HirAwait(site, value) ->
                expression value
                |> Result.bind (fun value ->
                    match site with
                    | ExplicitAwait -> typed' "await" [] [] [ false ] [] [ value ]
                    | AwaitForProtocol target ->
                        functionKey target
                        |> Result.bind (fun targetKey -> typed' "await" [ targetKey ] [] [ true ] [] [ value ]))

        and statement value =
            let statements values = values |> List.map statement |> collect

            let statementNode kind numbers flags texts children =
                node kind unitKey [] numbers flags texts children

            match value with
            | HirLocalDeclaration(localId, mutable', value, _) ->
                expression value
                |> Result.map (fun value -> statementNode "statement.local" [ local localId ] [ mutable' ] [] [ value ])
            | HirAssignment(localId, value, _) ->
                expression value
                |> Result.map (fun value -> statementNode "statement.assign" [ local localId ] [] [] [ value ])
            | HirFieldAssignment(target, value, _) ->
                [ target; value ]
                |> List.map expression
                |> collect
                |> Result.map (statementNode "statement.field-assign" [] [] [])
            | HirExpressionStatement(value, _) ->
                expression value
                |> Result.map (fun value -> statementNode "statement.expression" [] [] [] [ value ])
            | HirReturn(localId, value, _) ->
                expression value
                |> Result.map (fun value -> statementNode "statement.return" [ local localId ] [] [] [ value ])
            | HirIf(condition, yes, no, _) ->
                expression condition
                |> Result.bind (fun condition ->
                    statements yes
                    |> Result.bind (fun yes ->
                        statements no
                        |> Result.map (fun no ->
                            statementNode "statement.if" [ int64 yes.Length ] [] [] (condition :: yes @ no))))
            | HirWhile(condition, body, _) ->
                expression condition
                |> Result.bind (fun condition ->
                    statements body
                    |> Result.map (fun body -> statementNode "statement.while" [] [] [] (condition :: body)))
            | HirLoop(body, _) -> statements body |> Result.map (statementNode "statement.loop" [] [] [])
            | HirAwaitFor(body, _) -> statements body |> Result.map (statementNode "statement.await-for" [] [] [])
            | HirBreak _ -> Ok(statementNode "statement.break" [] [] [] [])
            | HirContinue _ -> Ok(statementNode "statement.continue" [] [] [] [])
            | HirDefer(cleanupId, target, captures, _) ->
                functionKey target
                |> Result.bind (fun targetKey ->
                    captures
                    |> List.map (fun (localId, passing, typeId, disarm) ->
                        resolveType typeId
                        |> Result.map (fun typeKey ->
                            node
                                "capture"
                                unitKey
                                [ typeKey ]
                                [ local localId; optionalCleanup disarm ]
                                []
                                [ mode passing ]
                                []))
                    |> collect
                    |> Result.map (fun captures ->
                        { statementNode "statement.defer" [ cleanup cleanupId ] [] [] captures with
                            Keys = [ targetKey ] }))
            | HirUse(cleanupId, localId, target, value, _) ->
                let kind, targetKey =
                    match target with
                    | StaticCleanupTarget target -> "statement.use", functionKey target
                    | CallableEnvironmentCleanupTarget typeId -> "statement.use-callable", resolveType typeId

                targetKey
                |> Result.bind (fun targetKey ->
                    expression value
                    |> Result.map (fun value ->
                        { statementNode kind [ cleanup cleanupId; local localId ] [] [] [ value ] with
                            Keys = [ targetKey ] }))
            | HirBlock(body, _) -> statements body |> Result.map (statementNode "statement.block" [] [] [])

        body.Statements |> List.map statement |> collect

    let compileGenericDefinition
        (source: ProjectionSourceIndex.PreparedSourceIndex)
        (builtins: BuiltinTypes)
        (hirProgram: HirProgram)
        (panicFunctions: Set<FunctionId>)
        (trapFunctions: Set<FunctionId>)
        (relationSummaries: Dictionary<ContentHash, RelationSummary>)
        (template: SemanticFunctionTemplate)
        =
        let lockOrder = source.LockOrder
        let typeKeys = source.TypeKeys
        let functionKeys = source.FunctionKeys
        let resolveType = ProjectionSourceIndex.resolveType source

        let hirTemplates =
            hirProgram.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        let relationHash = ProjectionDeclarations.relationHash relationSummaries
        let functionParameters = ProjectionDeclarations.functionParameters source
        let genericConstraints = ProjectionDeclarations.genericConstraints source
        let genericHirBody = genericHirBody source builtins

        let projectedBody =
            Map.tryFind template.Function.FunctionId hirTemplates
            |> Option.map (_.Body >> genericHirBody template.Function.Origin)
            |> Option.defaultValue (Error(VerificationFailed "BKI228 generic HIR template body is unavailable"))

        let takeFailureDispositions =
            template.Function.TakeFailureDispositions
            |> List.map (fun (index, dispositions) ->
                dispositions
                |> List.map (function
                    | Returned -> Ok ReturnedContract
                    | Transferred typeId -> resolveType typeId |> Result.map TransferredContract
                    | EnvironmentDischarged typeId -> resolveType typeId |> Result.map EnvironmentDischargedContract
                    | Discharged functionId ->
                        Map.tryFind functionId functionKeys
                        |> Option.map (DischargedContract >> Ok)
                        |> Option.defaultValue (
                            Error(VerificationFailed "BKI224 unresolved take-failure discharge identity")
                        )
                    | Committed functionId ->
                        Map.tryFind functionId functionKeys
                        |> Option.map (CommittedContract >> Ok)
                        |> Option.defaultValue (
                            Error(VerificationFailed "BKI224 unresolved take-failure commit identity")
                        )
                    | Invoked _ ->
                        resolveType template.Function.Parameters[index].Type
                        |> Result.map InvokedContract
                    | Reclaimed _ ->
                        resolveType template.Function.Parameters[index].Type
                        |> Result.map ReclaimedContract)
                |> collect
                |> Result.map (fun dispositions -> index, dispositions))
            |> collect
            |> Result.map ProjectionCodec.canonicalTakeFailures

        template.Parameters
        |> List.map (fun parameter -> resolveType parameter.TypeId)
        |> collect
        |> Result.bind (fun genericParameters ->
            genericConstraints template
            |> Result.bind (fun constraints ->
                functionParameters template.Function.Parameters
                |> Result.bind (fun parameters ->
                    resolveType template.Function.ResultType
                    |> Result.bind (fun resultType ->
                        (match template.Function.FailureType with
                         | None -> Ok None
                         | Some failure -> resolveType failure |> Result.map Some)
                        |> Result.bind (fun failureType ->
                            takeFailureDispositions
                            |> Result.bind (fun takeFailureDispositions ->
                                projectedBody
                                |> Result.map (fun projectedBody ->
                                    { DefinitionKey = functionKeys[template.Function.FunctionId]
                                      GenericParameters = genericParameters
                                      GenerativeParameter =
                                        template.GenerativeParameter
                                        |> Option.map (fun typeId -> typeKeys[typeId])
                                      Constraints = constraints
                                      Parameters = parameters
                                      ResultType = resultType
                                      FailureType = failureType
                                      IsCleanup = template.Function.IsCleanup
                                      UnsafeCallerObligation = template.Function.UnsafeCallerObligation
                                      CompilerPrimitive = template.Function.CompilerPrimitive
                                      ConcurrencyPrimitive = template.Function.ConcurrencyPrimitive
                                      RuntimeLinkRole = template.Function.RuntimeLinkRole
                                      Pure = template.Function.Pure
                                      NoAlloc = template.Function.NoAlloc
                                      NonBlocking = template.Function.NonBlocking
                                      Effects =
                                        effectContract template.Function.Effects template.Function.Blocking
                                      MayPanic = panicFunctions.Contains template.Function.FunctionId
                                      MayTrap = trapFunctions.Contains template.Function.FunctionId
                                      ActualExecution = executionContract template.Function.ActualExecution
                                      Execution = executionContract template.Function.PublishedExecution
                                      EntersRuntimeHost = template.Function.EntersRuntimeHost
                                      Relations =
                                        if
                                            RelationDescriptor.relations template.Function.Relations
                                            |> List.isEmpty
                                        then
                                            []
                                        else
                                            [ relationHash template.Function.Relations ]
                                      Accesses = template.Function.AccessSummary |> AccessSummary.accesses
                                      OpaqueAccess =
                                        ProjectionDeclarations.opaqueAccessContract source template.Function
                                      LockOrder =
                                        Map.tryFind template.Function.FunctionId lockOrder
                                        |> Option.defaultValue LockOrderSummary.empty
                                      TakeFailureDispositions = takeFailureDispositions
                                      TakeRetentions = template.Function.TakeRetentions
                                      Body = projectedBody })))))))
