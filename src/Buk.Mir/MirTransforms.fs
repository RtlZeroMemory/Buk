// What this file is:
// MirTransforms owns raw MIR phase rewrites.
// What it does:
// Rewrites admitted input data without verifying or constructing accepted wrappers.
// Why and how:
// Each phase rewrites raw MIR using its existing specialization or primitive rules. Source and output verification remain in MirAdmission, so transformation does not grant authority.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


module internal MirTransforms =
    open MirFacts
    open MirAuthority
    open MirRelationInference
    open MirMaterialization

    // One body's interface resolution: its lookup tables (charged as they are built), the
    // selections it records and its function rewriter (exact conformance targets, erased
    // opaque types, stripped opaque packs, collapsed Never failures). Instantiation applies it
    // to every function; specialization only to the functions that still hold an interface site.
    type private InterfaceRewriter =
        { RewriteAll: MirFunction list -> Result<MirFunction list, string>
          Rewrite: MirFunction -> Result<MirFunction, string>
          FixedArrays: Map<TypeId, MirFixedArray>
          Selections: ResizeArray<MirSpecializationSelection> }

    let private interfaceRewriter checkWork builtins constantFailures (body: UncheckedMir) =
        let selections = ResizeArray<MirSpecializationSelection>()
        let conformances = conformanceIndex body.Conformances

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let typeApplications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let typeDefinitions =
            body.Types
            |> mapWithWork checkWork (fun definition -> definition.TypeId, definition)

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let opaqueTypes =
            body.OpaqueInterfaces
            |> mapWithWork checkWork (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)

        let erasedTypes =
            body.ErasedInterfaces
            |> Seq.map (fun item ->
                checkWork ()
                item.TypeId)
            |> Set.ofSeq

        let interfaceApplications =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application -> application.FunctionId, application)

        let interfaceMethodsById =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods |> List.map (fun method' -> method'.FunctionId, method'))
            |> Map.ofList

        // Preserve the normalization work charge without building an unused index.
        body.FunctionApplications |> List.iter (fun _ -> checkWork ())

        let substituteType =
            structuralTypeSubstitutionWithWork checkWork builtins constantFailures body

        let implementationTarget (conformance: MirConformance) bindings slot methodArguments target =
            let method' =
                body.Interfaces
                |> List.find (fun value -> value.InterfaceId = conformance.InterfaceId)
                |> _.Methods
                |> List.find (fun value -> value.FunctionId = slot)

            resolveAppliedConformanceTarget body substituteType conformance bindings method' methodArguments target

        let eraseType typeId =
            Map.tryFind typeId opaqueTypes |> Option.defaultValue typeId

        let mapResults transform values =
            let rec loop reversed remaining =
                checkWork ()

                match remaining with
                | [] -> Ok(List.rev reversed)
                | value :: rest ->
                    match transform value with
                    | Error problem -> Error problem
                    | Ok transformed -> loop (transformed :: reversed) rest

            loop [] values

        let templateIds =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId)
            |> Set.ofList

        let executableIds =
            (body.Functions |> List.map _.FunctionId)
            @ (body.ImportedFunctions |> List.map _.FunctionId)
            @ (body.FunctionApplications |> List.map _.FunctionId)
            |> Set.ofList

        // Instantiated still names interface slots. prepareSpecialization
        // rewrites Discharge addresses; ordinary calls stay until a concrete
        // executable target exists.
        let keepInterfaceDispatch target =
            not (executableIds.Contains target)
            && (templateIds.Contains target || body.Phase = Instantiated)

        let dispatchInterface original resolved rewrite =
            match resolved with
            | Error _ -> Ok original
            | Ok target when keepInterfaceDispatch target -> Ok original
            | Ok target -> Ok(rewrite target)

        let collapseNever failure =
            match failure, Map.tryFind NeverType body.AuthenticatedTypes with
            | Some source, Some neverId when source = neverId -> None
            | _ -> failure

        let targetFailure target =
            body.Functions
            |> List.tryFind (fun function' -> function'.FunctionId = target)
            |> Option.map (fun function' -> collapseNever function'.FailureType)
            |> Option.orElseWith (fun () ->
                body.FunctionApplications
                |> List.tryFind (fun application -> application.FunctionId = target)
                |> Option.bind (fun application ->
                    body.FunctionTemplates
                    |> List.tryFind (fun template -> template.Function.FunctionId = application.TemplateFunctionId)
                    |> Option.map (fun template ->
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        collapseNever (template.Function.FailureType |> Option.map (substituteType substitution)))))

        let interfaceTarget
            (subject: TypeId)
            (interfaceId: InterfaceId)
            (slot: FunctionId)
            (interfaceArguments: TypeId list)
            =
            let implementer = eraseType subject

            let selected =
                selectExactConformance
                    constructors
                    typeApplications
                    typeDefinitions
                    fixedArrays
                    conformances
                    implementer
                    interfaceId
                    interfaceArguments

            match selected with
            | NoExactConformance ->
                Error(
                    $"MIR028 no exact conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                )
            | ExactConformance(conformance, bindings) ->
                let templateSlot, methodArguments =
                    match Map.tryFind slot interfaceApplications with
                    | Some application -> application.TemplateFunctionId, application.Arguments
                    | None -> slot, []

                match conformance.MethodBindings |> List.tryFind (_.Slot >> (=) templateSlot) with
                | Some { Target = target } ->
                    match implementationTarget conformance bindings templateSlot methodArguments target with
                    | Error problem -> Error problem
                    | Ok selected ->
                        selections.Add
                            { SubjectTypeId =
                                if Map.tryFind DischargeProtocol body.AuthenticatedProtocols = Some interfaceId then
                                    subject
                                else
                                    implementer
                              InterfaceId = interfaceId
                              SlotFunctionId = templateSlot
                              ConformanceId = conformance.ConformanceId
                              ParentConformanceId = conformance.ParentConformanceId
                              BoundFunctionId = selected }

                        Ok selected
                | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}"
            | AmbiguousExactConformance ->
                Error(
                    $"MIR028 ambiguous conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                )

        let rec value (input: MirValue) =
            checkWork ()

            let result kind =
                Ok
                    { input with
                        Kind = kind
                        Type = eraseType input.Type }

            match input.Kind with
            | MirTransfer(retires, cleanup, transferred) ->
                value transferred
                |> Result.bind (fun transferred -> result (MirTransfer(retires, cleanup, transferred)))
            | MirPass(index, mode, retires, disarm, passed) ->
                value passed
                |> Result.bind (fun passed -> result (MirPass(index, mode, retires, disarm, passed)))
            | MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments) ->
                match mapResults value arguments with
                | Error problem -> Error problem
                | Ok arguments ->
                    if erasedTypes.Contains subject then
                        result (MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments))
                    else
                        dispatchInterface
                            (MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments))
                            (interfaceTarget subject interfaceId slot interfaceArguments)
                            (fun target -> MirCall(target, arguments))
                        |> Result.bind result
            | MirOpaquePack(_, nested) -> value nested
            | MirErasedPack(implementer, interfaceId, nested) ->
                value nested
                |> Result.bind (fun nested -> result (MirErasedPack(implementer, interfaceId, nested)))
            | MirInterfaceMethodAddress(subject, interfaceId, slot, arguments) ->
                // Instantiated names the Discharge slot; specialize rewrites it.
                // The instantiate probe still resolves the slot so generic
                // custom Discharge conformances stay retained.
                let slot = interfaceMethodSlot interfaceMethodsById interfaceApplications slot
                let original = MirInterfaceMethodAddress(subject, interfaceId, slot, arguments)

                match interfaceTarget subject interfaceId slot arguments with
                | Ok target when body.Phase = Instantiated -> result (MirFunctionAddress target)
                | Ok _ -> result original
                | Error problem when body.Phase = Instantiated -> Error problem
                | Error _ -> result original
            | MirStructuredCallbackScope(target, operands) ->
                mapResults value operands
                |> Result.bind (fun operands -> result (MirStructuredCallbackScope(target, operands)))
            | MirCall(target, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments -> result (MirCall(target, arguments)))
            | MirCallableCall(callable, arguments) ->
                value callable
                |> Result.bind (fun callable ->
                    mapResults value arguments
                    |> Result.bind (fun arguments -> result (MirCallableCall(callable, arguments))))
            | MirAtomicOperation(operation, plan, operands) ->
                mapResults value operands
                |> Result.bind (fun operands -> result (MirAtomicOperation(operation, plan, operands)))
            | MirFloatOperation(operation, operands) ->
                mapResults value operands
                |> Result.bind (fun operands -> result (MirFloatOperation(operation, operands)))
            | MirIntegerNamed(operation, operands) ->
                mapResults value operands
                |> Result.bind (fun operands -> result (MirIntegerNamed(operation, operands)))
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                captures
                |> mapResults (fun (field, capture) -> value capture |> Result.map (fun capture -> field, capture))
                |> Result.bind (fun captures ->
                    result (
                        let cleanup: MirClosureCleanupPlan =
                            { Origins =
                                cleanup.Origins
                                |> List.map (fun (origin, action) ->
                                    (match origin with
                                     | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                     | MirCanonicalLocalCleanup(local, typeId) ->
                                         MirCanonicalLocalCleanup(local, eraseType typeId)
                                     | MirCanonicalFieldCleanup(field, typeId) ->
                                         MirCanonicalFieldCleanup(field, eraseType typeId)
                                     | MirCanonicalPlaceCleanup place ->
                                         MirCanonicalPlaceCleanup
                                             { Root = place.Root
                                               FieldPath =
                                                 place.FieldPath
                                                 |> List.map (fun (owner, field) -> eraseType owner, field)
                                               Type = eraseType place.Type }),
                                    match action with
                                    | MirClosureDeferredThunk(target, captures) ->
                                        MirClosureDeferredThunk(
                                            target,
                                            captures
                                            |> List.map (fun (field, mode, typeId) -> field, mode, eraseType typeId)
                                        )
                                    | MirClosureStaticCleanup(field, typeId, target) ->
                                        MirClosureStaticCleanup(field, eraseType typeId, target)
                                    | MirClosureIntrinsicCleanup(field, typeId, operation) ->
                                        MirClosureIntrinsicCleanup(field, eraseType typeId, operation)
                                    | MirClosureCallableCleanup(field, typeId) ->
                                        MirClosureCallableCleanup(field, eraseType typeId))
                              Actions =
                                cleanup.Actions
                                |> List.map (function
                                    | MirClosureDeferredThunk(target, captures) ->
                                        MirClosureDeferredThunk(
                                            target,
                                            captures
                                            |> List.map (fun (field, mode, typeId) -> field, mode, eraseType typeId)
                                        )
                                    | MirClosureStaticCleanup(field, typeId, target) ->
                                        MirClosureStaticCleanup(field, eraseType typeId, target)
                                    | MirClosureIntrinsicCleanup(field, typeId, operation) ->
                                        MirClosureIntrinsicCleanup(field, eraseType typeId, operation)
                                    | MirClosureCallableCleanup(field, typeId) ->
                                        MirClosureCallableCleanup(field, eraseType typeId))
                              Reclaims = cleanup.Reclaims |> List.map (fun (field, typeId) -> field, eraseType typeId) }

                        MirClosedThunk(
                            target,
                            captures,
                            eraseType resultType,
                            failureType |> Option.map eraseType,
                            cleanup
                        )
                    ))
            | MirUnary(operation, operand) ->
                value operand
                |> Result.bind (fun operand -> result (MirUnary(operation, operand)))
            | MirBinary(left, operation, right) ->
                value left
                |> Result.bind (fun left ->
                    value right
                    |> Result.bind (fun right -> result (MirBinary(left, operation, right))))
            | MirProduct(typeId, fields) ->
                fields
                |> mapResults (fun (fieldId, fieldValue) ->
                    value fieldValue |> Result.map (fun fieldValue -> fieldId, fieldValue))
                |> Result.bind (fun fields -> result (MirProduct(typeId, fields)))
            | MirFixedArrayValue values ->
                mapResults value values
                |> Result.bind (fun values -> result (MirFixedArrayValue values))
            | MirFixedArrayRepeat(value', length) ->
                value value'
                |> Result.bind (fun value' -> result (MirFixedArrayRepeat(value', length)))
            | MirField(receiver, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirField(receiver, fieldId)))
            | MirSumCase(typeId, caseId, payload) ->
                mapResults value payload
                |> Result.bind (fun payload -> result (MirSumCase(typeId, caseId, payload)))
            | MirCaseTest(receiver, caseId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCaseTest(receiver, caseId)))
            | MirCasePayload(receiver, caseId, fieldId, consuming) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCasePayload(receiver, caseId, fieldId, consuming)))
            | MirAwait awaited -> value awaited |> Result.bind (fun awaited -> result (MirAwait awaited))
            | _ ->
                Ok
                    { input with
                        Type = eraseType input.Type }

        let instruction input =
            checkWork ()

            match input with
            | MirDeclareLocal(local, mutable', typeId) -> Ok(MirDeclareLocal(local, mutable', eraseType typeId))
            | MirSnapshotLocal(local, stored) ->
                value stored |> Result.map (fun stored -> MirSnapshotLocal(local, stored))
            | MirInitializeLocal(local, stored) ->
                value stored |> Result.map (fun stored -> MirInitializeLocal(local, stored))
            | MirStoreLocal(local, stored) -> value stored |> Result.map (fun stored -> MirStoreLocal(local, stored))
            | MirStoreField(local, path, stored) ->
                value stored
                |> Result.map (fun stored ->
                    MirStoreField(local, path |> List.map (fun (owner, field) -> eraseType owner, field), stored))
            | MirEvaluate evaluated -> value evaluated |> Result.map MirEvaluate
            | MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)) ->
                Ok(
                    MirRegisterCleanup(
                        cleanupId,
                        MirDeferredThunk(
                            target,
                            captures
                            |> List.map (fun (local, mode, typeId, cleanup) -> local, mode, eraseType typeId, cleanup)
                        )
                    )
                )
            | MirRegisterCleanup(cleanupId, MirStaticCleanup(local, typeId, target)) ->
                Ok(MirRegisterCleanup(cleanupId, MirStaticCleanup(local, eraseType typeId, target)))
            | MirRegisterCleanup(cleanupId, MirIntrinsicCleanup(local, typeId, operation)) ->
                Ok(MirRegisterCleanup(cleanupId, MirIntrinsicCleanup(local, eraseType typeId, operation)))
            | MirRegisterCleanup(cleanupId, MirCallableCleanup(local, typeId)) ->
                Ok(MirRegisterCleanup(cleanupId, MirCallableCleanup(local, eraseType typeId)))
            | MirRetireLocal(local, typeId) -> Ok(MirRetireLocal(local, eraseType typeId))
            | MirStorageDead _ as scopeEnd -> Ok scopeEnd
            | MirReserveArgument(window, reserved) ->
                value reserved
                |> Result.map (fun reserved -> MirReserveArgument(window, reserved))
            | MirStorageReclaim place ->
                Ok(
                    MirStorageReclaim
                        { place with
                            Type = eraseType place.Type
                            FieldPath = place.FieldPath |> List.map (fun (owner, field) -> eraseType owner, field) }
                )
            | declaration -> Ok declaration

        let terminator input =
            checkWork ()

            match input with
            | MirReturn returned -> value returned |> Result.map MirReturn
            | MirFail failed -> value failed |> Result.map MirFail
            | MirInvoke(target, arguments, success, failure) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvoke(target, arguments, success, failure))
            | MirInvokeNoPanic(target, arguments, success) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokeNoPanic(target, arguments, success))
            | MirInvokePanic(target, arguments, success, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokePanic(target, arguments, success, panic))
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments ->
                    match targetFailure target with
                    | Some None -> MirInvokePanic(target, arguments, success, panic)
                    | _ -> MirInvokeFailurePanic(target, arguments, success, failure, panic))
            | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                value callable
                |> Result.bind (fun callable ->
                    mapResults value arguments
                    |> Result.map (fun arguments -> MirCallableInvoke(callable, arguments, success, failure, panic)))
            | MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure, interfaceArguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    dispatchInterface
                        (MirInterfaceInvoke(
                            subject,
                            interfaceId,
                            slot,
                            arguments,
                            success,
                            failure,
                            interfaceArguments
                        ))
                        (interfaceTarget subject interfaceId slot interfaceArguments)
                        (fun target -> MirInvoke(target, arguments, success, failure)))
            | MirInterfaceInvokeNoPanic(subject, interfaceId, slot, arguments, success, interfaceArguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    if erasedTypes.Contains subject then
                        Ok(
                            MirInterfaceInvokeNoPanic(
                                subject,
                                interfaceId,
                                slot,
                                arguments,
                                success,
                                interfaceArguments
                            )
                        )
                    else
                        dispatchInterface
                            (MirInterfaceInvokeNoPanic(
                                subject,
                                interfaceId,
                                slot,
                                arguments,
                                success,
                                interfaceArguments
                            ))
                            (interfaceTarget subject interfaceId slot interfaceArguments)
                            (fun target -> MirInvokeNoPanic(target, arguments, success)))
            | MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic, interfaceArguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    dispatchInterface
                        (MirInterfaceInvokePanic(
                            subject,
                            interfaceId,
                            slot,
                            arguments,
                            success,
                            panic,
                            interfaceArguments
                        ))
                        (interfaceTarget subject interfaceId slot interfaceArguments)
                        (fun target -> MirInvokePanic(target, arguments, success, panic)))
            | MirInterfaceInvokeFailurePanic(subject,
                                             interfaceId,
                                             slot,
                                             arguments,
                                             success,
                                             failure,
                                             panic,
                                             interfaceArguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    dispatchInterface
                        (MirInterfaceInvokeFailurePanic(
                            subject,
                            interfaceId,
                            slot,
                            arguments,
                            success,
                            failure,
                            panic,
                            interfaceArguments
                        ))
                        (interfaceTarget subject interfaceId slot interfaceArguments)
                        (fun target ->
                            match targetFailure target with
                            | Some None -> MirInvokePanic(target, arguments, success, panic)
                            | _ -> MirInvokeFailurePanic(target, arguments, success, failure, panic)))
            | MirBoxCreate(payload, box, values, success, failure, initialization) ->
                mapResults value values
                |> Result.map (fun values ->
                    MirBoxCreate(eraseType payload, eraseType box, values, success, failure, initialization))
            | MirSystemBoxAllocate(payload, box, values, success, failure, initialization) ->
                mapResults value values
                |> Result.map (fun values ->
                    MirSystemBoxAllocate(eraseType payload, eraseType box, values, success, failure, initialization))
            | MirListReserve(receiver, additional, success, failure) ->
                mapResults value [ receiver; additional ]
                |> Result.map (function
                    | [ receiver; additional ] -> MirListReserve(receiver, additional, success, failure)
                    | _ -> invalidOp "MirListReserve value arity changed during materialization")
            | MirSystemListReserve(receiver, additional, success, failure) ->
                mapResults value [ receiver; additional ]
                |> Result.map (function
                    | [ receiver; additional ] -> MirSystemListReserve(receiver, additional, success, failure)
                    | _ -> invalidOp "MirSystemListReserve value arity changed during materialization")
            | MirSmallListAdd(receiver, additional, success, failure) ->
                mapResults value [ receiver; additional ]
                |> Result.map (function
                    | [ receiver; additional ] -> MirSmallListAdd(receiver, additional, success, failure)
                    | _ -> invalidOp "MirSmallListAdd value arity changed during materialization")
            | MirSmallListSet(receiver, index, added, success, failure) ->
                mapResults value [ receiver; index; added ]
                |> Result.map (function
                    | [ receiver; index; added ] -> MirSmallListSet(receiver, index, added, success, failure)
                    | _ -> invalidOp "MirSmallListSet value arity changed during materialization")
            | MirCheckedBinary(left, operation, right, resultType, success, panic) ->
                mapResults value [ left; right ]
                |> Result.map (function
                    | [ left; right ] -> MirCheckedBinary(left, operation, right, eraseType resultType, success, panic)
                    | _ -> invalidOp "MirCheckedBinary value arity changed during materialization")
            | MirCheckedBinaryFailure(left,
                                      operation,
                                      right,
                                      resultType,
                                      failureType,
                                      outOfBounds,
                                      duplicate,
                                      success,
                                      failure,
                                      bounds,
                                      distinct) ->
                let mapOptional operand =
                    match operand with
                    | None -> Ok None
                    | Some operand -> value operand |> Result.map Some

                mapResults value [ left; right ]
                |> Result.bind (function
                    | [ left; right ] ->
                        mapOptional bounds
                        |> Result.bind (fun bounds ->
                            mapOptional distinct
                            |> Result.map (fun distinct ->
                                MirCheckedBinaryFailure(
                                    left,
                                    operation,
                                    right,
                                    eraseType resultType,
                                    eraseType failureType,
                                    outOfBounds,
                                    duplicate,
                                    success,
                                    failure,
                                    bounds,
                                    distinct
                                )))
                    | _ -> invalidOp "MirCheckedBinaryFailure value arity changed during materialization")
            | MirCheckedRefCount(operation, operand, resultType, success, panic) ->
                value operand
                |> Result.map (fun operand ->
                    MirCheckedRefCount(operation, operand, eraseType resultType, success, panic))
            | MirTryResult(result, okCase, success, errorCase, failure) ->
                value result
                |> Result.map (fun result -> MirTryResult(result, okCase, success, errorCase, failure))
            | MirBranch(condition, yes, no) ->
                value condition |> Result.map (fun condition -> MirBranch(condition, yes, no))
            | other -> Ok other

        let rewrite (function': MirFunction) =
            checkWork ()

            function'.Blocks
            |> mapResults (fun block ->
                checkWork ()

                mapResults instruction block.Instructions
                |> Result.bind (fun instructions ->
                    match block.Terminator with
                    | None ->
                        Ok
                            { block with
                                Instructions = instructions }
                    | Some current ->
                        terminator current
                        |> Result.map (fun current ->
                            { block with
                                Instructions = instructions
                                Terminator = Some current })))
            |> Result.map (fun blocks ->
                { function' with
                    Parameters =
                        function'.Parameters
                        |> List.map (fun parameter ->
                            checkWork ()

                            { parameter with
                                Type = eraseType parameter.Type })
                    ResultType = eraseType function'.ResultType
                    FailureType = function'.FailureType |> Option.map eraseType
                    Blocks = blocks })

        { RewriteAll = mapResults rewrite
          Rewrite = rewrite
          FixedArrays = fixedArrays
          Selections = selections }

    // The functions that reach Panic: through a self-panicking block, a Panic terminator or an
    // invoke of a function that reaches it; a published panic contract keeps its exit (A27).
    // Membership only grows, so the fixpoint ends.
    let private panicReachingFunctions
        checkWork
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (importedFunctions: MirImportedFunction list)
        (functions: MirFunction list)
        =
        // A block that panics by itself: a checked fixed-array index or a scratch allocator.
        let blockPanics block =
            blockHasCheckedIndex
                (fun typeId ->
                    Map.tryFind typeId fixedArrays
                    |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                block
            || (block.Instructions
                |> List.exists (function
                    | (MirInitializeLocal(_, { Kind = MirScratchAllocator _ }) | MirStoreLocal(_,
                                                                                               { Kind = MirScratchAllocator _ })) ->
                        true
                    | _ -> false))

        let reachesPanic (panicFunctions: Set<FunctionId>) (function': MirFunction) =
            checkWork ()

            let blocks =
                function'.Blocks |> mapWithWork checkWork (fun block -> block.Id, block)

            let pending = Queue<BlockId>()
            let reached = HashSet<BlockId>()
            let mutable panics = false
            pending.Enqueue function'.Blocks.Head.Id

            let enqueue target =
                if reached.Add target then
                    pending.Enqueue target

            while pending.Count > 0 && not panics do
                checkWork ()
                let block = blocks[pending.Dequeue()]

                if blockPanics block then
                    panics <- true
                else
                    match block.Terminator with
                    | Some MirPanic -> panics <- true
                    | Some(MirInvokePanic(target, _, success, panic)) ->
                        enqueue success

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                        enqueue success
                        enqueue failure

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirBoxCreate(_, _, _, success, failure, initialization))
                    | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
                        enqueue success
                        enqueue failure

                        initialization
                        |> Option.filter (fun plan -> panicFunctions.Contains plan.Initializer)
                        |> Option.bind _.Panic
                        |> Option.iter enqueue
                    | Some(MirCheckedRefCount _) -> panics <- true
                    | Some(MirCallableInvoke(_, _, _, _, Some _)) -> panics <- true
                    | _ -> MirTerminator.blockSuccessors block.Terminator |> List.iter enqueue

            panics

        // A function whose published contract may panic keeps its Panic exit (A27).
        let mutable panicFunctions =
            (importedFunctions
             |> List.choose (fun function' ->
                 checkWork ()

                 if function'.MayPanic then
                     Some function'.FunctionId
                 else
                     None))
            @ (functions
               |> List.choose (fun function' ->
                   if function'.PublishedPanic then
                       Some function'.FunctionId
                   else
                       None))
            |> Set.ofList

        let mutable changed = true

        while changed do
            checkWork ()

            let next =
                functions
                |> List.fold
                    (fun state function' ->
                        // Membership is monotone: a function already known to
                        // reach Panic keeps reaching it, so it is not rescanned.
                        if
                            not (Set.contains function'.FunctionId panicFunctions)
                            && reachesPanic panicFunctions function'
                        then
                            Set.add function'.FunctionId state
                        else
                            state)
                    panicFunctions

            changed <- next <> panicFunctions
            panicFunctions <- next

        panicFunctions

    // Invokes of targets that never panic lose their Panic edge, and the blocks no longer
    // reachable are pruned.
    let private prunePanicExits checkWork (panicFunctions: Set<FunctionId>) (functions: MirFunction list) =
        functions
        |> List.map (fun function' ->
            checkWork ()

            let blocks =
                function'.Blocks
                |> List.map (fun block ->
                    checkWork ()

                    let terminator =
                        match block.Terminator with
                        | Some(MirInvokePanic(target, arguments, success, _)) when
                            not (panicFunctions.Contains target)
                            ->
                            Some(MirInvokeNoPanic(target, arguments, success))
                        | Some(MirInvokeFailurePanic(target, arguments, success, failure, _)) when
                            not (panicFunctions.Contains target)
                            ->
                            Some(MirInvoke(target, arguments, success, failure))
                        | Some(MirBoxCreate(payload, owner, arguments, success, failure, Some plan)) when
                            not (panicFunctions.Contains plan.Initializer)
                            ->
                            Some(
                                MirBoxCreate(
                                    payload,
                                    owner,
                                    arguments,
                                    success,
                                    failure,
                                    Some { plan with Panic = None }
                                )
                            )
                        | Some(MirSystemBoxAllocate(payload, owner, arguments, success, failure, Some plan)) when
                            not (panicFunctions.Contains plan.Initializer)
                            ->
                            Some(
                                MirSystemBoxAllocate(
                                    payload,
                                    owner,
                                    arguments,
                                    success,
                                    failure,
                                    Some { plan with Panic = None }
                                )
                            )
                        | current -> current

                    if obj.ReferenceEquals(terminator, block.Terminator) then
                        block
                    else
                        { block with Terminator = terminator })

            let byId = blocks |> mapWithWork checkWork (fun block -> block.Id, block)
            let pending = Queue<BlockId>()
            let reached = HashSet<BlockId>()
            pending.Enqueue blocks.Head.Id

            while pending.Count > 0 do
                checkWork ()
                let target = pending.Dequeue()

                if reached.Add target then
                    MirTerminator.blockSuccessors byId[target].Terminator
                    |> List.iter pending.Enqueue

            // A function whose edges all stay and whose blocks are all reached keeps its record,
            // so instantiation's rewritten set (instantiateWithWork) does not count it.
            if
                reached.Count = blocks.Length
                && List.forall2 (fun left right -> obj.ReferenceEquals(left, right)) blocks function'.Blocks
            then
                function'
            else
                { function' with
                    Blocks =
                        blocks
                        |> List.filter (fun block ->
                            checkWork ()
                            reached.Contains block.Id) })

    // Settling panic exits is idempotent: over settled functions the fixpoint finds the same
    // panicking set, so no edge changes and every block stays reachable.
    let private settlePanicExits checkWork fixedArrays importedFunctions functions =
        prunePanicExits checkWork (panicReachingFunctions checkWork fixedArrays importedFunctions functions) functions

    let private orderedSelections (selections: ResizeArray<MirSpecializationSelection>) =
        selections
        |> Seq.distinct
        |> Seq.sortBy (fun selection ->
            selection.SubjectTypeId,
            selection.InterfaceId,
            selection.SlotFunctionId,
            selection.ConformanceId,
            selection.BoundFunctionId)
        |> Seq.toList

    // Instantiation's interface resolution: every function is rewritten, then panic exits settle.
    let resolveInterfaceCalls checkWork builtins constantFailures (body: UncheckedMir) =
        let rewriter = interfaceRewriter checkWork builtins constantFailures body

        rewriter.RewriteAll body.Functions
        // The rewriter rebuilds every record; a function it left equal keeps its record, so
        // instantiation's rewritten set counts only the functions resolution changed.
        |> Result.map (
            List.map2
                (fun original (rewritten: MirFunction) -> if rewritten = original then original else rewritten)
                body.Functions
        )
        |> Result.map (fun functions ->
            settlePanicExits checkWork rewriter.FixedArrays body.ImportedFunctions functions,
            orderedSelections rewriter.Selections)

    // A value form that specialization still resolves: an interface slot call or method
    // address, or an opaque pack. Every other form is listed, so a new one must say.
    let private residualValueSite (value: MirValue) =
        match value.Kind with
        | MirInterfaceCall _
        | MirInterfaceMethodAddress _
        | MirOpaquePack _ -> true
        | MirTransfer _
        | MirPass _
        | MirErasedPack _
        | MirUnary _
        | MirFixedArrayRepeat _
        | MirField _
        | MirCaseTest _
        | MirCasePayload _
        | MirAwait _
        | MirCall _
        | MirAtomicOperation _
        | MirFloatOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirFixedArrayValue _
        | MirSumCase _
        | MirCallableCall _
        | MirClosedThunk _
        | MirProduct _
        | MirBinary _
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirFloatConstant _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirLoadLocal _
        | MirFunctionAddress _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> false

    // A terminator that specialization still resolves: an interface invoke.
    let private residualTerminatorSite =
        function
        | MirInterfaceInvoke _
        | MirInterfaceInvokeNoPanic _
        | MirInterfaceInvokePanic _
        | MirInterfaceInvokeFailurePanic _ -> true
        | MirReturn _
        | MirFail _
        | MirBranch _
        | MirTryResult _
        | MirInvoke _
        | MirInvokeNoPanic _
        | MirInvokePanic _
        | MirInvokeFailurePanic _
        | MirBoxCreate _
        | MirSystemBoxAllocate _
        | MirCallableInvoke _
        | MirListReserve _
        | MirSystemListReserve _
        | MirSmallListAdd _
        | MirSmallListSet _
        | MirCheckedBinary _
        | MirCheckedBinaryFailure _
        | MirCheckedRefCount _
        | MirPanic
        | MirTrap
        | MirGoto _
        | MirUnreachable -> false

    // Whether a function still holds a site that specialization resolves. The scan visits the
    // values the rewriter visits (an argument window's reserved place included) and charges one
    // unit per value node, instruction, terminator, block and function it visits.
    let internal functionHoldsResidualSite checkWork (function': MirFunction) =
        let rec holdsSite (value: MirValue) =
            checkWork ()
            residualValueSite value || (MirValue.children value |> List.exists holdsSite)

        let instructionHoldsSite instruction =
            checkWork ()

            match instruction with
            | MirReserveArgument(_, reserved) -> holdsSite reserved
            | other -> MirInstruction.values other |> List.exists holdsSite

        let terminatorHoldsSite terminator =
            checkWork ()

            residualTerminatorSite terminator
            || (MirTerminator.values terminator |> List.exists holdsSite)

        checkWork ()

        function'.Blocks
        |> List.exists (fun block ->
            checkWork ()

            List.exists instructionHoldsSite block.Instructions
            || Option.exists terminatorHoldsSite block.Terminator)

    // Specialization's interface resolution. Instantiation rewrote every function with the same
    // rewriter, and its output is a fixed point of that rewrite away from interface sites: types
    // are erased, opaque packs are gone and Never failures collapsed, while an interface slot
    // call, invoke or method address resolves differently once the phase is Instantiated
    // (keepInterfaceDispatch, Discharge addresses). So only the functions holding a site are
    // rewritten, in order; the lookup tables are built only when one exists; and panic exits
    // settle again only when a rewritten terminator changed. Otherwise settling is the identity:
    // the Instantiated body keeps every referenced import and drops only fixed arrays, and an
    // unknown extent counts as a checked index, so the panicking set cannot shrink and no Panic
    // edge is pruned.
    // The fixed point rests on three upstream facts; whoever changes one must revisit this pass:
    // - instantiateWithWork applies no transform to the resolved functions between
    //   resolveInterfaceCalls and the Instantiated record (it only filters them);
    // - erasure is idempotent because an implementer is never an opaque type: the binder rejects
    //   an opaque result whose implementer is another opaque result (SEM184);
    // - MirContracts requires a conformance whose TargetTypeId is the opaque implementer.
    let resolveResidualInterfaceSites checkWork builtins constantFailures (body: UncheckedMir) =
        let rewriter = lazy (interfaceRewriter checkWork builtins constantFailures body)

        let rec rewriteSites reversed terminatorChanged (remaining: MirFunction list) =
            match remaining with
            | [] -> Ok(List.rev reversed, terminatorChanged)
            | function' :: rest when functionHoldsResidualSite checkWork function' ->
                match rewriter.Value.Rewrite function' with
                | Error problem -> Error problem
                | Ok rewritten ->
                    let changed =
                        terminatorChanged
                        || List.exists2
                            (fun (before: MirBlock) (after: MirBlock) -> before.Terminator <> after.Terminator)
                            function'.Blocks
                            rewritten.Blocks

                    rewriteSites (rewritten :: reversed) changed rest
            | function' :: rest -> rewriteSites (function' :: reversed) terminatorChanged rest

        rewriteSites [] false body.Functions
        |> Result.map (fun (functions, terminatorChanged) ->
            if rewriter.IsValueCreated then
                let functions =
                    if terminatorChanged then
                        settlePanicExits checkWork rewriter.Value.FixedArrays body.ImportedFunctions functions
                    else
                        functions

                functions, orderedSelections rewriter.Value.Selections
            else
                functions, [])

    // Extents and scalar rows participate in the existing dependency graph so
    // pruning generic metadata cannot leave references to removed parameters.
    let private constantDependencies (body: UncheckedMir) =
        [ for argument in body.ConstantArguments do
              let pending = Stack<ScalarConstantTerm>()
              let parameters = HashSet<TypeId>()
              pending.Push argument.Term

              while pending.Count > 0 do
                  match pending.Pop().Expression with
                  | ScalarValue _ -> ()
                  | ScalarParameter parameter -> parameters.Add parameter |> ignore
                  | ScalarAssociatedConstant selection ->
                      parameters.Add selection.Subject |> ignore

                      selection.Arguments
                      |> List.iter (fun argument -> parameters.Add argument |> ignore)
                  | ScalarUnary(_, nested) -> pending.Push nested
                  | ScalarBinary(left, _, right) ->
                      pending.Push right
                      pending.Push left

              yield argument.TypeId, Seq.toList parameters
          for array in body.FixedArrays do
              yield array.TypeId, array.ElementTypeId :: ConstantExtent.dependencies array.Length ]
        |> Map.ofList

    // An argument window (MirReserveArgument, MirReleaseArgument) is a fact of the borrow
    // solve, which reads semantic generic MIR only. Instantiation replaces each marker by a
    // unit evaluation, keeping the instruction indices that source points name, so no later
    // phase sees one (MIR013 rejects it there).
    let private withoutArgumentWindows (checkWork: unit -> unit) (builtins: BuiltinTypes) (body: UncheckedMir) =
        let unit =
            MirEvaluate
                { Kind = MirUnitConstant
                  Type = builtins.Unit }

        let erase (function': MirFunction) =
            checkWork ()

            if
                function'.Blocks
                |> List.exists (fun block ->
                    block.Instructions
                    |> List.exists (MirInstruction.argumentWindow >> Option.isSome))
            then
                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.map (fun instruction ->
                                        match MirInstruction.argumentWindow instruction with
                                        | Some _ -> unit
                                        | None -> instruction) }) }
            else
                function'

        { body with
            Functions = body.Functions |> List.map erase
            FunctionTemplates =
                body.FunctionTemplates
                |> List.map (fun template ->
                    { template with
                        Function = erase template.Function }) }

    // The conformances a retained (or parameterless) conformance needs through its
    // parent and its interface's constraint prerequisites, as one bounded worklist.
    let private retainedConformanceClosure
        (checkWork: unit -> unit)
        builtins
        constantFailures
        (generic: UncheckedMir)
        (types: MirTypeDefinition list)
        (retainedConformanceIds: Set<ConformanceId>)
        =
        let rows =
            generic.Conformances
            |> List.map (fun value -> value.ConformanceId, value)
            |> Map.ofList

        let interfaces =
            generic.Interfaces
            |> List.map (fun value -> value.InterfaceId, value)
            |> Map.ofList

        let applications =
            generic.TypeApplications
            |> List.map (fun value -> value.TypeId, value)
            |> Map.ofList

        let constructors =
            generic.TypeConstructors
            |> List.map (fun value -> value.TypeId, value)
            |> Map.ofList

        let definitions = types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let arrays =
            generic.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let substitute =
            structuralTypeSubstitutionWithWork checkWork builtins constantFailures { generic with Types = types }

        let seen = HashSet<ConformanceId>()
        let pending = Queue<ConformanceId>()

        for conformance in generic.Conformances do
            if
                conformance.Parameters.IsEmpty
                || retainedConformanceIds.Contains conformance.ConformanceId
            then
                pending.Enqueue conformance.ConformanceId

        while pending.Count > 0 do
            checkWork ()
            let identity = pending.Dequeue()

            if seen.Add identity then
                let conformance = rows[identity]
                conformance.ParentConformanceId |> Option.iter pending.Enqueue
                let interface' = interfaces[conformance.InterfaceId]

                let bindings =
                    List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments
                    |> Map.ofList
                    |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                let required =
                    interface'.Constraints
                    |> List.map (fun value ->
                        { value with
                            Subject = substitute bindings value.Subject
                            Arguments = value.Arguments |> List.map (substitute bindings) })

                MirFacts.conformancePrerequisiteDependencies
                    constructors
                    applications
                    definitions
                    arrays
                    (MirFacts.conformanceIndex generic.Conformances)
                    conformance.Constraints
                    substitute
                    required
                |> Set.iter pending.Enqueue

        Set.ofSeq seen

    // The functions whose Instantiated record is not the SemanticGeneric record of the same
    // id: every materialized application (a new id) and every function a step rebuilt
    // (argument-window erasure, conformance interning, materialization, interface resolution
    // and panic-exit settling). A step that rebuilds an equal record counts as a rewrite, so
    // the set over-approximates the functions whose form or facts differ from SemanticGeneric.
    // Record identity is read only inside one instantiation, never kept as a key. Await
    // re-planning (withSemanticPlans) runs after this observation and is not counted.
    let private rewrittenFunctions (semantic: UncheckedMir) (instantiated: UncheckedMir) =
        let originals =
            semantic.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        instantiated.Functions
        |> List.choose (fun function' ->
            match Map.tryFind function'.FunctionId originals with
            | Some original when obj.ReferenceEquals(original, function') -> None
            | _ -> Some function'.FunctionId)
        |> Set.ofList

    /// The Instantiated body and the functions instantiation rewrote (rewrittenFunctions):
    /// the functions whose Instantiated verification can differ from SemanticGeneric's.
    let instantiateWithWork (checkWork: unit -> unit) builtins (semantic: UncheckedMir) =
        let generic = withoutArgumentWindows checkWork builtins semantic
        let constantFailures = ResizeArray<Diagnostic>()

        let generic, internedConformanceIds =
            internConcreteConformanceMethods checkWork builtins constantFailures generic

        let materialized =
            materializedApplicationsWithWork checkWork builtins constantFailures true generic

        // Instantiation materializes only the applications SemanticGeneric verification
        // reaches (MirVerification): the same roots, read over the body's own and
        // materialized type definitions (T3.4(c)).
        let targets =
            reachabilityTargets
                checkWork
                (generic.Types @ materialized.Types
                 |> List.map (fun definition -> definition.TypeId, definition)
                 |> Map.ofList)
                generic

        let functions, internedTypeApplications, internedStructuralTypes, context =
            materializeExtendedFunctionsWithWork
                checkWork
                builtins
                constantFailures
                true
                (ReachableApplications(lazy (reachabilityRoots targets generic), targets))
                materialized
                generic

        let generic = withMaterializedApplications materialized generic
        let types = generic.Types

        let generic =
            { generic with
                Context = context
                TypeApplications = generic.TypeApplications @ internedTypeApplications }

        let generic =
            match generic.CanonicalDisjointFunctionId with
            | Some canonicalFunctionId ->
                { generic with
                    CanonicalDisjointFunctionIds =
                        generic.CanonicalDisjointFunctionIds
                        |> Set.union (
                            generic.FunctionApplications
                            |> List.choose (fun application ->
                                if application.TemplateFunctionId = canonicalFunctionId then
                                    Some application.FunctionId
                                else
                                    None)
                            |> Set.ofList
                        ) }
            | None -> generic

        let internedTypeDefinitions =
            if internedTypeApplications |> List.exists _.Concrete then
                let materialized, _, _ =
                    materializeApplicationsWithWork
                        checkWork
                        builtins
                        constantFailures
                        true
                        { generic with
                            TypeApplications = internedTypeApplications |> List.filter _.Concrete }

                materialized
            else
                []

        let types = types @ internedTypeDefinitions @ internedStructuralTypes

        // Each materialized application carries its application's contract (P3c); the
        // export check verifies its body refines it.
        Ok functions
        |> Result.bind (fun functions ->
            let functionParameters =
                [ yield!
                      generic.FunctionTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      generic.TypeTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      generic.Conformances
                      |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId)
                  yield!
                      generic.Interfaces
                      |> List.collect (fun interface' ->
                          (interface'.Parameters |> List.map _.TypeId)
                          @ (interface'.Methods
                             |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))) ]
                |> Set.ofList

            let interfaceSlots =
                generic.Interfaces
                |> List.collect _.Methods
                |> List.map _.FunctionId
                |> Set.ofList

            let dispatchApplicationTemplates =
                (generic.Interfaces |> List.collect _.Methods |> List.map _.FunctionId)
                @ (generic.Conformances
                   |> List.collect _.MethodBindings
                   |> List.map (fun { Target = target } ->
                       generic.FunctionApplications
                       |> List.tryFind (fun application -> application.FunctionId = target)
                       |> Option.map _.TemplateFunctionId
                       |> Option.defaultValue target))
                |> Set.ofList

            let applicationsById =
                generic.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let structuralTypesById =
                types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let constantChildren = constantDependencies generic

            let functionDependencyChildren typeId =
                [ yield! Map.tryFind typeId constantChildren |> Option.defaultValue []
                  yield!
                      Map.tryFind typeId applicationsById
                      |> Option.map _.Arguments
                      |> Option.defaultValue []
                  yield!
                      Map.tryFind typeId structuralTypesById
                      |> Option.map (fun definition ->
                          let kindTypes =
                              match definition.Kind with
                              | MirTuple elements -> elements
                              | MirOpaque payload
                              | MirBox payload
                              | MirList payload
                              | MirOwnedArray payload
                              | MirShared payload
                              | MirWeak payload
                              | MirView payload
                              | MirMutView payload
                              | MirSpan payload
                              | MirMutableSpan payload
                              | MirAtomic payload
                              | MirRawPointer(_, payload) -> [ payload ]
                              | MirSmallList(payload, storage, _) -> [ payload; storage ]
                              | MirCFunctionPointer(_, parameters, result) -> result :: parameters
                              | MirCallable contract ->
                                  contract.ResultType :: (contract.FailureType |> Option.toList)
                                  @ contract.ParameterTypes
                              | _ -> []

                          kindTypes
                          @ (definition.Fields |> List.map _.Type)
                          @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type)))
                      |> Option.defaultValue [] ]

            let functionDependencySeeds =
                Set.union
                    functionParameters
                    (applicationsById
                     |> Seq.choose (fun entry ->
                         if functionParameters.Contains entry.Value.TemplateTypeId then
                             Some entry.Key
                         else
                             None)
                     |> Set.ofSeq)

            let functionDependentTypes =
                SemanticTypeGraph.typesReaching
                    (seq {
                        yield! constantChildren.Keys
                        yield! functionParameters
                        yield! applicationsById.Keys
                        yield! structuralTypesById.Keys
                    })
                    functionDependencyChildren
                    functionDependencySeeds

            let functionDependent _ typeId = functionDependentTypes.Contains typeId

            let instantiated =
                let concreteType (definition: MirTypeDefinition) =
                    let kindTypes =
                        match definition.Kind with
                        | MirOpaque payload
                        | MirBox payload
                        | MirList payload
                        | MirOwnedArray payload
                        | MirShared payload
                        | MirWeak payload
                        | MirView payload
                        | MirMutView payload
                        | MirSpan payload
                        | MirMutableSpan payload -> [ payload ]
                        | MirRawPointer(_, payload) -> [ payload ]
                        | MirCFunctionPointer(_, parameters, result) -> result :: parameters
                        | MirCallable contract ->
                            contract.ResultType :: (contract.FailureType |> Option.toList)
                            @ contract.ParameterTypes
                        | MirSmallList(payload, storage, _) -> [ payload; storage ]
                        | _ -> []

                    (kindTypes
                     @ (definition.Fields |> List.map _.Type)
                     @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type)))
                    |> List.forall (functionDependent Set.empty >> not)

                let concreteId typeId =
                    not (functionDependent Set.empty typeId)

                let rec concreteValue (value: MirValue) =
                    let many values = values |> List.forall concreteValue

                    concreteId value.Type
                    && (match value.Kind with
                        | MirCall(_, values)
                        | MirCallableCall(_, values)
                        | MirSumCase(_, _, values)
                        | MirFixedArrayValue values
                        | MirStructuredCallbackScope(_, values) -> many values
                        | MirInterfaceMethodAddress(subject, _, _, arguments) ->
                            concreteId subject && List.forall concreteId arguments
                        | MirInterfaceCall(subject, _, _, values, _) -> concreteId subject && many values
                        | MirClosedThunk(_, captures, result, failure, cleanup) ->
                            many (captures |> List.map snd)
                            && concreteId result
                            && (failure |> Option.forall concreteId)
                            && (cleanup.Actions
                                |> List.forall (function
                                    | MirClosureDeferredThunk(_, captures) ->
                                        captures |> List.forall (fun (_, _, typeId) -> concreteId typeId)
                                    | MirClosureStaticCleanup(_, typeId, _)
                                    | MirClosureIntrinsicCleanup(_, typeId, _)
                                    | MirClosureCallableCleanup(_, typeId) -> concreteId typeId))
                            && (cleanup.Reclaims |> List.forall (snd >> concreteId))
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _, _)
                        | MirAwait nested -> concreteValue nested
                        | MirBinary(left, _, right) -> many [ left; right ]
                        | MirAtomicOperation(_, _, values)
                        | MirFloatOperation(_, values)
                        | MirIntegerNamed(_, values) -> many values
                        | MirProduct(owner, fields) -> concreteId owner && many (fields |> List.map snd)
                        | MirFixedArrayRepeat(nested, _) -> concreteValue nested
                        | MirOpaquePack(implementer, nested)
                        | MirErasedPack(implementer, _, nested) -> concreteId implementer && concreteValue nested
                        | _ -> true)

                let concreteInstruction =
                    function
                    | MirDeclareLocal(_, _, typeId)
                    | MirRetireLocal(_, typeId) -> concreteId typeId
                    | MirStorageReclaim place ->
                        concreteId place.Type && (place.FieldPath |> List.forall (fst >> concreteId))
                    | MirSnapshotLocal(_, value)
                    | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                    | MirEvaluate value -> concreteValue value
                    | MirStoreField(_, path, value) -> (path |> List.forall (fst >> concreteId)) && concreteValue value
                    | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                        captures |> List.forall (fun (_, _, typeId, _) -> concreteId typeId)
                    | MirRegisterCleanup(_, MirStaticCleanup(_, ownerType, _)) -> concreteId ownerType
                    | MirRegisterCleanup(_, MirIntrinsicCleanup(_, ownerType, _)) -> concreteId ownerType
                    | MirRegisterCleanup(_, MirCallableCleanup(_, ownerType)) -> concreteId ownerType
                    | _ -> true

                let concreteTerminator =
                    let many values = values |> List.forall concreteValue

                    function
                    | None -> true
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirBranch(value, _, _)) -> concreteValue value
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _)) -> many values
                    | Some(MirInterfaceInvoke(subject, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(subject, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(subject, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(subject, _, _, values, _, _, _, _)) ->
                        concreteId subject && many values
                    | Some(MirBoxCreate(payload, box, values, _, _, _))
                    | Some(MirSystemBoxAllocate(payload, box, values, _, _, _)) ->
                        concreteId payload && concreteId box && many values
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _)) -> many [ left; right ]
                    | Some(MirSmallListSet(receiver, index, value, _, _)) -> many [ receiver; index; value ]
                    | Some(MirCheckedBinary(left, _, right, _, _, _)) -> many [ left; right ]
                    | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, _, _)) -> many [ left; right ]
                    | Some(MirCheckedRefCount(_, operand, result, _, _)) -> concreteValue operand && concreteId result
                    | Some(MirTryResult(value, _, _, _, _)) -> concreteValue value
                    | Some(MirCallableInvoke(callable, values, _, _, _)) -> concreteValue callable && many values
                    | _ -> true

                let concreteFunction (function': MirFunction) =
                    [ yield! function'.OwnerTypeId |> Option.toList
                      yield! function'.Parameters |> List.map _.Type
                      yield function'.ResultType
                      yield! function'.FailureType |> Option.toList ]
                    |> List.forall concreteId
                    && (function'.Blocks
                        |> List.forall (fun block ->
                            (block.Instructions |> List.forall concreteInstruction)
                            && concreteTerminator block.Terminator))

                let functions = (generic.Functions |> List.filter concreteFunction) @ functions
                let noCode = functions.IsEmpty

                let typeDefinitions =
                    types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let importedCleanupTargets =
                    generic.ImportedFunctions
                    |> List.choose (fun function' ->
                        if function'.IsCleanup then
                            function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                        else
                            None)
                    |> List.groupBy fst
                    |> List.map (fun (owner, targets) -> owner, (targets |> List.map snd))
                    |> Map.ofList

                let instructionTargets =
                    MirFacts.instructionFunctionTargets checkWork typeDefinitions importedCleanupTargets

                let terminatorTargets =
                    MirFacts.terminatorFunctionTargets checkWork typeDefinitions importedCleanupTargets

                let rec valueUsesNativeThread (value: MirValue) =
                    match value.Kind with
                    | MirUnary(MirRetainedCallbackFinish _, _) -> true
                    | MirStructuredCallbackScope _ -> true
                    | MirBinary(_, (MirRetainedCallbackStart _ | MirStructuredChildStart _), _) -> true
                    | _ -> MirValue.children value |> List.exists valueUsesNativeThread

                let instructionUsesNativeThread instruction =
                    MirInstruction.values instruction |> List.exists valueUsesNativeThread

                let terminatorUsesNativeThread terminator =
                    MirTerminator.blockValues terminator |> List.exists valueUsesNativeThread

                let resolvedCalls =
                    resolveInterfaceCalls
                        checkWork
                        builtins
                        constantFailures
                        { generic with
                            Types = types
                            Functions = functions }

                let selectedConformanceIds =
                    resolvedCalls
                    |> Result.toOption
                    |> Option.map (snd >> List.map _.ConformanceId >> Set.ofList)
                    |> Option.defaultValue Set.empty

                let functions =
                    resolvedCalls
                    |> Result.toOption
                    |> Option.map fst
                    |> Option.defaultValue functions

                let specializationSelections =
                    resolvedCalls |> Result.toOption |> Option.map snd |> Option.defaultValue []

                let conformanceParents =
                    generic.Conformances
                    |> List.choose (fun conformance ->
                        conformance.ParentConformanceId
                        |> Option.map (fun parent -> conformance.ConformanceId, parent))
                    |> Map.ofList

                let rec includeConformanceAncestors (selected: Set<ConformanceId>) (pending: ConformanceId list) =
                    match pending with
                    | [] -> selected
                    | conformanceId :: rest ->
                        match Map.tryFind conformanceId conformanceParents with
                        | Some parent when not (selected.Contains parent) ->
                            includeConformanceAncestors (selected.Add parent) (parent :: rest)
                        | _ -> includeConformanceAncestors selected rest

                let retainedConformanceIds =
                    includeConformanceAncestors
                        (Set.union selectedConformanceIds internedConformanceIds)
                        (Set.toList (Set.union selectedConformanceIds internedConformanceIds))

                let retainedConformanceIds =
                    if noCode then
                        retainedConformanceIds
                    else
                        retainedConformanceClosure
                            checkWork
                            builtins
                            constantFailures
                            generic
                            types
                            retainedConformanceIds

                let conformances =
                    if noCode then
                        []
                    else
                        generic.Conformances
                        |> List.filter (fun conformance ->
                            conformance.Parameters.IsEmpty
                            || retainedConformanceIds.Contains conformance.ConformanceId)

                let retainedMetadataRoots =
                    [ yield!
                          generic.FunctionApplications
                          |> List.filter (fun application ->
                              conformances
                              |> List.exists (fun conformance ->
                                  conformance.MethodBindings
                                  |> List.exists (_.Target >> (=) application.FunctionId)))
                          |> List.collect _.Arguments
                      yield!
                          conformances
                          |> List.collect (fun conformance ->
                              conformance.TargetTypeId
                              :: (conformance.InterfaceArguments
                                  @ conformance.AssociatedTypes
                                  @ (conformance.AssociatedConsts |> List.map _.Type)
                                  @ (conformance.Parameters |> List.map _.TypeId)))
                      yield!
                          generic.Interfaces
                          |> List.collect (fun interface' ->
                              interface'.SelfTypeId
                              :: ((interface'.Parameters |> List.map _.TypeId)
                                  @ (interface'.Constraints
                                     |> List.collect (fun constraint' -> constraint'.Subject :: constraint'.Arguments))
                                  @ (interface'.AssociatedTypes
                                     |> List.collect (fun (identity, defaultType) ->
                                         identity :: (defaultType |> Option.toList)))
                                  @ (interface'.AssociatedConsts
                                     |> List.collect (fun (_, typeId, value) ->
                                         typeId :: (value |> Option.map _.Type |> Option.toList)))
                                  @ (interface'.Methods
                                     |> List.collect (fun method' ->
                                         method'.ResultType
                                         :: ((method'.FailureType |> Option.toList)
                                             @ method'.ParameterTypes
                                             @ (method'.Parameters |> List.map _.TypeId)))))) ]

                let fixedArraysById =
                    generic.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

                let retainedMetadataTypes = HashSet<TypeId>()
                let pendingMetadataTypes = Queue<TypeId>(retainedMetadataRoots)

                while pendingMetadataTypes.Count > 0 do
                    let typeId = pendingMetadataTypes.Dequeue()

                    if retainedMetadataTypes.Add typeId then
                        Map.tryFind typeId constantChildren
                        |> Option.defaultValue []
                        |> List.iter pendingMetadataTypes.Enqueue

                        Map.tryFind typeId applicationsById
                        |> Option.iter (fun application ->
                            pendingMetadataTypes.Enqueue application.TemplateTypeId
                            application.Arguments |> List.iter pendingMetadataTypes.Enqueue)

                        Map.tryFind typeId structuralTypesById
                        |> Option.iter (fun definition ->
                            let kindTypes =
                                match definition.Kind with
                                | MirTuple elements -> elements
                                | MirCallable contract ->
                                    contract.ResultType :: (contract.FailureType |> Option.toList)
                                    @ contract.ParameterTypes
                                | _ -> []

                            kindTypes |> List.iter pendingMetadataTypes.Enqueue

                            definition.Fields
                            |> List.iter (fun field -> pendingMetadataTypes.Enqueue field.Type)

                            definition.Cases
                            |> List.collect _.Fields
                            |> List.iter (fun field -> pendingMetadataTypes.Enqueue field.Type))

                        Map.tryFind typeId fixedArraysById
                        |> Option.iter (fun array -> pendingMetadataTypes.Enqueue array.ElementTypeId)

                let dispositionTargets dispositions =
                    dispositions
                    |> List.collect snd
                    |> List.choose (function
                        | Discharged target
                        | Committed target -> Some target
                        | Returned
                        | Transferred _
                        | EnvironmentDischarged _
                        | Invoked _ -> None)

                let referencedFunctions =
                    [ yield!
                          functions
                          |> List.collect (fun function' ->
                              function'.Blocks
                              |> List.collect (fun block ->
                                  (block.Instructions |> List.collect instructionTargets)
                                  @ terminatorTargets block.Terminator))
                      yield! conformances |> List.collect _.MethodBindings |> List.map _.Target ]
                    |> HashSet

                // Full references above retain semantic signatures. A Thread operator's
                // target is not an executable call to its parameter-based carrier body.
                // Reuse the same observer so real calls, addresses and cleanups stay live.
                let executableFunctions =
                    [ yield!
                          functions
                          |> List.collect (
                              MirFacts.functionExecutableTargets checkWork typeDefinitions importedCleanupTargets
                          )
                      yield! conformances |> List.collect _.MethodBindings |> List.map _.Target ]
                    |> HashSet

                let semanticThreadCarrier (function': MirFunction) =
                    match function'.ConcurrencyPrimitive with
                    | Some RetainedCallbackStart
                    | Some RetainedCallbackFinish -> true
                    | _ -> false

                let functions =
                    functions
                    |> List.filter (fun function' ->
                        not (semanticThreadCarrier function')
                        || executableFunctions.Contains function'.FunctionId)

                if
                    functions
                    |> List.exists (fun function' ->
                        function'.Blocks
                        |> List.exists (fun block ->
                            List.exists instructionUsesNativeThread block.Instructions
                            || terminatorUsesNativeThread block.Terminator))
                then
                    generic.ImportedFunctions
                    |> List.choose (fun function' ->
                        function'.RuntimeLinkRole |> Option.map (fun _ -> function'.FunctionId))
                    |> List.iter (referencedFunctions.Add >> ignore)

                let pending = Queue<FunctionId>(referencedFunctions)

                functions
                |> List.collect (_.TakeFailureDispositions >> dispositionTargets)
                |> List.iter (fun target ->
                    if referencedFunctions.Add target then
                        pending.Enqueue target)

                let importedById =
                    generic.ImportedFunctions
                    |> List.map (fun function' -> function'.FunctionId, function')
                    |> Map.ofList

                while pending.Count > 0 do
                    Map.tryFind (pending.Dequeue()) importedById
                    |> Option.iter (fun function' ->
                        function'.TakeFailureDispositions
                        |> dispositionTargets
                        |> List.iter (fun target ->
                            if referencedFunctions.Add target then
                                pending.Enqueue target))

                let liveTypeIds =
                    let rec collect (value: MirValue) =
                        value.Type
                        :: (MirValue.typeOperands value @ (MirValue.children value |> List.collect collect))

                    [ yield!
                          functions
                          |> List.collect (fun function' ->
                              function'.ResultType
                              :: ((function'.FailureType |> Option.toList)
                                  @ (function'.Parameters |> List.map _.Type)))
                      yield!
                          functions
                          |> List.collect (fun function' ->
                              function'.Blocks
                              |> List.collect (fun block ->
                                  (block.Instructions |> List.collect MirInstruction.values |> List.collect collect)
                                  @ (MirTerminator.blockValues block.Terminator |> List.collect collect))) ]
                    |> Set.ofList

                // An imported type's cleanup belongs to the type: a later phase synthesizes its
                // call (a closure environment's cleanup plan, the rollback of an awaited Take
                // argument, a member's discharge), so the imported cleanup of every live type
                // and of every type it holds stays imported (A30).
                let heldTypes = HashSet<TypeId>(liveTypeIds)
                let unvisited = Queue<TypeId>(liveTypeIds)

                while unvisited.Count > 0 do
                    let typeId = unvisited.Dequeue()
                    checkWork ()

                    Map.tryFind typeId importedCleanupTargets
                    |> Option.iter (List.iter (referencedFunctions.Add >> ignore))

                    match Map.tryFind typeId typeDefinitions with
                    | Some definition ->
                        let payload =
                            match definition.Kind with
                            | MirBox payload
                            | MirList payload
                            | MirOwnedArray payload
                            | MirOpaque payload
                            | MirShared payload
                            | MirWeak payload
                            | MirSmallList(payload, _, _)
                            | MirSmallListIterator payload -> [ payload ]
                            | _ -> []

                        payload
                        @ (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                           |> List.map _.Type)
                        |> List.iter (fun held ->
                            if heldTypes.Add held then
                                unvisited.Enqueue held)
                    | None -> ()

                let existingTypeIds = types |> List.map _.TypeId |> Set.ofList

                let extraApplications =
                    generic.TypeApplications
                    |> List.filter (fun application ->
                        liveTypeIds.Contains application.TypeId
                        && not (existingTypeIds.Contains application.TypeId)
                        && application.Arguments
                           |> List.forall (fun argument -> not (functionDependent Set.empty argument)))
                    |> List.map (fun application -> { application with Concrete = true })

                let extraTypes =
                    if extraApplications.IsEmpty then
                        []
                    else
                        let materialized, _, _ =
                            materializeApplicationsWithWork
                                checkWork
                                builtins
                                constantFailures
                                true
                                { generic with
                                    TypeApplications = extraApplications }

                        materialized

                let types = types @ extraTypes
                let concreteTypes = types |> List.filter concreteType
                let concreteTypeIds = concreteTypes |> List.map _.TypeId |> Set.ofList

                let instantiatedTypes =
                    let seed =
                        types
                        |> List.filter (fun definition ->
                            concreteTypeIds.Contains definition.TypeId
                            || retainedMetadataTypes.Contains definition.TypeId
                            || liveTypeIds.Contains definition.TypeId)
                        |> List.map _.TypeId
                        |> Set.ofList

                    let typesById =
                        types
                        |> List.distinctBy _.TypeId
                        |> List.map (fun definition -> definition.TypeId, definition)
                        |> Map.ofList

                    let definitionReferences (definition: MirTypeDefinition) =
                        let kindTypes =
                            match definition.Kind with
                            | MirOpaque payload
                            | MirBox payload
                            | MirList payload
                            | MirOwnedArray payload
                            | MirShared payload
                            | MirWeak payload
                            | MirView payload
                            | MirMutView payload
                            | MirSpan payload
                            | MirMutableSpan payload
                            | MirAtomic payload
                            | MirRawPointer(_, payload) -> [ payload ]
                            | MirCFunctionPointer(_, parameters, result) -> result :: parameters
                            | MirCallable contract ->
                                contract.ResultType
                                :: ((contract.FailureType |> Option.toList) @ contract.ParameterTypes)
                            | MirSmallList(payload, storage, _) -> [ payload; storage ]
                            | MirTuple elements -> elements
                            | _ -> []

                        kindTypes
                        @ (definition.Fields |> List.map _.Type)
                        @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type))

                    let rec close (kept: Set<TypeId>) =
                        let next =
                            kept
                            |> Seq.choose (fun typeId -> Map.tryFind typeId typesById)
                            |> Seq.collect definitionReferences
                            |> Seq.filter typesById.ContainsKey
                            |> Set.ofSeq
                            |> Set.union kept

                        if next = kept then kept else close next

                    let kept = close seed

                    types
                    |> List.distinctBy _.TypeId
                    |> List.filter (fun definition -> kept.Contains definition.TypeId)

                let instantiatedTypeIds = instantiatedTypes |> List.map _.TypeId |> Set.ofList

                { generic with
                    Phase = Instantiated
                    Types = instantiatedTypes
                    ConstantArguments =
                        generic.ConstantArguments
                        |> List.filter (fun argument ->
                            not (functionDependent Set.empty argument.TypeId)
                            || retainedMetadataTypes.Contains argument.TypeId)
                    FixedArrays =
                        generic.FixedArrays
                        |> List.filter (fun array ->
                            not (functionDependent Set.empty array.TypeId)
                            || retainedMetadataTypes.Contains array.TypeId)
                    Functions = functions
                    SpecializationSelections = specializationSelections
                    ImportedFunctions =
                        generic.ImportedFunctions
                        |> List.filter (fun imported -> referencedFunctions.Contains imported.FunctionId)
                    Interfaces = if noCode then [] else generic.Interfaces
                    Conformances = conformances
                    OpaqueInterfaces = if noCode then [] else generic.OpaqueInterfaces
                    TypeApplications =
                        if noCode then
                            []
                        else
                            generic.TypeApplications
                            |> List.map (fun application ->
                                { application with
                                    Concrete = instantiatedTypeIds.Contains application.TypeId })
                            |> List.filter (fun application ->
                                application.Concrete
                                || retainedMetadataTypes.Contains application.TypeId
                                || liveTypeIds.Contains application.TypeId)
                    FunctionTemplates = []
                    // A body-free package keeps no interfaces, so an interface slot's
                    // application requested only inside a wiped template has no slot left
                    // to dispatch through and is dropped with it.
                    FunctionApplications =
                        generic.FunctionApplications
                        |> List.filter (fun application ->
                            (application.Concrete
                             && dispatchApplicationTemplates.Contains application.TemplateFunctionId
                             && not (noCode && interfaceSlots.Contains application.TemplateFunctionId))
                            || (conformances
                                |> List.exists (fun conformance ->
                                    conformance.MethodBindings
                                    |> List.exists (_.Target >> (=) application.FunctionId)))) }
                |> refreshUnsafeEvidence

            let rewritten = rewrittenFunctions semantic instantiated

            // Instantiation rewrites bodies (argument windows, materialized applications):
            // each function's await points are planned from its instantiated body.
            let instantiated =
                MirAsync.withSemanticPlans
                    (lazy (MirClosureEnvironments.types instantiated.Types instantiated.FixedArrays))
                    instantiated

            if constantFailures.Count = 0 then
                Ok(instantiated, rewritten)
            else
                Error(
                    constantFailures
                    |> Seq.map (fun problem -> $"{problem.Id} {problem.Message}")
                    |> String.concat "\n"
                ))

    // The functions whose execution was Selectable before specialization and resolved
    // Suspending: SemanticGeneric took no suspension demands for them (MirAsync.semanticPlan),
    // so their Specialized form is the first whose suspensions are checked (R21's fallback, R63).
    let private resolvedSuspending (instantiated: UncheckedMir) (specialized: MirFunction list) =
        let selectable =
            instantiated.Functions
            |> List.choose (fun function' ->
                if function'.Execution = Selectable then
                    Some function'.FunctionId
                else
                    None)
            |> Set.ofList

        specialized
        |> List.choose (fun function' ->
            if function'.Execution = Suspending && selectable.Contains function'.FunctionId then
                Some function'.FunctionId
            else
                None)
        |> Set.ofList

    /// Specializes an Instantiated body: the specialized body with the async planner's
    /// suspension conflicts, and the Selectable functions that resolved Suspending
    /// (resolvedSuspending: the scope the Specialized verifier keeps, R63).
    let prepareSpecializationWithWork (checkWork: unit -> unit) builtins (instantiated: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        resolveResidualInterfaceSites checkWork builtins constantFailures instantiated
        |> Result.bind (fun selected ->
            if constantFailures.Count = 0 then
                Ok selected
            else
                Error(
                    constantFailures
                    |> Seq.map (fun problem -> $"{problem.Id} {problem.Message}")
                    |> String.concat "\n"
                ))
        |> Result.bind (fun (functions, selections) ->
            MirAsync.prepareSpecialization
                instantiated.Types
                instantiated.FixedArrays
                instantiated.ImportedFunctions
                instantiated.Interfaces
                (Map.tryFind DischargeProtocol instantiated.AuthenticatedProtocols)
                selections
                (instantiated.CExports |> List.map fst |> Set.ofList)
                functions
            |> Result.bind (fun (types, functions, suspensionConflicts) ->
                let erasedInterfaceIds =
                    instantiated.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

                let compileTimeInterfaceTypes =
                    [ yield!
                          instantiated.Interfaces
                          |> List.filter (fun interface' -> not (erasedInterfaceIds.Contains interface'.InterfaceId))
                          |> List.collect (fun interface' ->
                              interface'.SelfTypeId
                              :: ((interface'.Parameters |> List.map _.TypeId)
                                  @ (interface'.AssociatedTypes |> List.map fst)
                                  @ (interface'.Methods
                                     |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))
                      yield!
                          instantiated.Conformances
                          |> List.filter (fun conformance ->
                              not (erasedInterfaceIds.Contains conformance.InterfaceId))
                          |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId) ]
                    |> Set.ofList

                let applicationsById =
                    instantiated.TypeApplications
                    |> List.map (fun application -> application.TypeId, application)
                    |> Map.ofList

                let structuralTypesById =
                    types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let constantChildren = constantDependencies instantiated

                let interfaceDependencyChildren typeId =
                    [ yield! Map.tryFind typeId constantChildren |> Option.defaultValue []
                      yield!
                          Map.tryFind typeId applicationsById
                          |> Option.map _.Arguments
                          |> Option.defaultValue []
                      yield!
                          Map.tryFind typeId structuralTypesById
                          |> Option.map (fun definition ->
                              let kindTypes =
                                  match definition.Kind with
                                  | MirTuple elements -> elements
                                  | MirOpaque payload
                                  | MirBox payload
                                  | MirList payload
                                  | MirOwnedArray payload
                                  | MirShared payload
                                  | MirWeak payload
                                  | MirView payload
                                  | MirMutView payload
                                  | MirSpan payload
                                  | MirMutableSpan payload
                                  | MirAtomic payload
                                  | MirRawPointer(_, payload) -> [ payload ]
                                  | MirSmallList(payload, storage, _) -> [ payload; storage ]
                                  | MirCFunctionPointer(_, parameters, result) -> result :: parameters
                                  | MirCallable contract ->
                                      contract.ResultType :: (contract.FailureType |> Option.toList)
                                      @ contract.ParameterTypes
                                  | _ -> []

                              kindTypes
                              @ (definition.Fields |> List.map _.Type)
                              @ (definition.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.Type)))
                          |> Option.defaultValue [] ]

                let interfaceDependencySeeds =
                    Set.union
                        compileTimeInterfaceTypes
                        (applicationsById
                         |> Seq.choose (fun entry ->
                             if compileTimeInterfaceTypes.Contains entry.Value.TemplateTypeId then
                                 Some entry.Key
                             else
                                 None)
                         |> Set.ofSeq)

                let interfaceDependentTypes =
                    SemanticTypeGraph.typesReachingWithWork
                        checkWork
                        (seq {
                            yield! constantChildren.Keys
                            yield! compileTimeInterfaceTypes
                            yield! applicationsById.Keys
                            yield! structuralTypesById.Keys
                        })
                        interfaceDependencyChildren
                        interfaceDependencySeeds

                let interfaceDependent _ typeId = interfaceDependentTypes.Contains typeId

                let specialized =
                    { instantiated with
                        Phase = Specialized
                        Types =
                            types
                            |> List.filter (fun definition -> not (interfaceDependent Set.empty definition.TypeId))
                        TypeConstructors = []
                        TypeApplications =
                            instantiated.TypeApplications
                            |> List.filter (fun application -> not (interfaceDependent Set.empty application.TypeId))
                        ConstantArguments =
                            instantiated.ConstantArguments
                            |> List.filter (fun argument -> not (interfaceDependent Set.empty argument.TypeId))
                        FixedArrays =
                            instantiated.FixedArrays
                            |> List.filter (fun array -> not (interfaceDependent Set.empty array.TypeId))
                        Interfaces =
                            instantiated.Interfaces
                            |> List.filter (fun interface' -> erasedInterfaceIds.Contains interface'.InterfaceId)
                        Conformances =
                            instantiated.Conformances
                            |> List.filter (fun conformance -> erasedInterfaceIds.Contains conformance.InterfaceId)
                        SpecializationSelections =
                            (instantiated.SpecializationSelections @ selections) |> List.distinct
                        OpaqueInterfaces = []
                        FunctionApplications = []
                        Functions = functions }

                Ok((specialized, suspensionConflicts), resolvedSuspending instantiated functions)))

    // Cancellation reclaims final owners after semantic cleanup. Availability is
    // already ownership-filtered by addReclaims; field-qualified pre-invocation
    // rollback remains distinct from a borrowed slot's final backing.
    let private cancellationStorageReclaims
        (storageTypes: Set<TypeId>)
        (localTypes: Map<LocalId, TypeId>)
        order
        (takenPlaces: MirTerminator option -> MirRollbackPlace list)
        kind
        terminator
        (available: Set<LocalId>)
        actions
        =
        // Semantic owner cleanup consumes the elements, but storage ownership
        // remains live until its backing is reclaimed. Keep that second phase
        // explicit in the cancellation plan instead of relying on a later
        // closure or function-level cleanup that may never run.
        let semanticReclaims =
            actions
            |> List.choose (function
                | MirStaticCleanup(local, typeId, _)
                | MirIntrinsicCleanup(local, typeId, _) when storageTypes.Contains typeId ->
                    Some
                        { Root = local
                          FieldPath = []
                          Type = typeId }
                | MirStaticPlaceCleanup(place, _)
                | MirIntrinsicPlaceCleanup(place, _) when storageTypes.Contains place.Type -> Some place
                | _ -> None)
            |> Set.ofList

        let reclaimOrder =
            match kind with
            | AwaitCancellation ->
                let operands = takenPlaces terminator |> List.rev
                let operandRoots = operands |> List.map _.Root |> Set.ofList

                operands
                @ (order
                   |> List.rev
                   |> List.filter (operandRoots.Contains >> not)
                   |> List.map (fun local ->
                       { Root = local
                         FieldPath = []
                         Type = localTypes[local] }))
            | InvokeCancellation ->
                order
                |> List.rev
                |> List.map (fun local ->
                    { Root = local
                      FieldPath = []
                      Type = localTypes[local] })

        let reclaims =
            reclaimOrder
            |> List.choose (fun place ->
                if
                    storageTypes.Contains place.Type
                    && (not place.FieldPath.IsEmpty
                        || available.Contains place.Root
                        || semanticReclaims.Contains place)
                then
                    Some place
                else
                    None)

        reclaims

    let private borrowedReclaimLocals builtins (definitions, fixedArrays) exactCleanupOwners copyBound function' =
        let retirementFacts: MirRetirementFacts =
            { Builtins = builtins
              Definitions = definitions
              FixedArrays = fixedArrays
              ExactCleanupOwners = exactCleanupOwners
              CopyBound = copyBound }

        MirCleanupVerification.borrowedLocalsForRetirement
            Primitive
            Set.empty
            (copyQueries builtins definitions fixedArrays copyBound).Bound
            retirementFacts
            function'

    // Reclaim liveness: a local is live after an instruction when a later instruction or
    // terminator reads it before declaring it again. Each instruction's and terminator's read
    // set is built once (one charge per value node) and each block folds them into a gen/kill
    // transfer, live-in = gen ∪ (live-out − kill), equal to folding the block's reads backward
    // from live-out. The fixpoint visits every block once in reverse order and again only when a
    // successor's live-in changed (one charge per block visit). The transfer is monotone and
    // every live-in starts empty, so any such fair iteration reaches the one least fixpoint that
    // re-folding every block round after round reached. One backward sweep per block then
    // records the live set after every scope end.
    let private scopeEndLiveness checkWork (function': MirFunction) =
        let rec reads (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirLoadLocal local -> Set.singleton local
            | _ -> MirValue.children value |> List.map reads |> Set.unionMany

        let readBefore live (declared: LocalId option, read: Set<LocalId>) =
            let live =
                match declared with
                | Some local -> Set.remove local live
                | None -> live

            Set.union read live

        let summaries =
            function'.Blocks
            |> List.map (fun block ->
                let instructions = Array.ofList block.Instructions

                let instructionReads =
                    instructions
                    |> Array.map (fun instruction ->
                        MirInstruction.declaration instruction
                        |> Option.map (fun (local, _, _) -> local),
                        MirInstruction.values instruction |> List.map reads |> Set.unionMany)

                let terminatorReads =
                    MirTerminator.blockValues block.Terminator |> List.map reads |> Set.unionMany

                let gen =
                    Array.foldBack (fun read live -> readBefore live read) instructionReads terminatorReads

                let kill = instructionReads |> Array.choose fst |> Set.ofArray
                block, instructions, instructionReads, terminatorReads, gen, kill)

        let liveIn = Dictionary<BlockId, Set<LocalId>>()

        let liveOut (block: MirBlock) =
            MirTerminator.blockSuccessors block.Terminator
            |> List.choose (fun target ->
                match liveIn.TryGetValue target with
                | true, live -> Some live
                | _ -> None)
            |> Set.unionMany

        let predecessors = Dictionary<BlockId, ResizeArray<int>>()

        let summaries = Array.ofList summaries

        summaries
        |> Array.iteri (fun index (block, _, _, _, _, _) ->
            for target in MirTerminator.blockSuccessors block.Terminator do
                match predecessors.TryGetValue target with
                | true, sources -> sources.Add index
                | _ -> predecessors[target] <- ResizeArray [ index ])

        // Every block is visited once in reverse order; a block is visited again only when the
        // live-in of a successor changed after its last visit.
        let pending = Queue<int>([ summaries.Length - 1 .. -1 .. 0 ])
        let queued = HashSet<int>(pending)

        while pending.Count > 0 do
            let index = pending.Dequeue()
            queued.Remove index |> ignore
            let block, _, _, _, gen, kill = summaries[index]
            checkWork ()
            let live = Set.union gen (Set.difference (liveOut block) kill)

            match liveIn.TryGetValue block.Id with
            | true, known when known = live -> ()
            | _ ->
                liveIn[block.Id] <- live

                match predecessors.TryGetValue block.Id with
                | true, sources ->
                    for source in sources do
                        if queued.Add source then
                            pending.Enqueue source
                | _ -> ()

        let liveAfter = Dictionary<BlockId * int, Set<LocalId>>()

        for block, instructions, instructionReads, terminatorReads, _, _ in summaries do
            let mutable live = Set.union (liveOut block) terminatorReads

            for index in instructions.Length - 1 .. -1 .. 0 do
                if (MirInstruction.storageEnd instructions[index]).IsSome then
                    liveAfter[(block.Id, index)] <- live

                live <- readBefore live instructionReads[index]

        liveAfter

    let primitiveWithWork (checkWork: unit -> unit) builtins (body: UncheckedMir) =
        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        // The shared storage-owner reaching set (MirStorageOwners): reclaims at every
        // controlled exit, overwrite and discard follow it.
        let storageOwnerTypes =
            MirStorageOwners.reachingWithWork checkWork body.Types body.FixedArrays

        // A MustDrop value's only admitted field store is the empty-case update
        // (MirFlowVerification, R2-5): its old value is a fieldless case that owns
        // nothing, and a reclaim cannot discharge a MustDrop payload, so none precedes it.
        let requiresCleanup =
            MirFacts.cleanupQuery
                builtins
                { Definitions = definitions
                  TypeApplications = Map.empty
                  ApplicationTemplates = Map.empty
                  ConstructorTemplates = Map.empty
                  Templates = Map.empty
                  FixedArrays = fixedArrays }

        let cleanupTargets =
            [ yield!
                  body.Functions
                  |> List.choose (fun function' ->
                      if function'.IsCleanup then
                          function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                      else
                          None)
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      if function'.IsCleanup then
                          function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                      else
                          None) ]
            |> Map.ofList

        let takeCallableTypes =
            body.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirCallable contract when contract.Invocation = Take -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let retirements available (value: MirValue) =
            let rec visit available (value: MirValue) =
                checkWork ()

                match value.Kind with
                | MirTransfer(true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                    Set.remove local available
                | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                    Set.remove local available
                // Preserve the callable's argument-before-receiver work order.
                | MirCallableCall(callable, values) -> visit (List.fold visit available values) callable
                | _ -> MirValue.children value |> List.fold visit available

            visit available value

        let retireArguments available arguments =
            arguments |> List.fold retirements available

        let rec containsAwait (value: MirValue) =
            checkWork ()

            match value.Kind with
            | MirAwait _ -> true
            | _ -> MirValue.children value |> List.exists containsAwait

        let rec transferredPlace (value: MirValue) : MirRollbackPlace option =
            checkWork ()

            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      FieldPath = []
                      Type = value.Type }
            | MirField(receiver, field) ->
                transferredPlace receiver
                |> Option.map (fun place ->
                    { place with
                        FieldPath = place.FieldPath @ [ receiver.Type, field ]
                        Type = value.Type })
            | MirTransfer(true, _, transferred) -> transferredPlace transferred
            // A Take invocation passes its callee as a retiring Take pass, as it passes a
            // `take` argument, so a taken callee transfers the place it was passed from
            // (ERA1 A35).
            | MirPass(_, Take, true, _, passed) -> transferredPlace passed
            | _ -> None

        let wholeTransferredLocal value =
            transferredPlace value
            |> Option.bind (fun place -> if place.FieldPath.IsEmpty then Some place.Root else None)

        let invokeOperands =
            function
            | Some(MirInvoke(_, arguments, _, _))
            | Some(MirInvokeNoPanic(_, arguments, _))
            | Some(MirInvokePanic(_, arguments, _, _))
            | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) -> None, arguments
            | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> Some callable, arguments
            | _ -> None, []

        let takenPlaces terminator =
            let callable, arguments = invokeOperands terminator

            [ yield!
                  callable
                  |> Option.bind (fun value ->
                      if takeCallableTypes.Contains value.Type then
                          transferredPlace value
                      else
                          None)
                  |> Option.toList
              yield!
                  arguments
                  |> List.choose (fun argument ->
                      match argument.Kind with
                      | MirPass(_, Take, true, _, passed) -> transferredPlace passed
                      | _ -> None) ]

        let inlineClosureTakenLocals terminator =
            let callable, arguments = invokeOperands terminator

            let rec captures (value: MirValue) =
                match value.Kind with
                | MirClosedThunk(_, captures, _, _, _) ->
                    captures
                    |> List.choose (fun (_, capture) ->
                        match capture.Kind with
                        | MirPass(_, Take, true, _, passed) -> wholeTransferredLocal passed
                        | _ -> None)
                // A taken callee is a retiring Take pass of its closure (ERA1 A35).
                | MirPass(_, Take, true, _, passed) -> captures passed
                | _ -> []

            (callable |> Option.toList |> List.collect captures)
            @ (arguments
               |> List.collect (fun argument ->
                   match argument.Kind with
                   | MirPass(_, Take, true, _, passed) -> captures passed
                   | _ -> []))

        let expandDefers (function': MirFunction) =
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let localTypes =
                [ yield!
                      function'.Parameters
                      |> List.map (fun parameter -> parameter.LocalId, parameter.Type)
                  yield!
                      function'.Blocks
                      |> List.collect _.Instructions
                      |> List.choose (function
                          | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                          | _ -> None) ]
                |> Map.ofList

            let linkedInvokeBlocks =
                function'.Blocks
                |> List.collect (fun block ->
                    [ yield!
                          block.Instructions
                          |> List.collect (function
                              | MirSnapshotLocal(_, value)
                              | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                              | MirStoreField(_, _, value)
                              | MirEvaluate value -> [ value ]
                              | _ -> [])
                      yield! block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [] ])
                |> List.choose MirAsync.invokeBlock
                |> Set.ofList

            let incoming = Dictionary<BlockId, (CleanupId * MirCleanupAction) list>()
            let rewritten = Dictionary<BlockId, MirBlock>()
            let queue = Queue<BlockId>()
            let mutable problem = None

            let merge target stack =
                match incoming.TryGetValue target with
                | true, known when known <> stack -> problem <- Some "MIR049 defer stack mismatch"
                | true, _ -> ()
                | _ ->
                    incoming[target] <- stack
                    queue.Enqueue target

            let disarm stack cleanupId =
                if stack |> List.exists (fun (id, _) -> id = cleanupId) then
                    stack |> List.filter (fun (id, _) -> id <> cleanupId)
                else
                    problem <- Some "MIR052 invalid cleanup disarm"
                    stack

            let cancellationOrigins stack =
                let rec collect pending origins =
                    checkWork ()

                    match pending with
                    | [] -> List.rev origins
                    | (cleanupId, MirDeferredThunk(target, captures)) :: rest ->
                        let captured =
                            captures |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

                        let rest = rest |> List.filter (fun (cleanup, _) -> not (captured.Contains cleanup))

                        let action =
                            MirDeferredThunk(
                                target,
                                captures |> List.map (fun (local, mode, typeId, _) -> local, mode, typeId, None)
                            )

                        collect rest ((MirRegisteredCleanup cleanupId, action) :: origins)
                    | (cleanupId, action) :: rest -> collect rest ((MirRegisteredCleanup cleanupId, action) :: origins)

                collect stack []

            let actionOwners =
                function
                | MirDeferredThunk(_, captures) ->
                    captures
                    |> List.choose (fun (local, mode, typeId, _) -> if mode = Take then Some(local, typeId) else None)
                | MirStaticCleanup(local, typeId, _)
                | MirIntrinsicCleanup(local, typeId, _)
                | MirCallableCleanup(local, typeId) -> [ local, typeId ]
                | MirStaticPlaceCleanup(place, _)
                | MirIntrinsicPlaceCleanup(place, _)
                | MirCallablePlaceCleanup place -> [ place.Root, place.Type ]

            let requiresRollback typeId =
                cleanupTargets.ContainsKey typeId
                || takeCallableTypes.Contains typeId
                || storageOwnerTypes.Contains typeId

            let canonicalRollbackOrigins stack terminator =
                let temporaryOwners = inlineClosureTakenLocals terminator
                let registered = cancellationOrigins stack

                let covered = registered |> List.collect (snd >> actionOwners) |> Set.ofList

                let callable, arguments = invokeOperands terminator

                let candidate description typeId (value: MirValue) =
                    match transferredPlace value with
                    | Some place when place.Type = typeId -> Some place
                    | None ->
                        match value.Kind with
                        | MirClosedThunk _ -> None
                        | _ when requiresRollback typeId ->
                            problem <- Some $"MIR052 {description} has no canonical rollback place"
                            None
                        | _ -> None
                    | Some _ ->
                        problem <- Some $"MIR052 {description} has a mistyped rollback place"
                        None

                let candidates =
                    [ yield!
                          temporaryOwners
                          |> List.choose (fun local ->
                              Map.tryFind local localTypes
                              |> Option.map (fun typeId ->
                                  { Root = local
                                    FieldPath = []
                                    Type = typeId }))
                      yield!
                          callable
                          |> Option.bind (fun value ->
                              if takeCallableTypes.Contains value.Type then
                                  candidate "taken callable" value.Type value
                              else
                                  None)
                          |> Option.toList
                      yield!
                          arguments
                          |> List.choose (fun argument ->
                              match argument.Kind with
                              | MirPass(_, Take, true, _, passed) ->
                                  candidate "taken invoke argument" argument.Type passed
                              | MirPass(_, Take, false, _, _) when requiresRollback argument.Type ->
                                  problem <- Some "MIR052 rollback-bearing take argument does not retire its owner"

                                  None
                              | _ -> None) ]

                if candidates.Length <> (candidates |> Set.ofList |> Set.count) then
                    problem <- Some "MIR052 duplicate rollback ownership origin"

                let canonical =
                    candidates
                    |> List.rev
                    |> List.choose (fun place ->
                        if not (place.FieldPath.IsEmpty && covered.Contains(place.Root, place.Type)) then
                            match Map.tryFind place.Type cleanupTargets with
                            | Some target ->
                                if place.FieldPath.IsEmpty then
                                    Some(
                                        MirCanonicalLocalCleanup(place.Root, place.Type),
                                        MirStaticCleanup(place.Root, place.Type, target)
                                    )
                                else
                                    Some(MirCanonicalPlaceCleanup place, MirStaticPlaceCleanup(place, target))
                            | None when takeCallableTypes.Contains place.Type ->
                                if place.FieldPath.IsEmpty then
                                    Some(
                                        MirCanonicalLocalCleanup(place.Root, place.Type),
                                        MirCallableCleanup(place.Root, place.Type)
                                    )
                                else
                                    Some(MirCanonicalPlaceCleanup place, MirCallablePlaceCleanup place)
                            | _ -> None
                        else
                            None)

                canonical @ registered

            let rec rewriteValue preserveTransfers stack (value: MirValue) =
                checkWork ()

                // An aggregate element's transfer is its own move, which no enclosing
                // passing form records: it stays visible so storage reclaim retires the
                // moved owner exactly once (the aggregate reclaims it field by field).
                let rewriteElements stack (values: MirValue list) =
                    values
                    |> List.fold
                        (fun (stack, values) value ->
                            let stack, value = rewriteValue true stack value
                            stack, value :: values)
                        (stack, [])
                    |> fun (stack, values) -> stack, List.rev values

                let rewriteArguments stack (arguments: MirValue list) =
                    arguments
                    |> List.fold
                        (fun (stack, values) (argument: MirValue) ->
                            match argument.Kind with
                            | MirPass(index, mode, retires, cleanup, passed) ->
                                let nestedCleanup =
                                    match passed.Kind with
                                    | MirTransfer(true, nested, _) -> nested
                                    | _ -> None

                                let stack, passed = rewriteValue false stack passed

                                let stack =
                                    cleanup
                                    |> Option.filter (fun cleanupId -> nestedCleanup <> Some cleanupId)
                                    |> Option.map (disarm stack)
                                    |> Option.defaultValue stack

                                stack,
                                { argument with
                                    Kind = MirPass(index, mode, retires, None, passed) }
                                :: values
                            | _ ->
                                problem <- Some "MIR019 defer-expansion call argument has no passing form"
                                stack, argument :: values)
                        (stack, [])
                    |> fun (stack, values) -> stack, List.rev values

                match value.Kind with
                | MirCall(target, arguments) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    { value with
                        Kind = MirCall(target, arguments) }
                | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    { value with
                        Kind = MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) }
                | MirCallableCall(callable, arguments) ->
                    let stack, callable = rewriteArguments stack [ callable ]
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    { value with
                        Kind = MirCallableCall(callable.Head, arguments) }
                | MirTransfer(retires, cleanup, nested) ->
                    let stack, nested = rewriteValue preserveTransfers stack nested
                    let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

                    if preserveTransfers then
                        stack,
                        { value with
                            Kind = MirTransfer(retires, None, nested) }
                    else
                        stack, nested
                | MirPass(index, mode, retires, cleanup, nested) ->
                    let nestedCleanup =
                        match nested.Kind with
                        | MirTransfer(true, nested, _) -> nested
                        | _ -> None

                    let stack, nested = rewriteValue preserveTransfers stack nested


                    let stack =
                        cleanup
                        |> Option.filter (fun cleanupId -> nestedCleanup <> Some cleanupId)
                        |> Option.map (disarm stack)
                        |> Option.defaultValue stack

                    stack,
                    { value with
                        Kind = MirPass(index, mode, retires, None, nested) }
                | MirAwait nested ->
                    let stack, nested = rewriteValue preserveTransfers stack nested
                    stack, { value with Kind = MirAwait nested }
                | MirUnary((MirListIntoIter | MirSmallListIntoIter | MirBoxIntoInner | MirFailureSetCast | MirSharedRelease | MirWeakRelease as operation),
                           nested) ->
                    let stack, nested = rewriteValue true stack nested

                    stack,
                    { value with
                        Kind = MirUnary(operation, nested) }
                | MirUnary(operation, nested) ->
                    let stack, nested = rewriteValue preserveTransfers stack nested

                    stack,
                    { value with
                        Kind = MirUnary(operation, nested) }
                | MirField(nested, field) ->
                    let stack, nested = rewriteValue preserveTransfers stack nested

                    stack,
                    { value with
                        Kind = MirField(nested, field) }
                | MirCaseTest(nested, caseId) ->
                    let stack, nested = rewriteValue preserveTransfers stack nested

                    stack,
                    { value with
                        Kind = MirCaseTest(nested, caseId) }
                | MirCasePayload(nested, caseId, fieldId, consuming) ->
                    let stack, nested = rewriteValue preserveTransfers stack nested

                    stack,
                    { value with
                        Kind = MirCasePayload(nested, caseId, fieldId, consuming) }
                | MirSumCase(typeId, caseId, values) ->
                    let stack, values = rewriteElements stack values

                    stack,
                    { value with
                        Kind = MirSumCase(typeId, caseId, values) }
                | MirClosedThunk(target, captures, resultType, failureType, _) ->
                    let capturedFieldEntries =
                        captures
                        |> List.choose (fun (field, capture) ->
                            match capture.Kind with
                            | MirPass(_, _, _, _, passed) ->
                                match transferredPlace passed with
                                | Some place when place.Type = capture.Type -> Some(place, (field, capture.Type))
                                | None when requiresRollback capture.Type ->
                                    problem <- Some "MIR053 closure capture has no canonical rollback place"
                                    None
                                | Some _ ->
                                    problem <- Some "MIR053 closure capture has a mistyped rollback place"
                                    None
                                | None -> None
                            | _ ->
                                problem <- Some "MIR053 closure capture has no stable local"
                                None)

                    let takenCapturedLocals =
                        captures
                        |> List.choose (fun (_, capture) ->
                            match capture.Kind with
                            | MirPass(_, Take, true, _, passed) -> transferredPlace passed
                            | _ -> None)

                    if takenCapturedLocals.Length <> (takenCapturedLocals |> Set.ofList |> Set.count) then
                        problem <- Some "MIR053 closure captures the same ownership origin more than once"

                    let capturedFields = capturedFieldEntries |> Map.ofList

                    let rec cleanupIds (value: MirValue) =
                        checkWork ()

                        match value.Kind with
                        | MirTransfer(_, cleanup, nested)
                        | MirPass(_, _, _, cleanup, nested) -> (cleanup |> Option.toList) @ cleanupIds nested
                        | _ -> []

                    let selectedCleanupIds =
                        captures
                        |> List.collect (fun (_, capture) ->
                            match capture.Kind with
                            | MirPass(_, Take, true, _, _) -> cleanupIds capture
                            | _ -> [])
                        |> Set.ofList

                    let captureOrder =
                        captures |> List.mapi (fun index (field, _) -> field, index) |> Map.ofList

                    let fieldFor local typeId =
                        let place =
                            { Root = local
                              FieldPath = []
                              Type = typeId }

                        match Map.tryFind place capturedFields with
                        | Some(field, capturedType) when capturedType = typeId -> Some field
                        | _ ->
                            problem <- Some "MIR053 closure cleanup references an uncaptured or mistyped local"
                            None

                    let convertAction (action: MirCleanupAction) : MirClosureCleanupAction option =
                        match action with
                        | MirDeferredThunk(target, captured) ->
                            captured
                            |> List.fold
                                (fun state (local, mode, typeId, _) ->
                                    match state, fieldFor local typeId with
                                    | Some fields, Some field -> Some((field, mode, typeId) :: fields)
                                    | _ -> None)
                                (Some [])
                            |> Option.map List.rev
                            |> Option.map (fun captured -> MirClosureDeferredThunk(target, captured))
                        | MirStaticCleanup(local, typeId, target) ->
                            fieldFor local typeId
                            |> Option.map (fun field -> MirClosureStaticCleanup(field, typeId, target))
                        | MirIntrinsicCleanup(local, typeId, operation) ->
                            fieldFor local typeId
                            |> Option.map (fun field -> MirClosureIntrinsicCleanup(field, typeId, operation))
                        | MirCallableCleanup(local, typeId) ->
                            fieldFor local typeId
                            |> Option.map (fun field -> MirClosureCallableCleanup(field, typeId))
                        | MirStaticPlaceCleanup _
                        | MirIntrinsicPlaceCleanup _
                        | MirCallablePlaceCleanup _ ->
                            problem <- Some "MIR053 registered cleanup has a field-qualified owner"
                            None

                    let rec collectCleanupOrigins pending origins =
                        checkWork ()

                        match pending with
                        | [] -> List.rev origins
                        | (cleanupId, (MirDeferredThunk(_, captured) as action)) :: rest when
                            selectedCleanupIds.Contains cleanupId
                            ->
                            let nested =
                                captured |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

                            let rest = rest |> List.filter (fun (id, _) -> not (nested.Contains id))

                            collectCleanupOrigins
                                rest
                                ((convertAction action
                                  |> Option.map (fun converted -> MirRegisteredCleanup cleanupId, converted)
                                  |> Option.toList)
                                 @ origins)
                        | (cleanupId, action) :: rest when selectedCleanupIds.Contains cleanupId ->
                            collectCleanupOrigins
                                rest
                                ((convertAction action
                                  |> Option.map (fun converted -> MirRegisteredCleanup cleanupId, converted)
                                  |> Option.toList)
                                 @ origins)
                        | _ :: rest -> collectCleanupOrigins rest origins

                    let registeredOrigins =
                        collectCleanupOrigins stack []
                        |> List.choose (fun (origin, action) ->
                            let fields =
                                match action with
                                | MirClosureDeferredThunk(_, captures) ->
                                    captures |> List.map (fun (field, _, _) -> field)
                                | MirClosureStaticCleanup(field, _, _)
                                | MirClosureIntrinsicCleanup(field, _, _)
                                | MirClosureCallableCleanup(field, _) -> [ field ]

                            fields
                            |> List.choose (fun field -> Map.tryFind field captureOrder)
                            |> List.sortDescending
                            |> List.tryHead
                            |> Option.map (fun order -> order, origin, action))

                    let canonicalOrigins =
                        captures
                        |> List.mapi (fun order (field, capture) -> order, field, capture)
                        |> List.choose (fun (order, field, capture) ->
                            match capture.Kind with
                            | MirPass(_, Take, true, None, passed) ->
                                match transferredPlace passed, Map.tryFind capture.Type cleanupTargets with
                                | Some _, Some target ->
                                    Some(
                                        order,
                                        MirCanonicalFieldCleanup(field, capture.Type),
                                        MirClosureStaticCleanup(field, capture.Type, target)
                                    )
                                // A `must_drop` callable capture is disposed of by its cleanup
                                // word as an action; an unmarked one is a storage owner, which
                                // the plan's Reclaims reclaim (CE1).
                                | Some _, None when
                                    takeCallableTypes.Contains capture.Type
                                    && not (storageOwnerTypes.Contains capture.Type)
                                    ->
                                    Some(
                                        order,
                                        MirCanonicalFieldCleanup(field, capture.Type),
                                        MirClosureCallableCleanup(field, capture.Type)
                                    )
                                | None, _ when requiresRollback capture.Type ->
                                    problem <- Some "MIR053 taken closure capture has no canonical rollback place"
                                    None
                                | _ -> None
                            | _ -> None)

                    let origins =
                        canonicalOrigins @ registeredOrigins
                        |> List.sortByDescending (fun (order, _, _) -> order)
                        |> List.map (fun (_, origin, action) -> origin, action)

                    let actions = origins |> List.map snd

                    let dischargedFields =
                        actions
                        |> List.collect (function
                            | MirClosureDeferredThunk(_, captures) ->
                                captures
                                |> List.choose (fun (field, mode, _) -> if mode = Take then Some field else None)
                            | MirClosureStaticCleanup(field, _, _)
                            | MirClosureIntrinsicCleanup(field, _, _)
                            | MirClosureCallableCleanup(field, _) -> [ field ])
                        |> Set.ofList

                    let cleanup: MirClosureCleanupPlan =
                        { Origins = origins
                          Actions = actions
                          Reclaims =
                            captures
                            |> List.rev
                            |> List.choose (fun (field, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, passed) when
                                    storageOwnerTypes.Contains capture.Type && not (dischargedFields.Contains field)
                                    ->
                                    transferredPlace passed |> Option.map (fun _ -> field, capture.Type)
                                | _ -> None) }

                    let stack, captures =
                        captures
                        |> List.fold
                            (fun (stack, captures) (field, capture) ->
                                let stack, capture = rewriteValue true stack capture
                                stack, (field, capture) :: captures)
                            (stack, [])

                    stack,
                    { value with
                        Kind = MirClosedThunk(target, List.rev captures, resultType, failureType, cleanup) }
                | MirBinary(left, MirFixedArrayIntoIter, right) ->
                    let stack, left = rewriteValue true stack left
                    let stack, right = rewriteValue false stack right

                    stack,
                    { value with
                        Kind = MirBinary(left, MirFixedArrayIntoIter, right) }
                | MirBinary(left, operation, right) ->
                    let stack, left = rewriteValue preserveTransfers stack left
                    let stack, right = rewriteValue preserveTransfers stack right

                    stack,
                    { value with
                        Kind = MirBinary(left, operation, right) }
                | MirProduct(typeId, fields) ->
                    let stack, fields =
                        fields
                        |> List.fold
                            (fun (stack, fields) (field, value) ->
                                let stack, value = rewriteValue true stack value
                                stack, (field, value) :: fields)
                            (stack, [])

                    stack,
                    { value with
                        Kind = MirProduct(typeId, List.rev fields) }
                | MirFixedArrayValue values ->
                    let stack, values = rewriteElements stack values

                    stack,
                    { value with
                        Kind = MirFixedArrayValue values }
                | MirFixedArrayRepeat(item, length) ->
                    let stack, item = rewriteValue true stack item

                    stack,
                    { value with
                        Kind = MirFixedArrayRepeat(item, length) }
                | _ -> stack, value

            let rewriteArguments stack arguments =
                rewriteValue
                    false
                    stack
                    { Kind = MirCall(function'.FunctionId, arguments)
                      Type = builtins.Unit }
                |> fun (stack, value) ->
                    match value.Kind with
                    | MirCall(_, arguments) -> stack, arguments
                    | _ -> stack, arguments

            let rewriteStorageArguments stack _boxType (arguments: MirValue list) =
                match arguments with
                | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                    let stack, arguments = rewriteArguments stack [ count; allocator; discharge ]
                    let stack, initialize = rewriteValue false stack initialize
                    stack, arguments @ [ initialize ]
                | _ -> rewriteArguments stack arguments

            let rewriteTerminator stack =
                function
                | Some(MirReturn value) ->
                    let stack, value = rewriteValue true stack value
                    stack, Some(MirReturn value)
                | Some(MirFail value) ->
                    let stack, value = rewriteValue true stack value
                    stack, Some(MirFail value)
                | Some(MirInvoke(target, arguments, success, failure)) ->
                    let stack, arguments = rewriteArguments stack arguments
                    stack, Some(MirInvoke(target, arguments, success, failure))
                | Some(MirInvokeNoPanic(target, arguments, success)) ->
                    let stack, arguments = rewriteArguments stack arguments
                    stack, Some(MirInvokeNoPanic(target, arguments, success))
                | Some(MirInvokePanic(target, arguments, success, panic)) ->
                    let stack, arguments = rewriteArguments stack arguments
                    stack, Some(MirInvokePanic(target, arguments, success, panic))
                | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) ->
                    let stack, arguments = rewriteArguments stack arguments
                    stack, Some(MirInvokeFailurePanic(target, arguments, success, failure, panic))
                | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
                    let stack, callable = rewriteValue false stack callable
                    let stack, arguments = rewriteArguments stack arguments
                    stack, Some(MirCallableInvoke(callable, arguments, success, failure, panic))
                | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure, interfaceArguments)) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    Some(
                        MirInterfaceInvoke(
                            subject,
                            interfaceId,
                            target,
                            arguments,
                            success,
                            failure,
                            interfaceArguments
                        )
                    )
                | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, success, interfaceArguments)) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    Some(
                        MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, success, interfaceArguments)
                    )
                | Some(MirInterfaceInvokePanic(subject,
                                               interfaceId,
                                               target,
                                               arguments,
                                               success,
                                               panic,
                                               interfaceArguments)) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    Some(
                        MirInterfaceInvokePanic(
                            subject,
                            interfaceId,
                            target,
                            arguments,
                            success,
                            panic,
                            interfaceArguments
                        )
                    )
                | Some(MirInterfaceInvokeFailurePanic(subject,
                                                      interfaceId,
                                                      target,
                                                      arguments,
                                                      success,
                                                      failure,
                                                      panic,
                                                      interfaceArguments)) ->
                    let stack, arguments = rewriteArguments stack arguments

                    stack,
                    Some(
                        MirInterfaceInvokeFailurePanic(
                            subject,
                            interfaceId,
                            target,
                            arguments,
                            success,
                            failure,
                            panic,
                            interfaceArguments
                        )
                    )
                | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization)) ->
                    let stack, arguments = rewriteStorageArguments stack boxType arguments
                    stack, Some(MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization))
                | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization)) ->
                    let stack, arguments = rewriteStorageArguments stack boxType arguments

                    stack, Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization))
                | Some(MirListReserve(receiver, additional, success, failure)) ->
                    let stack, receiver = rewriteValue false stack receiver
                    let stack, additional = rewriteValue false stack additional
                    stack, Some(MirListReserve(receiver, additional, success, failure))
                | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                    let stack, receiver = rewriteValue false stack receiver
                    let stack, additional = rewriteValue false stack additional
                    stack, Some(MirSystemListReserve(receiver, additional, success, failure))
                | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) ->
                    let stack, left = rewriteValue false stack left
                    let stack, right = rewriteValue (operation = MirListAddReserved) stack right
                    stack, Some(MirCheckedBinary(left, operation, right, resultType, success, panic))
                | Some(MirCheckedBinaryFailure(left,
                                               operation,
                                               right,
                                               resultType,
                                               failureType,
                                               outOfBounds,
                                               duplicate,
                                               success,
                                               failure,
                                               bounds,
                                               distinct)) ->
                    let stack, left = rewriteValue false stack left
                    let stack, right = rewriteValue false stack right

                    let stack, bounds =
                        match bounds with
                        | None -> stack, None
                        | Some bounds ->
                            let stack, bounds = rewriteValue false stack bounds
                            stack, Some bounds

                    let stack, distinct =
                        match distinct with
                        | None -> stack, None
                        | Some distinct ->
                            let stack, distinct = rewriteValue false stack distinct
                            stack, Some distinct

                    stack,
                    Some(
                        MirCheckedBinaryFailure(
                            left,
                            operation,
                            right,
                            resultType,
                            failureType,
                            outOfBounds,
                            duplicate,
                            success,
                            failure,
                            bounds,
                            distinct
                        )
                    )
                | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) ->
                    let stack, operand = rewriteValue false stack operand
                    stack, Some(MirCheckedRefCount(operation, operand, resultType, success, panic))
                | Some(MirTryResult(value, okCase, success, errorCase, failure)) ->
                    let stack, value = rewriteValue false stack value
                    stack, Some(MirTryResult(value, okCase, success, errorCase, failure))
                | Some(MirBranch(condition, yes, no)) ->
                    let stack, condition = rewriteValue false stack condition
                    stack, Some(MirBranch(condition, yes, no))
                | terminator -> stack, terminator

            let processSeed seed =
                if not (incoming.ContainsKey seed) then
                    incoming[seed] <- []
                    queue.Enqueue seed

                while queue.Count > 0 && problem.IsNone do
                    checkWork ()
                    let block = blocks[queue.Dequeue()]

                    let mutable stack = incoming[block.Id]
                    let instructions = ResizeArray<MirInstruction>()
                    let mutable cleanupDisarmed = Set.empty<CleanupId>

                    let emitCleanup action =
                        match action with
                        | MirDeferredThunk(target, captures) ->
                            let arguments =
                                captures
                                |> List.mapi (fun index (local, mode, typeId, cleanup) ->
                                    cleanup
                                    |> Option.iter (fun cleanupId ->
                                        cleanupDisarmed <- Set.add cleanupId cleanupDisarmed)

                                    stack <- cleanup |> Option.map (disarm stack) |> Option.defaultValue stack
                                    let retires = mode = Take

                                    { Kind =
                                        MirPass(
                                            index,
                                            mode,
                                            retires,
                                            None,
                                            { Kind = MirLoadLocal local
                                              Type = typeId }
                                        )
                                      Type = typeId })

                            instructions.Add(
                                MirEvaluate
                                    { Kind = MirCall(target, arguments)
                                      Type = builtins.Unit }
                            )
                        | MirStaticCleanup(owner, ownerType, target) ->
                            let owner =
                                { Kind = MirLoadLocal owner
                                  Type = ownerType }

                            instructions.Add(
                                MirEvaluate
                                    { Kind =
                                        MirCall(
                                            target,
                                            [ { Kind = MirPass(0, Take, true, None, owner)
                                                Type = ownerType } ]
                                        )
                                      Type = builtins.Unit }
                            )
                        | MirIntrinsicCleanup(owner, ownerType, operation) ->
                            let owner =
                                { Kind = MirLoadLocal owner
                                  Type = ownerType }

                            // The intrinsic discharges the owner's contents. A storage owner stays
                            // live until addReclaims reclaims its backing after it, exactly as in the
                            // type's synthesized cleanup function; a retiring transfer here would
                            // leave the backing unreclaimed (WC-18).
                            let operand =
                                if storageOwnerTypes.Contains ownerType then
                                    owner
                                else
                                    { Kind = MirTransfer(true, None, owner)
                                      Type = ownerType }

                            instructions.Add(
                                MirEvaluate
                                    { Kind = MirUnary(operation, operand)
                                      Type = builtins.Unit }
                            )
                        | MirCallableCleanup(owner, ownerType) ->
                            let owner =
                                { Kind = MirLoadLocal owner
                                  Type = ownerType }

                            instructions.Add(
                                MirEvaluate
                                    { Kind =
                                        MirUnary(
                                            MirCallableDischarge,
                                            { Kind = MirTransfer(true, None, owner)
                                              Type = ownerType }
                                        )
                                      Type = builtins.Unit }
                            )
                        | MirStaticPlaceCleanup _
                        | MirIntrinsicPlaceCleanup _
                        | MirCallablePlaceCleanup _ ->
                            problem <- Some "MIR052 registered cleanup has a field-qualified owner"

                    for instruction in block.Instructions do
                        checkWork ()

                        match instruction with
                        | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                        | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                            for cleanupId in cleanupIds do
                                checkWork ()

                                if cleanupDisarmed.Contains cleanupId then
                                    cleanupDisarmed <- Set.remove cleanupId cleanupDisarmed
                                else
                                    match stack with
                                    | (registered, action) :: rest when registered = cleanupId ->
                                        stack <- rest
                                        emitCleanup action
                                    | _ -> problem <- Some "MIR049 defer run is not exact LIFO"
                        | MirRunCleanups cleanupIds ->
                            problem <-
                                Some(
                                    $"MIR049 cleanup run exceeds active stack in bb{BlockId.value block.Id}: requested {cleanupIds}, active {stack}, terminator {block.Terminator}"
                                )
                        | MirSnapshotLocal(local, value)
                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                            let precommit = stack
                            let next, value = rewriteValue true stack value
                            stack <- next

                            if containsAwait value && (MirAsync.invokeBlock value).IsNone then
                                instructions.Add(
                                    let origins = cancellationOrigins precommit

                                    MirCancellationSnapshot(AwaitCancellation, origins, List.map snd origins, [], [])
                                )

                            instructions.Add(
                                match instruction with
                                | MirSnapshotLocal _ -> MirSnapshotLocal(local, value)
                                | MirInitializeLocal _ -> MirInitializeLocal(local, value)
                                | _ -> MirStoreLocal(local, value)
                            )
                        | MirStoreField(local, path, value) ->
                            let precommit = stack
                            let next, value = rewriteValue true stack value
                            stack <- next

                            if containsAwait value && (MirAsync.invokeBlock value).IsNone then
                                instructions.Add(
                                    let origins = cancellationOrigins precommit

                                    MirCancellationSnapshot(AwaitCancellation, origins, List.map snd origins, [], [])
                                )

                            instructions.Add(MirStoreField(local, path, value))
                        | MirEvaluate value ->
                            let precommit = stack

                            let preserveTransfer =
                                match value.Kind with
                                | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
                                | _ -> false

                            let next, value = rewriteValue preserveTransfer stack value
                            stack <- next

                            if containsAwait value && (MirAsync.invokeBlock value).IsNone then
                                instructions.Add(
                                    let origins = cancellationOrigins precommit

                                    MirCancellationSnapshot(AwaitCancellation, origins, List.map snd origins, [], [])
                                )

                            instructions.Add(MirEvaluate value)
                        | MirRetireLocal _ as retirement -> instructions.Add retirement
                        | other -> instructions.Add other

                    let precommit = stack

                    if linkedInvokeBlocks.Contains block.Id then
                        let origins = canonicalRollbackOrigins precommit block.Terminator

                        instructions.Add(
                            MirCancellationSnapshot(AwaitCancellation, origins, List.map snd origins, [], [])
                        )

                    let nextStack, terminator, rejectionStack =
                        match block.Terminator with
                        | Some(MirSmallListAdd(receiver, value, success, failure)) ->
                            let prefix, receiver = rewriteValue false stack receiver
                            let next, value = rewriteValue true prefix value
                            next, Some(MirSmallListAdd(receiver, value, success, failure)), Some(failure, prefix)
                        | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
                            let prefix, receiver = rewriteValue false stack receiver
                            let prefix, index = rewriteValue false prefix index
                            let next, value = rewriteValue true prefix value

                            next, Some(MirSmallListSet(receiver, index, value, success, failure)), Some(failure, prefix)
                        | _ ->
                            let next, terminator = rewriteTerminator stack block.Terminator
                            next, terminator, None

                    stack <- nextStack

                    if
                        terminator
                        |> Option.map MirTerminator.values
                        |> Option.defaultValue []
                        |> List.exists (fun value -> containsAwait value && (MirAsync.invokeBlock value).IsNone)
                    then
                        instructions.Add(
                            let origins = cancellationOrigins precommit
                            MirCancellationSnapshot(AwaitCancellation, origins, List.map snd origins, [], [])
                        )

                    match linkedInvokeBlocks.Contains block.Id, terminator with
                    | true, Some(MirInvoke _)
                    | true, Some(MirInvokeNoPanic _)
                    | true, Some(MirInvokePanic _)
                    | true, Some(MirInvokeFailurePanic _)
                    | true, Some(MirCallableInvoke _)
                    | true, Some(MirInterfaceInvokeNoPanic _)
                    | true, Some(MirInterfaceInvoke _)
                    | true, Some(MirInterfaceInvokePanic _)
                    | true, Some(MirInterfaceInvokeFailurePanic _) ->
                        instructions.Add(
                            let origins = cancellationOrigins stack
                            MirCancellationSnapshot(InvokeCancellation, origins, List.map snd origins, [], [])
                        )
                    | _ -> ()

                    match terminator with
                    | Some(MirReturn _) when not stack.IsEmpty -> problem <- Some "MIR049 return bypasses active defer"
                    | Some(MirFail _)
                    | Some MirPanic ->
                        while not stack.IsEmpty do
                            checkWork ()
                            let _, action = stack.Head
                            stack <- stack.Tail
                            emitCleanup action
                    | _ -> ()

                    rewritten[block.Id] <-
                        { block with
                            Instructions = instructions |> Seq.toList
                            Terminator = terminator }

                    let successors =
                        match terminator with
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _)) -> [ success; failure ]
                        | Some(MirBoxCreate(_, _, _, success, failure, initialization))
                        | Some(MirSystemBoxAllocate(_, _, _, success, failure, initialization)) ->
                            MirInitializationPlan.successors success failure initialization
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure))
                        | Some(MirSmallListAdd(_, _, success, failure))
                        | Some(MirSmallListSet(_, _, _, success, failure))
                        | Some(MirCheckedBinary(_, _, _, _, success, failure))
                        | Some(MirCheckedBinaryFailure(_, _, _, _, _, _, _, success, failure, _, _))
                        | Some(MirCheckedRefCount(_, _, _, success, failure))
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                        | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, _)) -> [ success ]
                        | Some(MirInvokePanic(_, _, success, panic))
                        | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
                        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, _)) ->
                            [ success; failure; panic ]
                        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                            success :: (failure |> Option.toList) @ (panic |> Option.toList)
                        | Some(MirGoto target) -> [ target ]
                        | _ -> []

                    successors
                    |> List.iter (fun target ->
                        let edgeStack =
                            match rejectionStack with
                            | Some(failure, prefix) when target = failure -> prefix
                            | _ -> stack

                        merge target edgeStack)

            processSeed function'.Blocks.Head.Id

            for block in function'.Blocks do
                checkWork ()
                processSeed block.Id

            match problem with
            | Some value -> Error value
            | None ->
                Ok
                    { function' with
                        Blocks = function'.Blocks |> List.map (fun block -> rewritten[block.Id]) }

        let addReclaims (function': MirFunction) =
            // Change retains restoration availability in the verifier, but neither
            // it nor a borrowed pattern alias owns final backing in this callee.
            let borrowed =
                borrowedReclaimLocals
                    builtins
                    (definitions, fixedArrays)
                    (Set.ofSeq cleanupTargets.Keys)
                    (copyBoundTypes body)
                    function'

            let changedParameters =
                function'.Parameters
                |> List.choose (fun parameter ->
                    if parameter.Mode = Change then
                        Some parameter.LocalId
                    else
                        None)
                |> Set.ofList

            let localTypes =
                (function'.Parameters
                 |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                @ (function'.Blocks
                   |> List.collect _.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None))
                |> Map.ofList

            let order =
                (function'.Parameters |> List.map _.LocalId)
                @ (function'.Blocks
                   |> List.collect _.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, _) -> Some local
                       | _ -> None))

            // A scope end reclaims its owner only when no later instruction reads the
            // local before it is declared again: an owner whose cleanup runs after its
            // scope end (a `for` loop's iterator, dropped at the function's exit) is
            // retired by that cleanup instead.
            let liveAfterScopeEnd = scopeEndLiveness checkWork function'

            let reclaimedAtScopeEnd (blockId: BlockId) index local =
                not (liveAfterScopeEnd[(blockId, index)].Contains local)

            let incoming = Dictionary<BlockId, Set<LocalId>>()
            let beforeTerminator = Dictionary<BlockId, Set<LocalId>>()
            let beforeInstruction = Dictionary<BlockId * int, Set<LocalId>>()
            let queue = Queue<BlockId>()
            let entry = function'.Blocks.Head.Id

            let retiredByAction available =
                function
                | MirDeferredThunk(_, captures) ->
                    captures
                    |> List.fold
                        (fun remaining (local, mode, _, _) ->
                            if mode = Take then
                                Set.remove local remaining
                            else
                                remaining)
                        available
                | MirStaticCleanup(local, _, _)
                | MirIntrinsicCleanup(local, _, _)
                | MirCallableCleanup(local, _) -> Set.remove local available
                | MirStaticPlaceCleanup(place, _)
                | MirIntrinsicPlaceCleanup(place, _)
                | MirCallablePlaceCleanup place -> Set.remove place.Root available

            let retiredByActions available actions =
                List.fold retiredByAction available actions

            let retiredByTerminator available =
                function
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) ->
                    retireArguments available arguments
                | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                    retirements (retireArguments available arguments) callable
                | _ -> available

            // A Take parameter's owner is this body's; a Change parameter's lent place holds the
            // caller's owner until the body moves it out (GC4), and a store restores it. Tracking
            // both means an overwrite reclaims only a present value, never a moved-out one (A40).
            incoming[entry] <-
                function'.Parameters
                |> List.choose (fun parameter ->
                    if
                        (parameter.Mode = Take || parameter.Mode = Change)
                        && storageOwnerTypes.Contains parameter.Type
                    then
                        Some parameter.LocalId
                    else
                        None)
                |> Set.ofList

            queue.Enqueue entry

            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let merge target available =
                match incoming.TryGetValue target with
                | true, known ->
                    let next = Set.intersect known available

                    if next <> known then
                        incoming[target] <- next
                        queue.Enqueue target
                | _ ->
                    incoming[target] <- available
                    queue.Enqueue target

            while queue.Count > 0 do
                checkWork ()
                let block = blocks[queue.Dequeue()]
                let mutable available = incoming[block.Id]

                for index, instruction in block.Instructions |> List.indexed do
                    checkWork ()
                    beforeInstruction[(block.Id, index)] <- available

                    match instruction with
                    | MirDeclareLocal(local, _, _) -> available <- Set.remove local available
                    | MirSnapshotLocal(local, value)
                    | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                        available <- retirements available value

                        if
                            not (borrowed.Contains local)
                            && (Map.tryFind local localTypes |> Option.exists storageOwnerTypes.Contains)
                        then
                            available <- Set.add local available
                    | MirStoreField(_, _, value) -> available <- retirements available value
                    | MirEvaluate value -> available <- retirements available value
                    | MirRetireLocal(local, _) -> available <- Set.remove local available
                    | MirStorageDead local when reclaimedAtScopeEnd block.Id index local ->
                        available <- Set.remove local available
                    | MirStorageDead _ -> ()
                    | MirStorageReclaim place when place.FieldPath.IsEmpty ->
                        available <- Set.remove place.Root available
                    | MirStorageReclaim _ -> ()
                    | MirRegisterCleanup _
                    | MirCancellationSnapshot _
                    | MirSuspendPoint _
                    | MirRunCleanups _
                    | MirReserveArgument _
                    | MirReleaseArgument _ -> ()

                beforeTerminator[block.Id] <- available

                let propagate targets value =
                    let next = retirements available value
                    targets |> List.iter (fun target -> merge target next)

                match block.Terminator with
                | Some(MirInvoke(_, arguments, success, failure)) ->
                    let next = retireArguments available arguments
                    [ success; failure ] |> List.iter (fun target -> merge target next)
                | Some(MirBoxCreate(_, _, arguments, success, failure, initialization))
                | Some(MirSystemBoxAllocate(_, _, arguments, success, failure, initialization)) ->
                    let next = retireArguments available arguments

                    MirInitializationPlan.successors success failure initialization
                    |> List.iter (fun target -> merge target next)
                | Some(MirListReserve(receiver, additional, success, failure))
                | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                    let next = retirements (retirements available receiver) additional
                    [ success; failure ] |> List.iter (fun target -> merge target next)
                | Some(MirSmallListAdd(receiver, added, success, failure)) ->
                    let next = retirements available receiver
                    merge success (retirements next added)
                    merge failure next
                | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
                    let next = retirements (retirements available receiver) index
                    merge success (retirements next value)
                    merge failure next
                | Some(MirCheckedBinary(left, _, right, _, success, panic)) ->
                    let next = retirements (retirements available left) right
                    [ success; panic ] |> List.iter (fun target -> merge target next)
                | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, success, failure, _, _)) ->
                    let next = retirements (retirements available left) right
                    [ success; failure ] |> List.iter (fun target -> merge target next)
                | Some(MirCheckedRefCount(_, operand, _, success, panic)) ->
                    let next = retirements available operand
                    [ success; panic ] |> List.iter (fun target -> merge target next)
                | Some(MirInvokeNoPanic(_, arguments, success)) -> merge success (retireArguments available arguments)
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, success, _)) ->
                    merge success (retireArguments available arguments)
                | Some(MirInvokePanic(_, arguments, success, panic)) ->
                    let next = retireArguments available arguments
                    [ success; panic ] |> List.iter (fun target -> merge target next)
                | Some(MirInvokeFailurePanic(_, arguments, success, failure, panic)) ->
                    let next = retireArguments available arguments
                    [ success; failure; panic ] |> List.iter (fun target -> merge target next)
                | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) ->
                    let next = retireArguments (retirements available callable) arguments

                    success :: (failure |> Option.toList) @ (panic |> Option.toList)
                    |> List.iter (fun target -> merge target next)
                | Some(MirTryResult(value, _, success, _, failure)) -> propagate [ success; failure ] value
                | Some(MirBranch(value, yes, no)) -> propagate [ yes; no ] value
                | Some(MirGoto target) -> merge target available
                | _ -> ()

            // Storage reclaims for the owners that `keep` selects, latest declared first. A Change
            // parameter's owner is the caller's at an exit; on an edge into a join that drops it
            // (moved out on another path), its present value is this body's to reclaim, since the
            // body must restore the place before it exits (GC4).
            let reclaimsWith includeChanged keep =
                order
                |> List.rev
                |> List.choose (fun local ->
                    if keep local && (includeChanged || not (changedParameters.Contains local)) then
                        Some(
                            MirStorageReclaim
                                { Root = local
                                  FieldPath = []
                                  Type = localTypes[local] }
                        )
                    else
                        None)

            let reclaimsOf keep = reclaimsWith false keep

            // The owners an edge carries into `target` that the join there does not keep.
            let droppedAt (available: Set<LocalId>) target local =
                available.Contains local && not (incoming[target].Contains local)

            let mutable nextBlock =
                (function'.Blocks |> List.map (_.Id >> BlockId.value) |> List.max) + 1

            { function' with
                Blocks =
                    function'.Blocks
                    |> List.collect (fun block ->
                        let block =
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.mapi (fun index instruction ->
                                        match instruction with
                                        | MirCancellationSnapshot(kind, origins, actions, _, _) ->
                                            let available =
                                                match kind with
                                                | AwaitCancellation -> beforeInstruction[(block.Id, index)]
                                                | InvokeCancellation ->
                                                    retiredByTerminator beforeTerminator[block.Id] block.Terminator

                                            // A Change parameter's owner is the caller's.
                                            let available =
                                                Set.difference (retiredByActions available actions) changedParameters

                                            let reclaims =
                                                cancellationStorageReclaims
                                                    storageOwnerTypes
                                                    localTypes
                                                    order
                                                    takenPlaces
                                                    kind
                                                    block.Terminator
                                                    available
                                                    actions

                                            MirCancellationSnapshot(kind, origins, actions, reclaims, reclaims)
                                        | other -> other) }

                        let block =
                            { block with
                                Instructions =
                                    block.Instructions
                                    |> List.mapi (fun index instruction ->
                                        let before =
                                            match beforeInstruction.TryGetValue((block.Id, index)) with
                                            | true, available -> available
                                            | _ -> Set.empty

                                        match instruction with
                                        | MirStorageDead local when
                                            before.Contains local && reclaimedAtScopeEnd block.Id index local
                                            ->
                                            reclaimsOf ((=) local) @ [ instruction ]
                                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) when
                                            storageOwnerTypes.Contains value.Type && before.Contains local
                                            ->
                                            [ MirStorageReclaim
                                                  { Root = local
                                                    FieldPath = []
                                                    Type = value.Type }
                                              instruction ]
                                        | MirStoreField(local, path, value) when
                                            storageOwnerTypes.Contains value.Type && not (requiresCleanup value.Type)
                                            ->
                                            [ MirStorageReclaim
                                                  { Root = local
                                                    FieldPath = path
                                                    Type = value.Type }
                                              instruction ]
                                        | _ -> [ instruction ])
                                    |> List.concat }

                        match block.Terminator with
                        | Some(MirReturn value)
                        | Some(MirFail value) ->
                            let available = retirements beforeTerminator[block.Id] value

                            // The returned owner leaves with its backing, whether the exit reads
                            // its local or transfers it without retiring it (the success value of
                            // a `catch` over a MustDrop Box.Create, BOX-TAKE-PAYLOAD-001).
                            let available =
                                match value.Kind with
                                | MirLoadLocal local
                                | MirTransfer(_, _, { Kind = MirLoadLocal local }) when
                                    storageOwnerTypes.Contains value.Type
                                    ->
                                    Set.remove local available
                                | _ -> available

                            [ { block with
                                  Instructions = block.Instructions @ reclaimsOf available.Contains } ]
                        | Some MirPanic ->
                            [ { block with
                                  Instructions = block.Instructions @ reclaimsOf beforeTerminator[block.Id].Contains } ]
                        | Some(MirGoto target) ->
                            [ { block with
                                  Instructions =
                                      block.Instructions
                                      @ reclaimsWith true (droppedAt beforeTerminator[block.Id] target) } ]
                        // A branch edge into a join that drops an owner gets its own edge block,
                        // so the owner is reclaimed on that edge only, as on a goto edge.
                        | Some(MirBranch(condition, yes, no)) ->
                            let available = retirements beforeTerminator[block.Id] condition

                            let edge target =
                                match reclaimsWith true (droppedAt available target) with
                                | [] -> target, []
                                | reclaims ->
                                    let edgeBlock: MirBlock =
                                        { Id = BlockId.create nextBlock
                                          Instructions = reclaims
                                          Terminator = Some(MirGoto target) }

                                    nextBlock <- nextBlock + 1
                                    edgeBlock.Id, [ edgeBlock ]

                            let yes, yesBlocks = edge yes
                            let no, noBlocks = edge no

                            { block with
                                Terminator = Some(MirBranch(condition, yes, no)) }
                            :: yesBlocks
                            @ noBlocks
                        | _ -> [ block ]) }

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let conjunction values =
            values
            |> List.fold
                (fun left right ->
                    { Kind = MirBinary(left, MirAnd, right)
                      Type = builtins.Bool })
                (boolValue true)

        // Canonical source validation is the runtime authority. These concrete
        // predicates are only authenticated proof metadata for MIR relation flow;
        // LLVM must not recompute or use them to decide validity.
        let disjointValidation (left: MirValue) (right: MirValue) =
            match Map.tryFind right.Type fixedArrays with
            | Some { ElementTypeId = indexType
                     Length = KnownExtent length } when indexType = builtins.USize ->
                let index position =
                    { Kind =
                        MirBinary(
                            right,
                            MirFixedArrayIndex,
                            { Kind = MirUnsignedConstant(uint64 position)
                              Type = builtins.USize }
                        )
                      Type = builtins.USize }

                let count =
                    { Kind = MirUnary(MirMutableSpanCount, left)
                      Type = builtins.USize }

                let indices =
                    if length = 0UL then
                        []
                    else
                        [ 0UL .. length - 1UL ] |> List.map index

                let bounds =
                    indices
                    |> List.map (fun index ->
                        { Kind = MirBinary(index, MirLess, count)
                          Type = builtins.Bool })

                let distinct =
                    [ for first in 0 .. indices.Length - 1 do
                          for second in first + 1 .. indices.Length - 1 do
                              yield
                                  { Kind = MirBinary(indices[first], MirNotEqual, indices[second])
                                    Type = builtins.Bool } ]

                Some(conjunction bounds, conjunction distinct)
            | _ -> None

        let canonicalDisjointOwner functionId =
            body.CanonicalDisjointFunctionIds.Contains functionId

        let validateDisjointTerminator functionId terminator =
            match terminator with
            | Some(MirCheckedBinaryFailure(left,
                                           MirMutableSpanGetDisjointMut,
                                           right,
                                           resultType,
                                           failureType,
                                           outOfBounds,
                                           duplicate,
                                           success,
                                           failure,
                                           None,
                                           None)) when canonicalDisjointOwner functionId ->
                match disjointValidation left right with
                | Some(bounds, distinct) ->
                    Some(
                        MirCheckedBinaryFailure(
                            left,
                            MirMutableSpanGetDisjointMut,
                            right,
                            resultType,
                            failureType,
                            outOfBounds,
                            duplicate,
                            success,
                            failure,
                            Some bounds,
                            Some distinct
                        )
                    )
                | None -> terminator
            | other -> other

        let specializedFunctions =
            body.Functions
            |> List.map (fun function' ->
                checkWork ()

                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            checkWork ()

                            { block with
                                Terminator =
                                    block.Terminator
                                    |> validateDisjointTerminator function'.FunctionId
                                    |> Option.map (function
                                        | MirBoxCreate(payloadType,
                                                       boxType,
                                                       arguments,
                                                       success,
                                                       failure,
                                                       initialization) ->
                                            MirSystemBoxAllocate(
                                                payloadType,
                                                boxType,
                                                arguments,
                                                success,
                                                failure,
                                                initialization
                                            )
                                        | MirListReserve(receiver, additional, success, failure) ->
                                            MirSystemListReserve(receiver, additional, success, failure)
                                        | other -> other) }) })

        specializedFunctions
        |> List.map expandDefers
        |> List.fold
            (fun state next ->
                state
                |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
            (Ok [])
        |> Result.bind (fun functions ->
            functions
            |> List.rev
            |> List.map addReclaims
            |> MirAsync.primitive (MirClosureEnvironments.types body.Types body.FixedArrays)
            |> Result.map (fun (functions, origins) ->
                { body with
                    Phase = Primitive
                    Functions = functions },
                origins))

    let codegenReadyWithWork (checkWork: unit -> unit) (body: UncheckedMir) =
        let ready =
            { body with
                Phase = CodegenReady
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        checkWork ()
                        let mutable changed = false

                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                checkWork ()
                                let mutable blockChanged = false

                                let instructions =
                                    block.Instructions
                                    |> List.map (fun instruction ->
                                        checkWork ()

                                        match instruction with
                                        | MirRetireLocal(local, typeId) ->
                                            blockChanged <- true

                                            MirEvaluate
                                                { Kind =
                                                    MirTransfer(
                                                        true,
                                                        None,
                                                        { Kind = MirLoadLocal local
                                                          Type = typeId }
                                                    )
                                                  Type = typeId }
                                        | instruction -> instruction)

                                if blockChanged then
                                    changed <- true

                                    { block with
                                        Instructions = instructions }
                                else
                                    block)

                        if changed then
                            { function' with Blocks = blocks }
                        else
                            function') }

        ready
