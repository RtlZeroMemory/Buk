// What this file is:
// ProjectionRehydration reconstructs an imported HIR candidate.
// What it does:
// Reads an authenticated selected body and remaps capsule ordinals through recipient-owned allocators.
// Why and how:
// Selection supplies the body identity itself; reconstructed HIR still requires ordinary HIR verification. The internal raw decoder supports malformed-node tests only.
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

module internal ProjectionRehydration =
    open ProjectionCodec

    let internal rehydrateRawGenericBody
        (definitionKey: StableKey)
        (resolveType: StableKey -> TypeId option)
        (resolveFunction: StableKey -> FunctionId option)
        (resolveInterface: StableKey -> InterfaceId option)
        (resolveField: StableKey -> FieldId option)
        (resolveCase: StableKey -> CaseId option)
        (allocateLocal: unit -> LocalId)
        (allocateCleanup: unit -> CleanupId)
        (parameters: HirParameter list)
        (body: GenericHirNode list)
        =
        let locals = Dictionary<int64, LocalId>()
        let cleanups = Dictionary<int64, CleanupId>()
        let unsafeCalls = ResizeArray<HirUnsafeCallSite>()

        parameters
        |> List.iteri (fun index parameter -> locals[int64 index] <- parameter.LocalId)

        let local index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR local ordinal is invalid")
            else
                match locals.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateLocal ()
                    locals.Add(index, value)
                    Ok value

        let cleanup index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR cleanup ordinal is invalid")
            else
                match cleanups.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateCleanup ()
                    cleanups.Add(index, value)
                    Ok value

        let optionalCleanup index =
            if index = -1L then
                Ok None
            else
                cleanup index |> Result.map Some

        let required resolver label key =
            resolver key
            |> Option.map Ok
            |> Option.defaultValue (
                Error(VerificationFailed $"BKI229 generic HIR {label} identity '{StableKey.value key}' is unavailable")
            )

        let origin = Buk.SourceSyntax.SyntheticOrigin.range

        let unsafeEvidence
            (start: int64)
            (length: int64)
            (proofFlags: bool list)
            (moduleName: string)
            (declarationName: string)
            (category: string)
            (reason: string)
            =
            if
                start < 0L
                || start > int64 Int32.MaxValue
                || length < 0L
                || length > int64 Int32.MaxValue
                || String.IsNullOrWhiteSpace moduleName
                || String.IsNullOrWhiteSpace declarationName
                || category <> Ffi.unsafeCategoryName RawViewReconstruction
                || reason.Trim().Length = 0
            then
                Error(VerificationFailed "BKI229 generic HIR unsafe evidence is invalid")
            else
                match proofFlags with
                | [ provenance; alignment; extent; initialization ] ->
                    Ok
                        { Site =
                            UnsafeSiteId.create
                                moduleName
                                declarationName
                                RawViewReconstruction
                                (TextRange.create (int start) (int length))
                          Reason = reason
                          AssertedProofClasses =
                            [ provenance, ProvenanceProof
                              alignment, AlignmentProof
                              extent, ExtentProof
                              initialization, InitializationProof ]
                            |> List.choose (fun (asserted, proof) -> if asserted then Some proof else None)
                            |> Set.ofList }
                | _ -> Error(VerificationFailed "BKI229 generic HIR unsafe proof set is invalid")

        let mode =
            function
            | "look" -> Ok Look
            | "change" -> Ok Change
            | "take" -> Ok Take
            | _ -> Error(VerificationFailed "BKI229 generic HIR passing mode is invalid")

        let unsafeCallEvidence target targetKey category numbers texts =
            match numbers, texts with
            | [], [] -> Ok origin
            | [ start; length ], [ evidenceOwner; evidenceTarget; evidenceCategory; reason ] ->
                if
                    start >= 0L
                    && start <= int64 Int32.MaxValue
                    && length >= 0L
                    && length <= int64 Int32.MaxValue
                    && evidenceOwner = StableKey.value definitionKey
                    && evidenceTarget = StableKey.value targetKey
                    && evidenceCategory = category
                    && not (String.IsNullOrWhiteSpace reason)
                then
                    let site =
                        { Target = target
                          Origin = TextRange.create (int start) (int length)
                          Reason = reason }

                    unsafeCalls.Add site
                    Ok site.Origin
                else
                    Error(VerificationFailed "BKI229 generic HIR unsafe call evidence is invalid")
            | _ -> Error(VerificationFailed "BKI229 generic HIR unsafe call evidence is invalid")

        let unary =
            function
            | "negate" -> Some HirNegate
            | "not" -> Some HirNot
            | "bitnot" -> Some HirBitNot
            | "integer-exact" -> Some(HirIntegerConvert ExactIntegerConversion)
            | "integer-truncate" -> Some(HirIntegerConvert TruncatingIntegerConversion)
            | "null-pointer" -> Some HirNullPointer
            | "pointer-nullable" -> Some HirPointerNullable
            | "pointer-is-not-null" -> Some HirPointerIsNotNull
            | "view-read" -> Some HirViewRead
            | "borrow-place" -> Some HirBorrowPlace
            | "pointer-read" -> Some HirPointerRead
            | "pointer-take" -> Some HirPointerTake
            | "owned-array-pointer" -> Some HirOwnedArrayAsPointer
            | "pointer-reinterpret" -> Some HirPointerReinterpret
            | "assume-non-null" -> Some HirAssumeNonNull
            | "out-take" -> Some HirOutTake
            | "assume-init" -> Some HirAssumeInit
            | "uninit-create" -> Some HirUninitCreate
            | "string-byte-count" -> Some HirStringByteCount
            | "box-get" -> Some HirBoxGet
            | "box-get-mut" -> Some HirBoxGetMut
            | "box-into-inner" -> Some HirBoxIntoInner
            | "shared-get" -> Some HirSharedGet
            | "shared-retain" -> Some HirSharedRetain
            | "shared-downgrade" -> Some HirSharedDowngrade
            | "shared-release" -> Some HirSharedRelease
            | "weak-upgrade" -> Some HirWeakUpgrade
            | "weak-release" -> Some HirWeakRelease
            | "span-count" -> Some HirSpanCount
            | "mutable-span-count" -> Some HirMutableSpanCount
            | "mutable-span-as-span" -> Some HirMutableSpanAsSpan
            | "span-as-pointer" -> Some HirSpanAsPointer
            | "mutable-span-as-pointer" -> Some HirMutableSpanAsPointer
            | "string-as-bytes" -> Some HirStringAsBytes
            | "span-utf8-view" -> Some HirSpanUtf8View
            | "span-iter" -> Some HirSpanIter
            | "mutable-span-iter" -> Some HirMutableSpanIter
            | "mutable-span-mut" -> Some HirMutableSpanMut
            | "span-next" -> Some HirSpanNext
            | "mutable-span-next" -> Some HirMutableSpanNext
            | "fixed-array-count" -> Some HirFixedArrayCount
            | "fixed-array-as-span" -> Some HirFixedArrayAsSpan
            | "fixed-array-as-mutable-span" -> Some HirFixedArrayAsMutableSpan
            | "list-count" -> Some HirListCount
            | "list-capacity" -> Some HirListCapacity
            | "list-is-empty" -> Some HirListIsEmpty
            | "list-as-span" -> Some HirListAsSpan
            | "list-as-mutable-span" -> Some HirListAsMutableSpan
            | "list-into-iter" -> Some HirListIntoIter
            | "list-next" -> Some HirListNext
            | "owned-array-from-list" -> Some HirOwnedArrayFromList
            | "small-list-create" -> Some HirSmallListCreate
            | "small-list-discharge-remaining" -> Some HirSmallListDischargeRemaining
            | "list-discharge-remaining" -> Some HirListDischargeRemaining
            | "small-list-count" -> Some HirSmallListCount
            | "small-list-capacity" -> Some HirSmallListCapacity
            | "small-list-clear" -> Some HirSmallListClear
            | "small-list-into-iter" -> Some HirSmallListIntoIter
            | "small-list-as-span" -> Some HirSmallListAsSpan
            | "small-list-as-mutable-span" -> Some HirSmallListAsMutableSpan
            | "range-is-empty" -> Some HirRangeIsEmpty
            | "range-try-length" -> Some HirRangeTryLength
            | "range-iter" -> Some HirRangeIter
            | "range-iter-next" -> Some HirRangeIterNext
            | "range-iter-rev" -> Some HirRangeIterRev
            | _ -> None

        let atomic =
            function
            | "AtomicCreate" -> Some AtomicCreate
            | "AtomicIsAlwaysLockFree" -> Some AtomicIsAlwaysLockFree
            | "AtomicLoad" -> Some AtomicLoad
            | "AtomicStore" -> Some AtomicStore
            | "AtomicExchange" -> Some AtomicExchange
            | "AtomicFetchAdd" -> Some AtomicFetchAdd
            | "AtomicCompareExchange" -> Some AtomicCompareExchange
            | "AtomicCompareExchangeWeak" -> Some AtomicCompareExchangeWeak
            | _ -> None

        let binary =
            function
            | "and" -> Some HirAnd
            | "or" -> Some HirOr
            | "add" -> Some HirAdd
            | "subtract" -> Some HirSubtract
            | "multiply" -> Some HirMultiply
            | "divide" -> Some HirDivide
            | "remainder" -> Some HirRemainder
            | "bitand" -> Some HirBitAnd
            | "bitor" -> Some HirBitOr
            | "bitxor" -> Some HirBitXor
            | "shift-left" -> Some HirShiftLeft
            | "shift-right" -> Some HirShiftRight
            | "equal" -> Some HirEqual
            | "not-equal" -> Some HirNotEqual
            | "less" -> Some HirLess
            | "less-equal" -> Some HirLessEqual
            | "greater" -> Some HirGreater
            | "greater-equal" -> Some HirGreaterEqual
            | "pointer-write" -> Some HirPointerWrite
            | "pointer-offset" -> Some HirPointerOffset
            | "string-get-byte-checked" -> Some HirStringGetByteChecked
            | "span-prefix" -> Some HirSpanPrefix
            | "span-suffix" -> Some HirSpanSuffix
            | "mutable-span-split-at" -> Some HirMutableSpanSplitAt
            | "mutable-span-get-disjoint-mut" -> Some HirMutableSpanGetDisjointMut
            | "span-get-checked" -> Some HirSpanGetChecked
            | "mutable-span-get-checked" -> Some HirMutableSpanGetChecked
            | "mutable-span-get-mut-checked" -> Some HirMutableSpanGetMutChecked
            | "fixed-array-get-checked" -> Some HirFixedArrayGetChecked
            | "fixed-array-get-mut-checked" -> Some HirFixedArrayGetMutChecked
            | "fixed-array-index" -> Some HirFixedArrayIndex
            | "view-set" -> Some HirViewSet
            | "view-replace" -> Some HirViewReplace
            | "fixed-array-into-iter" -> Some HirFixedArrayIntoIter
            | "list-get-checked" -> Some HirListGetChecked
            | "list-add-reserved" -> Some HirListAddReserved
            | "small-list-remove" -> Some HirSmallListRemove
            | "small-list-drain" -> Some HirSmallListDrain
            | "range-contains" -> Some HirRangeContains
            | "range-iter-step-by" -> Some HirRangeIterStepBy
            | "span-slice" -> Some HirSpanSlice
            | "mutable-span-slice" -> Some HirMutableSpanSlice
            | _ -> None

        let rec pattern node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "pattern.wildcard", [], [], [], [], [] -> Ok HirWildcard
            | "pattern.binding", [], [ index ], [ take ], [], [] ->
                local index |> Result.map (fun local -> HirBinding(local, take, origin))
            | "pattern.scalar-signed", [ typeKey ], [ lower; upper ], [], [], [] ->
                required resolveType "type" typeKey
                |> Result.map (fun typeId ->
                    HirScalarPattern(typeId, SignedPatternValue lower, SignedPatternValue upper))
            | "pattern.scalar-unsigned", [ typeKey ], [], [], [ lower; upper ], [] ->
                // Only the canonical decimal spelling the producer writes is admitted.
                let decimal (text: string) =
                    match
                        UInt64.TryParse(
                            text,
                            Globalization.NumberStyles.None,
                            Globalization.CultureInfo.InvariantCulture
                        )
                    with
                    | true, value when string value = text -> true, value
                    | _ -> false, 0UL

                match decimal lower, decimal upper with
                | (true, lower), (true, upper) ->
                    required resolveType "type" typeKey
                    |> Result.map (fun typeId ->
                        HirScalarPattern(typeId, UnsignedPatternValue lower, UnsignedPatternValue upper))
                | _ -> Error(VerificationFailed "BKI229 malformed generic scalar pattern bound")
            | "pattern.bool", [], [], [ value ], [], [] -> Ok(HirBooleanPattern value)
            | "pattern.alternative", [], [], [], [], (_ :: _ :: _ as children) ->
                children |> List.map pattern |> collect |> Result.map HirAlternativePattern
            | "pattern.case", [ typeKey; caseKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    required resolveCase "case" caseKey
                    |> Result.bind (fun caseId ->
                        children
                        |> List.map pattern
                        |> collect
                        |> Result.map (fun values -> HirCasePattern(typeId, caseId, values))))
            | "pattern.product", [ typeKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    children
                    |> List.map (fun child ->
                        match child.Kind, child.Keys, child.Numbers, child.Flags, child.Texts, child.Children with
                        | "pattern.field", [ fieldKey ], [], [], [], [ value ] ->
                            required resolveField "field" fieldKey
                            |> Result.bind (fun fieldId -> pattern value |> Result.map (fun value -> fieldId, value))
                        | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product pattern"))
                    |> collect
                    |> Result.map (fun fields -> HirProductPattern(typeId, fields)))
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR pattern")

        and failure node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "failure.capture", [], [], [], [], [] -> Ok HirCapture
            | "failure.identity", [], [], [], [], [] -> Ok(HirPropagate HirFailureIdentity)
            | "failure.from", [ key ], [], [], [], [] ->
                required resolveFunction "function" key
                |> Result.map (HirFailureFrom >> HirPropagate)
            | "failure.set", [ source; target ], [], [], [], members when not members.IsEmpty ->
                required resolveType "failure source" source
                |> Result.bind (fun source ->
                    required resolveType "failure target" target
                    |> Result.bind (fun target ->
                        members
                        |> List.map (fun member' ->
                            match
                                member'.Kind,
                                member'.Keys,
                                member'.Numbers,
                                member'.Flags,
                                member'.Texts,
                                member'.Children
                            with
                            | "failure.member", conversions, [], [], [], [] when conversions.Length <= 1 ->
                                required resolveType "failure member" member'.NodeTypeKey
                                |> Result.bind (fun typeId ->
                                    conversions
                                    |> List.map (required resolveFunction "failure conversion")
                                    |> collect
                                    |> Result.map (fun conversions -> typeId, List.tryHead conversions))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR failure-set member"))
                        |> collect
                        |> Result.map (fun members -> HirPropagate(HirFailureSetConversion(source, target, members)))))
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR failure")

        and expression node =
            required resolveType "type" node.NodeTypeKey
            |> Result.bind (fun typeId ->
                let finish kind =
                    Ok
                        { Kind = kind
                          Type = typeId
                          Origin = origin }

                let finishAt at kind =
                    finish kind |> Result.map (fun value -> { value with Origin = at })

                match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
                | "const-associated", interfaceKey :: subjectKey :: argumentKeys, [], [], [ name ], [] when
                    not (String.IsNullOrWhiteSpace name)
                    ->
                    required resolveInterface "constant interface" interfaceKey
                    |> Result.bind (fun interfaceId ->
                        required resolveType "constant subject" subjectKey
                        |> Result.bind (fun subject ->
                            argumentKeys
                            |> List.map (required resolveType "constant interface argument")
                            |> collect
                            |> Result.bind (fun arguments ->
                                finish (
                                    HirAssociatedConstant
                                        { Subject = subject
                                          Interface = interfaceId
                                          Arguments = arguments
                                          Name = name }
                                ))))
                | "const-parameter", [ parameter ], [], [], [], [] ->
                    required resolveType "constant parameter" parameter
                    |> Result.bind (HirConstantParameter >> finish)
                | "i32", [], [ value ], [], [], [] when value >= int64 Int32.MinValue && value <= int64 Int32.MaxValue ->
                    finish (HirInt32Constant(int32 value))
                | "i64", [], [ value ], [], [], [] -> finish (HirInt64Constant value)
                | "float-bits", [], [], [], [ bits ], [] ->
                    match
                        UInt64.TryParse(
                            bits,
                            System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                    with
                    | true, bits -> finish (HirFloatConstant bits)
                    | _ -> Error(VerificationFailed "BKI229 malformed generic float bits")
                | "unsigned", [], [], [], [ value ], [] ->
                    match UInt64.TryParse value with
                    | true, value -> finish (HirUnsignedConstant value)
                    | _ -> Error(VerificationFailed "BKI229 malformed generic unsigned constant")
                | "string", [], bytes, [], [], [] when bytes |> List.forall (fun value -> value >= 0L && value <= 255L) ->
                    finish (HirStringConstant(bytes |> List.map byte |> List.toArray |> ImmutableBytes.ofArray))
                | "bool", [], [], [ value ], [], [] -> finish (HirBooleanConstant value)
                | "unit", [], [], [], [], [] -> finish HirUnitConstant
                | "local", [], [ index ], [], [], [] -> local index |> Result.bind (HirLocal >> finish)
                | "function.address", [ key ], evidence, [], texts, [] ->
                    required resolveFunction "function" key
                    |> Result.bind (fun target ->
                        unsafeCallEvidence (HirUnsafeFunction target) key "function" evidence texts
                        |> Result.bind (fun at -> finishAt at (HirFunctionAddress target)))
                | "interface-method-address", subjectKey :: interfaceKey :: targetKey :: argumentKeys, [], [], [], [] ->
                    required resolveType "subject type" subjectKey
                    |> Result.bind (fun subject ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            required resolveFunction "function" targetKey
                            |> Result.bind (fun target ->
                                argumentKeys
                                |> List.map (required resolveType "interface argument type")
                                |> collect
                                |> Result.bind (fun arguments ->
                                    finish (HirInterfaceMethodAddress(subject, interfaceId, target, arguments))))))
                | "closed-thunk", [ targetKey; resultKey; failureKey ], [], [ hasFailure ], [], children ->
                    required resolveFunction "function" targetKey
                    |> Result.bind (fun target ->
                        required resolveType "result type" resultKey
                        |> Result.bind (fun resultType ->
                            (if hasFailure then
                                 required resolveType "failure type" failureKey |> Result.map Some
                             else
                                 Ok None)
                            |> Result.bind (fun failureType ->
                                children
                                |> List.map (fun child ->
                                    match
                                        child.Kind,
                                        child.Keys,
                                        child.Numbers,
                                        child.Flags,
                                        child.Texts,
                                        child.Children
                                    with
                                    | "closed-thunk.capture", [ fieldKey ], [], [], [], [ capture ] ->
                                        required resolveField "capture field" fieldKey
                                        |> Result.bind (fun field ->
                                            expression capture |> Result.map (fun capture -> field, capture))
                                    | _ -> Error(VerificationFailed "BKI229 malformed closed-thunk capture"))
                                |> collect
                                |> Result.bind (fun captures ->
                                    finish (HirClosedThunk(target, captures, resultType, failureType))))))
                | "transfer", [], [ disarm ], [ retires ], [], [ child ] ->
                    optionalCleanup disarm
                    |> Result.bind (fun disarm ->
                        expression child
                        |> Result.bind (fun child -> finish (HirTransfer(retires, disarm, child))))
                | "pass", [], [ index; disarm ], [ retires ], [ passing ], [ child ] when
                    index >= int64 Int32.MinValue && index <= int64 Int32.MaxValue
                    ->
                    mode passing
                    |> Result.bind (fun passing ->
                        optionalCleanup disarm
                        |> Result.bind (fun disarm ->
                            expression child
                            |> Result.bind (fun child ->
                                finish (HirPass(int index, passing, retires, disarm, child)))))
                | "call", target :: optionalFailureType, evidence, [ hasFailureType; hasFailure ], texts, children ->
                    required resolveFunction "function" target
                    |> Result.bind (fun target ->
                        unsafeCallEvidence (HirUnsafeFunction target) node.Keys.Head "function" evidence texts
                        |> Result.bind (fun at ->
                            (match hasFailureType, optionalFailureType with
                             | false, [] -> Ok None
                             | true, [ failureType ] ->
                                 required resolveType "failure type" failureType |> Result.map Some
                             | _ -> Error(VerificationFailed "BKI229 malformed generic call failure type"))
                            |> Result.bind (fun failureType ->
                                (match hasFailure, children with
                                 | false, children -> Ok(None, children)
                                 | true, failureNode :: children ->
                                     failure failureNode |> Result.map (fun failure -> Some failure, children)
                                 | _ -> Error(VerificationFailed "BKI229 malformed generic call failure"))
                                |> Result.bind (fun (callFailure, arguments) ->
                                    arguments
                                    |> List.map expression
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        finishAt at (HirCall(target, failureType, callFailure, arguments)))))))
                | "callable.call",
                  optionalFailureType,
                  evidence,
                  [ hasFailureType; hasFailure ],
                  texts,
                  callableNode :: children ->
                    (match hasFailureType, optionalFailureType with
                     | false, [] -> Ok None
                     | true, [ failureType ] -> required resolveType "failure type" failureType |> Result.map Some
                     | _ -> Error(VerificationFailed "BKI229 malformed callable failure type"))
                    |> Result.bind (fun failureType ->
                        (match hasFailure, children with
                         | false, children -> Ok(None, children)
                         | true, failureNode :: children ->
                             failure failureNode |> Result.map (fun failure -> Some failure, children)
                         | _ -> Error(VerificationFailed "BKI229 malformed callable failure"))
                        |> Result.bind (fun (callFailure, arguments) ->
                            expression callableNode
                            |> Result.bind (fun callable ->
                                unsafeCallEvidence
                                    (HirUnsafeCallable callable.Type)
                                    callableNode.NodeTypeKey
                                    "callable"
                                    evidence
                                    texts
                                |> Result.bind (fun at ->
                                    arguments
                                    |> List.map expression
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        finishAt
                                            at
                                            (HirCallableCall(callable, failureType, callFailure, arguments)))))))
                | "box-create", [ payloadKey ], [], [], [], failureNode :: arguments ->
                    required resolveType "payload type" payloadKey
                    |> Result.bind (fun payload ->
                        failure failureNode
                        |> Result.bind (fun callFailure ->
                            arguments
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun arguments -> finish (HirBoxCreate(payload, callFailure, arguments)))))
                | "list-reserve", [], [], [], [], [ failureNode; receiver; additional ] ->
                    failure failureNode
                    |> Result.bind (fun callFailure ->
                        expression receiver
                        |> Result.bind (fun receiver ->
                            expression additional
                            |> Result.bind (fun additional ->
                                finish (HirListReserve(receiver, additional, callFailure)))))
                | "list-add",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [ smallList ],
                  [],
                  [ failureNode; receiver; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression value
                                        |> Result.bind (fun value ->
                                            finish (
                                                HirListAdd(
                                                    smallList,
                                                    receiver,
                                                    value,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    callFailure
                                                )
                                            )))))))
                | "small-list-set",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [],
                  [],
                  [ failureNode; receiver; index; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression index
                                        |> Result.bind (fun index ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                finish (
                                                    HirSmallListSet(
                                                        receiver,
                                                        index,
                                                        value,
                                                        rejectedType,
                                                        valueField,
                                                        errorField,
                                                        callFailure
                                                    )
                                                ))))))))
                | "interface-call",
                  subjectKey :: interfaceKey :: targetKey :: remainingTypeKeys,
                  [ interfaceArgumentCount ],
                  [ hasFailureType; hasFailure ],
                  [],
                  children when
                    interfaceArgumentCount >= 0L
                    && interfaceArgumentCount <= int64 remainingTypeKeys.Length
                    ->
                    let interfaceArgumentKeys, optionalFailureType =
                        remainingTypeKeys |> List.splitAt (int interfaceArgumentCount)

                    required resolveType "subject type" subjectKey
                    |> Result.bind (fun subject ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            required resolveFunction "function" targetKey
                            |> Result.bind (fun target ->
                                interfaceArgumentKeys
                                |> List.map (required resolveType "interface argument type")
                                |> collect
                                |> Result.bind (fun interfaceArguments ->
                                    (match hasFailureType, optionalFailureType with
                                     | false, [] -> Ok None
                                     | true, [ failureType ] ->
                                         required resolveType "failure type" failureType |> Result.map Some
                                     | _ ->
                                         Error(
                                             VerificationFailed
                                                 "BKI229 malformed generic interface-call failure type"
                                         ))
                                    |> Result.bind (fun failureType ->
                                        (match hasFailure, children with
                                         | false, children -> Ok(None, children)
                                         | true, failureNode :: children ->
                                             failure failureNode
                                             |> Result.map (fun failure -> Some failure, children)
                                         | _ ->
                                             Error(
                                                 VerificationFailed
                                                     "BKI229 malformed generic interface-call failure"
                                             ))
                                        |> Result.bind (fun (callFailure, arguments) ->
                                            arguments
                                            |> List.map expression
                                            |> collect
                                            |> Result.bind (fun arguments ->
                                                finish (
                                                    HirInterfaceCall(
                                                        subject,
                                                        interfaceId,
                                                        target,
                                                        failureType,
                                                        callFailure,
                                                        arguments,
                                                        interfaceArguments
                                                    )
                                                ))))))))
                | "opaque-pack", [ implementerKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        expression child
                        |> Result.bind (fun child -> finish (HirOpaquePack(implementer, child))))
                | "erased-pack", [ implementerKey; interfaceKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            expression child
                            |> Result.bind (fun child -> finish (HirErasedPack(implementer, interfaceId, child)))))
                | "atomic", caseKeys, [], [], operation :: orderTexts, operands ->
                    match atomic operation, orderTexts |> List.map AtomicSemantics.tryDecodeOrder with
                    | Some operation, orders when orders |> List.forall Option.isSome ->
                        caseKeys
                        |> List.map (required resolveCase "atomic result case")
                        |> collect
                        |> Result.bind (fun cases ->
                            let resultCases =
                                match cases with
                                | [] -> Some None
                                | [ exchanged; mismatch ] ->
                                    Some(
                                        Some
                                            { Exchanged = exchanged
                                              Mismatch = mismatch
                                              Spurious = None }
                                    )
                                | [ exchanged; mismatch; spurious ] ->
                                    Some(
                                        Some
                                            { Exchanged = exchanged
                                              Mismatch = mismatch
                                              Spurious = Some spurious }
                                    )
                                | _ -> None

                            match resultCases with
                            | None -> Error(VerificationFailed "BKI229 malformed atomic result cases")
                            | Some resultCases ->
                                operands
                                |> List.map expression
                                |> collect
                                |> Result.bind (fun operands ->
                                    finish (
                                        HirAtomicOperation(
                                            operation,
                                            { Orders = orders |> List.choose id
                                              ResultCases = resultCases },
                                            operands
                                        )
                                    )))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR atomic operation")
                | "integer-named", [], [], [], [ operation ], operands ->
                    match IntegerNamedOperation.tryParse operation with
                    | Some operation ->
                        operands
                        |> List.map expression
                        |> collect
                        |> Result.bind (fun operands -> finish (HirIntegerNamed(operation, operands)))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR named integer operation")
                | "float-operation", [], [], [], [ operation ], operands ->
                    match FloatOperation.tryParse operation with
                    | Some operation ->
                        operands
                        |> List.map expression
                        |> collect
                        |> Result.bind (fun operands -> finish (HirFloatOperation(operation, operands)))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR float operation")
                | "structured-callback-scope", [ targetKey ], [], [], [], operands ->
                    required resolveFunction "structured callback scope primitive" targetKey
                    |> Result.bind (fun target ->
                        operands
                        |> List.map expression
                        |> collect
                        |> Result.bind (fun operands -> finish (HirStructuredCallbackScope(target, operands))))
                | "unary.process-argument-count", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "startup argument primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirProcessArgumentCount target, child))))
                | "unary.process-argument", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "startup argument primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirProcessArgument target, child))))
                | "unary.retained-callback-finish", [ targetKey ], [], [], [], [ child ] ->
                    required resolveFunction "thread primitive" targetKey
                    |> Result.bind (fun target ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(HirRetainedCallbackFinish target, child))))
                | "binary.retained-callback-start", [ targetKey ], [], [], [], [ storage; child ] ->
                    required resolveFunction "retained callback primitive" targetKey
                    |> Result.bind (fun target ->
                        expression storage
                        |> Result.bind (fun storage ->
                            expression child
                            |> Result.bind (fun child ->
                                finish (HirBinary(storage, HirRetainedCallbackStart target, child)))))
                | ("unary.view-from-raw" | "unary.mut-view-from-raw" as kind),
                  [],
                  [ start; length ],
                  proofFlags,
                  [ moduleName; declarationName; category; reason ],
                  [ child ] ->
                    unsafeEvidence start length proofFlags moduleName declarationName category reason
                    |> Result.bind (fun evidence ->
                        expression child
                        |> Result.bind (fun child ->
                            finish (
                                HirUnary(
                                    (if kind = "unary.view-from-raw" then
                                         HirViewFromRaw evidence
                                     else
                                         HirMutViewFromRaw evidence),
                                    child
                                )
                            )
                            |> Result.map (fun expression ->
                                { expression with
                                    Origin = UnsafeSiteId.range evidence.Site })))
                | kind, [], [], [], [], [ child ] when kind.StartsWith("unary.", StringComparison.Ordinal) ->
                    match unary (kind.Substring("unary.".Length)) with
                    | Some operation ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(operation, child)))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR unary operation")
                | "binary.runtime-scope-spawn", [ targetKey ], [], [], [], [ left; right ] ->
                    required resolveFunction "runtime primitive" targetKey
                    |> Result.bind (fun target ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right -> finish (HirBinary(left, HirScopeSpawn target, right)))))
                | "binary.structured-child-start", [ targetKey ], [], [], [], [ left; right ] ->
                    required resolveFunction "structured child start primitive" targetKey
                    |> Result.bind (fun target ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right ->
                                finish (HirBinary(left, HirStructuredChildStart target, right)))))
                | ("binary.span-from-raw" | "binary.mutable-span-from-raw" as kind),
                  [],
                  [ start; length ],
                  proofFlags,
                  [ moduleName; declarationName; category; reason ],
                  [ left; right ] ->
                    unsafeEvidence start length proofFlags moduleName declarationName category reason
                    |> Result.bind (fun evidence ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right ->
                                finish (
                                    HirBinary(
                                        left,
                                        (if kind = "binary.span-from-raw" then
                                             HirSpanFromRaw evidence
                                         else
                                             HirMutableSpanFromRaw evidence),
                                        right
                                    )
                                )
                                |> Result.map (fun expression ->
                                    { expression with
                                        Origin = UnsafeSiteId.range evidence.Site }))))
                | "mutable-span-get-disjoint-mut",
                  [ errorKey; outOfBoundsKey; duplicateKey ],
                  [],
                  [],
                  [],
                  [ failureNode; left; right ] ->
                    required resolveType "disjoint failure type" errorKey
                    |> Result.bind (fun errorType ->
                        required resolveCase "out-of-bounds case" outOfBoundsKey
                        |> Result.bind (fun outOfBounds ->
                            required resolveCase "duplicate case" duplicateKey
                            |> Result.bind (fun duplicate ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression left
                                    |> Result.bind (fun left ->
                                        expression right
                                        |> Result.bind (fun right ->
                                            finish (
                                                HirMutableSpanGetDisjointMutChecked(
                                                    left,
                                                    right,
                                                    errorType,
                                                    outOfBounds,
                                                    duplicate,
                                                    callFailure
                                                )
                                            )))))))
                | kind, [], [], [], [], [ left; right ] when kind.StartsWith("binary.", StringComparison.Ordinal) ->
                    match binary (kind.Substring("binary.".Length)) with
                    | Some operation ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right -> finish (HirBinary(left, operation, right))))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR binary operation")
                | "product", [ typeKey ], [], [], [], fields ->
                    required resolveType "product type" typeKey
                    |> Result.bind (fun owner ->
                        fields
                        |> List.map (fun field ->
                            match
                                field.Kind, field.Keys, field.Numbers, field.Flags, field.Texts, field.Children
                            with
                            | "field", [ fieldKey ], [], [], [], [ value ] ->
                                required resolveField "field" fieldKey
                                |> Result.bind (fun fieldId ->
                                    expression value |> Result.map (fun value -> fieldId, value))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product field"))
                        |> collect
                        |> Result.bind (fun fields -> finish (HirProduct(owner, fields))))
                | "fixed-array", [], [], [], [], values ->
                    values
                    |> List.map expression
                    |> collect
                    |> Result.bind (fun values -> finish (HirFixedArray values))
                | "fixed-array-repeat", [], [], [], [ length ], [ value ] ->
                    match System.UInt64.TryParse length with
                    | true, length ->
                        expression value
                        |> Result.bind (fun value -> finish (HirFixedArrayRepeat(value, KnownExtent length)))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR fixed-array repeat")
                | "fixed-array-repeat", [ extent ], [], [], [], [ value ] ->
                    required resolveType "constant extent" extent
                    |> Result.bind (fun extent ->
                        expression value
                        |> Result.bind (fun value -> finish (HirFixedArrayRepeat(value, DependentExtent extent))))
                | "scratch-allocator", [], [ localIndex ], [], [ capacity ], [] ->
                    match System.UInt64.TryParse capacity with
                    | true, capacity ->
                        local localIndex
                        |> Result.bind (fun localId -> finish (HirScratchAllocator(localId, KnownExtent capacity)))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR scratch capacity")
                | "scratch-allocator", [ extent ], [ localIndex ], [], [], [] ->
                    required resolveType "scratch capacity" extent
                    |> Result.bind (fun extent ->
                        local localIndex
                        |> Result.bind (fun localId -> finish (HirScratchAllocator(localId, DependentExtent extent))))
                | "field-get", [ fieldKey ], [], [], [], [ receiver ] ->
                    required resolveField "field" fieldKey
                    |> Result.bind (fun fieldId ->
                        expression receiver
                        |> Result.bind (fun receiver -> finish (HirField(receiver, fieldId))))
                | "sum-case", [ typeKey; caseKey ], [], [], [], values ->
                    required resolveType "sum type" typeKey
                    |> Result.bind (fun owner ->
                        required resolveCase "case" caseKey
                        |> Result.bind (fun caseId ->
                            values
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun values -> finish (HirSumCase(owner, caseId, values)))))
                | "match", [], [ subjectLocal; resultLocal ], [], [], subject :: arms ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                arms
                                |> List.map (fun arm ->
                                    let selection =
                                        match arm.Keys with
                                        | [] -> Ok None
                                        | [ selection ] ->
                                            required resolveType "arm selection" selection |> Result.map Some
                                        | _ -> Error(VerificationFailed "BKI229 malformed generic HIR match arm")

                                    match arm.Kind, arm.Numbers, arm.Flags, arm.Texts, arm.Children with
                                    | "match-arm", [], [ false ], [], [ patternNode; value ] ->
                                        selection
                                        |> Result.bind (fun selection ->
                                            pattern patternNode
                                            |> Result.bind (fun pattern ->
                                                expression value
                                                |> Result.map (fun value ->
                                                    { Pattern = pattern
                                                      Selection = selection
                                                      Condition = None
                                                      Value = value
                                                      Origin = origin })))
                                    | "match-arm", [], [ true ], [], [ patternNode; condition; value ] ->
                                        selection
                                        |> Result.bind (fun selection ->
                                            pattern patternNode
                                            |> Result.bind (fun pattern ->
                                                expression condition
                                                |> Result.bind (fun condition ->
                                                    expression value
                                                    |> Result.map (fun value ->
                                                        { Pattern = pattern
                                                          Selection = selection
                                                          Condition = Some condition
                                                          Value = value
                                                          Origin = origin }))))
                                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR match arm"))
                                |> collect
                                |> Result.bind (fun arms ->
                                    finish (HirMatch(subject, subjectLocal, arms, resultLocal))))))
                | "is", [], [ subjectLocal; resultLocal ], [ negated ], [], [ subject; patternNode ] ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                pattern patternNode
                                |> Result.bind (fun valuePattern ->
                                    finish (HirIs(subject, subjectLocal, valuePattern, resultLocal, negated))))))
                | "fail", [ failureTypeKey ], [ localIndex ], [], [], [ child; failureNode ] ->
                    required resolveType "failure type" failureTypeKey
                    |> Result.bind (fun failureType ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression child
                            |> Result.bind (fun child ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    finish (HirFail(localId, child, failureType, callFailure))))))
                | "catch", [], [ localIndex; resultLocal ], [], [], [ value; handler ] ->
                    local localIndex
                    |> Result.bind (fun localId ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression value
                            |> Result.bind (fun value ->
                                expression handler
                                |> Result.bind (fun handler ->
                                    finish (HirCatch(value, localId, handler, resultLocal))))))
                | "attempt", [ successKey; failureKey ], [ payloadLocal; resultLocal ], [], [], [ value ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveCase "failure case" failureKey
                        |> Result.bind (fun failureCase ->
                            local payloadLocal
                            |> Result.bind (fun payloadLocal ->
                                local resultLocal
                                |> Result.bind (fun resultLocal ->
                                    expression value
                                    |> Result.bind (fun value ->
                                        finish (
                                            HirAttempt(value, success, failureCase, payloadLocal, resultLocal)
                                        ))))))
                | "try-result",
                  [ successKey; successFieldKey; failureKey; failureFieldKey; failureTypeKey ],
                  [ payloadLocal ],
                  [],
                  [],
                  [ value; failureNode ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveField "success field" successFieldKey
                        |> Result.bind (fun successField ->
                            required resolveCase "failure case" failureKey
                            |> Result.bind (fun failureCase ->
                                required resolveField "failure field" failureFieldKey
                                |> Result.bind (fun failureField ->
                                    required resolveType "failure type" failureTypeKey
                                    |> Result.bind (fun failureType ->
                                        local payloadLocal
                                        |> Result.bind (fun payloadLocal ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                failure failureNode
                                                |> Result.bind (fun callFailure ->
                                                    finish (
                                                        HirTryResult(
                                                            value,
                                                            success,
                                                            successField,
                                                            failureCase,
                                                            failureField,
                                                            payloadLocal,
                                                            failureType,
                                                            callFailure
                                                        )
                                                    )))))))))
                | "await", [], [], [ false ], [], [ value ] ->
                    expression value
                    |> Result.bind (fun value -> finish (HirAwait(ExplicitAwait, value)))
                | "await", [ targetKey ], [], [ true ], [], [ value ] ->
                    required resolveFunction "function" targetKey
                    |> Result.bind (fun target ->
                        expression value
                        |> Result.bind (fun value -> finish (HirAwait(AwaitForProtocol target, value))))
                | "block.value", [], [], [], [], children when not children.IsEmpty ->
                    children
                    |> List.take (children.Length - 1)
                    |> List.map statement
                    |> collect
                    |> Result.bind (fun statements ->
                        expression (List.last children)
                        |> Result.bind (fun tail -> finish (HirBlockValue(statements, tail))))
                | "panic", [], [], [], [], [] -> finish HirPanic
                | "trap", [], [], [], [], [] -> finish HirTrap
                | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR expression '{node.Kind}'"))

        and statement node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "statement.return", [], [ returnLocal ], [], [], [ value ] ->
                local returnLocal
                |> Result.bind (fun returnLocal ->
                    expression value
                    |> Result.map (fun value -> HirReturn(returnLocal, value, origin)))
            | "statement.expression", [], [], [], [], [ value ] ->
                expression value
                |> Result.map (fun value -> HirExpressionStatement(value, origin))
            | "statement.local", [], [ localIndex ], [ mutable' ], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirLocalDeclaration(localId, mutable', value, origin)))
            | "statement.assign", [], [ localIndex ], [], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirAssignment(localId, value, origin)))
            | "statement.field-assign", [], [], [], [], [ target; value ] ->
                expression target
                |> Result.bind (fun target ->
                    expression value
                    |> Result.map (fun value -> HirFieldAssignment(target, value, origin)))
            | "statement.if", [], [ yesCount ], [], [], condition :: children when
                yesCount >= 0L && yesCount <= int64 children.Length
                ->
                expression condition
                |> Result.bind (fun condition ->
                    let yesNodes, noNodes = children |> List.splitAt (int yesCount)

                    yesNodes
                    |> List.map statement
                    |> collect
                    |> Result.bind (fun yes ->
                        noNodes
                        |> List.map statement
                        |> collect
                        |> Result.map (fun no -> HirIf(condition, yes, no, origin))))
            | "statement.while", [], [], [], [], condition :: body ->
                expression condition
                |> Result.bind (fun condition ->
                    body
                    |> List.map statement
                    |> collect
                    |> Result.map (fun body -> HirWhile(condition, body, origin)))
            | "statement.loop", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirLoop(body, origin))
            | "statement.await-for", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirAwaitFor(body, origin))
            | "statement.break", [], [], [], [], [] -> Ok(HirBreak origin)
            | "statement.continue", [], [], [], [], [] -> Ok(HirContinue origin)
            | "statement.defer", [ targetKey ], [ cleanupIndex ], [], [], captures ->
                required resolveFunction "defer function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        captures
                        |> List.map (fun capture ->
                            match
                                capture.Kind,
                                capture.Keys,
                                capture.Numbers,
                                capture.Flags,
                                capture.Texts,
                                capture.Children
                            with
                            | "capture", [ typeKey ], [ localIndex; disarmIndex ], [], [ passing ], [] ->
                                local localIndex
                                |> Result.bind (fun localId ->
                                    mode passing
                                    |> Result.bind (fun passing ->
                                        required resolveType "capture type" typeKey
                                        |> Result.bind (fun typeId ->
                                            optionalCleanup disarmIndex
                                            |> Result.map (fun disarm -> localId, passing, typeId, disarm))))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR defer capture"))
                        |> collect
                        |> Result.map (fun captures -> HirDefer(cleanupId, target, captures, origin))))
            | "statement.use", [ targetKey ], [ cleanupIndex; localIndex ], [], [], [ value ] ->
                required resolveFunction "use function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression value
                            |> Result.map (fun value ->
                                HirUse(cleanupId, localId, StaticCleanupTarget target, value, origin)))))
            | "statement.use-callable", [ typeKey ], [ cleanupIndex; localIndex ], [], [], [ value ] ->
                required resolveType "use callable type" typeKey
                |> Result.bind (fun typeId ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression value
                            |> Result.map (fun value ->
                                HirUse(cleanupId, localId, CallableEnvironmentCleanupTarget typeId, value, origin)))))
            | "statement.block", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirBlock(body, origin))
            | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR statement '{node.Kind}'")

        body
        |> List.map statement
        |> collect
        |> Result.map (fun statements -> statements, unsafeCalls |> Seq.toList)

    let rehydrateGenericBody
        (selected: SelectedGenericDefinition)
        resolveType
        resolveFunction
        resolveInterface
        resolveField
        resolveCase
        allocateLocal
        allocateCleanup
        parameters
        =
        let definition = ProjectionBundle.selectedDefinitionFacts selected

        rehydrateRawGenericBody
            definition.DefinitionKey
            resolveType
            resolveFunction
            resolveInterface
            resolveField
            resolveCase
            allocateLocal
            allocateCleanup
            parameters
            definition.Body
