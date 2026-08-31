namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics
open MirCore

[<RequireQualifiedAccess>]
module internal MirTransforms =
    let private resolveInterfaceCalls (body: UncheckedMir) =
        let selections = ResizeArray<MirSpecializationSelection>()

        let constructors =
            body.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let matchConformance (conformance: MirConformance) actual =
            let parameters = conformance.Parameters |> List.map _.TypeId |> Set.ofList

            let rec matchType visiting bindings expected found =
                if parameters.Contains expected then
                    match Map.tryFind expected bindings with
                    | Some bound when bound = found -> Some bindings
                    | Some _ -> None
                    | None -> Some(Map.add expected found bindings)
                elif expected = found then
                    Some bindings
                elif Set.contains (expected, found) visiting then
                    Some bindings
                else
                    let visiting = Set.add (expected, found) visiting

                    match
                        Map.tryFind expected constructors,
                        Map.tryFind found constructors,
                        Map.tryFind expected typeApplications,
                        Map.tryFind found typeApplications
                    with
                    | Some left, Some right, _, _ when
                        left.TemplateTypeId = right.TemplateTypeId
                        && left.Arguments.Length = right.Arguments.Length
                        ->
                        List.zip left.Arguments right.Arguments
                        |> List.fold
                            (fun state (left, right) ->
                                state
                                |> Option.bind (fun current ->
                                    match left, right with
                                    | None, None -> Some current
                                    | Some left, Some right -> matchType visiting current left right
                                    | _ -> None))
                            (Some bindings)
                    | _, _, Some left, Some right when
                        left.TemplateTypeId = right.TemplateTypeId
                        && left.Arguments.Length = right.Arguments.Length
                        ->
                        List.zip left.Arguments right.Arguments
                        |> List.fold
                            (fun state (left, right) ->
                                state |> Option.bind (fun current -> matchType visiting current left right))
                            (Some bindings)
                    | _ -> None

            matchType Set.empty Map.empty conformance.TargetTypeId actual

        let opaqueTypes =
            body.OpaqueInterfaces
            |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
            |> Map.ofList

        let erasedTypes = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let interfaceApplications =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let functionApplications =
            body.FunctionApplications
            |> List.map (fun application ->
                (application.TemplateFunctionId, application.Arguments), application.FunctionId)
            |> Map.ofList

        let eraseType typeId =
            Map.tryFind typeId opaqueTypes |> Option.defaultValue typeId

        let rec mapResults transform values =
            match values with
            | [] -> Ok []
            | value :: rest ->
                transform value
                |> Result.bind (fun transformed ->
                    mapResults transform rest
                    |> Result.map (fun transformedRest -> transformed :: transformedRest))

        let rec value (input: MirValue) =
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
            | MirInterfaceCall(subject, interfaceId, slot, arguments) ->
                match mapResults value arguments with
                | Error problem -> Error problem
                | Ok arguments ->
                    if erasedTypes.Contains subject then
                        result (MirInterfaceCall(subject, interfaceId, slot, arguments))
                    else
                        let implementer = eraseType subject

                        let matching =
                            body.Conformances
                            |> List.choose (fun conformance ->
                                if conformance.InterfaceId = interfaceId then
                                    matchConformance conformance implementer
                                    |> Option.map (fun bindings -> conformance, bindings)
                                else
                                    None)

                        let matchingById =
                            matching
                            |> List.map (fun (conformance, bindings) ->
                                conformance.ConformanceId, (conformance, bindings))
                            |> Map.ofList

                        let selected =
                            Specialization.selectMostSpecific
                                (fun conformanceId ->
                                    Map.tryFind conformanceId matchingById
                                    |> Option.bind (fst >> _.ParentConformanceId))
                                (matchingById |> Map.keys |> Seq.toList)
                            |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)

                        match matching, selected with
                        | [], _ ->
                            Error(
                                $"MIR028 no exact conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                            )
                        | _, Some(conformance, bindings) ->
                            let templateSlot, methodArguments =
                                match Map.tryFind slot interfaceApplications with
                                | Some application -> application.TemplateFunctionId, application.Arguments
                                | None -> slot, []

                            match conformance.MethodBindings |> List.tryFind (fst >> (=) templateSlot) with
                            | Some(_, target) ->
                                let implementationArguments =
                                    (conformance.Parameters |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                    @ methodArguments

                                let selected =
                                    Map.tryFind (target, implementationArguments) functionApplications
                                    |> Option.defaultValue target

                                selections.Add
                                    { SubjectTypeId = implementer
                                      InterfaceId = interfaceId
                                      SlotFunctionId = templateSlot
                                      ConformanceId = conformance.ConformanceId
                                      ParentConformanceId = conformance.ParentConformanceId
                                      BoundFunctionId = selected }

                                result (MirCall(selected, arguments))
                            | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}"
                        | _ ->
                            Error
                                $"MIR028 ambiguous conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
            | MirOpaquePack(_, nested) -> value nested
            | MirErasedPack(implementer, interfaceId, nested) ->
                value nested
                |> Result.bind (fun nested -> result (MirErasedPack(implementer, interfaceId, nested)))
            | MirCall(target, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments -> result (MirCall(target, arguments)))
            | MirClosedThunk(target, captures, resultType, failureType) ->
                captures
                |> mapResults (fun (field, capture) -> value capture |> Result.map (fun capture -> field, capture))
                |> Result.bind (fun captures ->
                    result (
                        MirClosedThunk(target, captures, eraseType resultType, failureType |> Option.map eraseType)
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
            | MirCasePayload(receiver, caseId, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCasePayload(receiver, caseId, fieldId)))
            | MirAwait awaited -> value awaited |> Result.bind (fun awaited -> result (MirAwait awaited))
            | _ ->
                Ok
                    { input with
                        Type = eraseType input.Type }

        let instruction =
            function
            | MirDeclareLocal(local, mutable', typeId) -> Ok(MirDeclareLocal(local, mutable', eraseType typeId))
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
            | MirRetireLocal(local, typeId) -> Ok(MirRetireLocal(local, eraseType typeId))
            | MirStorageReclaim(local, typeId) -> Ok(MirStorageReclaim(local, eraseType typeId))
            | declaration -> Ok declaration

        let interfaceTarget subject interfaceId slot =
            let implementer = eraseType subject

            let matching =
                body.Conformances
                |> List.choose (fun conformance ->
                    if conformance.InterfaceId = interfaceId then
                        matchConformance conformance implementer
                        |> Option.map (fun bindings -> conformance, bindings)
                    else
                        None)

            let matchingById =
                matching
                |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
                |> Map.ofList

            let selected =
                Specialization.selectMostSpecific
                    (fun conformanceId ->
                        Map.tryFind conformanceId matchingById
                        |> Option.bind (fst >> _.ParentConformanceId))
                    (matchingById |> Map.keys |> Seq.toList)
                |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)

            match matching, selected with
            | [], _ ->
                Error(
                    $"MIR028 no exact conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                )
            | _, Some(conformance, bindings) ->
                let templateSlot, methodArguments =
                    match Map.tryFind slot interfaceApplications with
                    | Some application -> application.TemplateFunctionId, application.Arguments
                    | None -> slot, []

                match conformance.MethodBindings |> List.tryFind (fst >> (=) templateSlot) with
                | Some(_, target) ->
                    let implementationArguments =
                        (conformance.Parameters |> List.map (fun parameter -> bindings[parameter.TypeId]))
                        @ methodArguments

                    let selected =
                        Map.tryFind (target, implementationArguments) functionApplications
                        |> Option.defaultValue target

                    selections.Add
                        { SubjectTypeId = implementer
                          InterfaceId = interfaceId
                          SlotFunctionId = templateSlot
                          ConformanceId = conformance.ConformanceId
                          ParentConformanceId = conformance.ParentConformanceId
                          BoundFunctionId = selected }

                    Ok selected
                | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}"
            | _ ->
                Error(
                    $"MIR028 ambiguous conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                )

        let terminator =
            function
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
                |> Result.map (fun arguments -> MirInvokeFailurePanic(target, arguments, success, failure, panic))
            | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                value callable
                |> Result.bind (fun callable ->
                    mapResults value arguments
                    |> Result.map (fun arguments -> MirCallableInvoke(callable, arguments, success, failure, panic)))
            | MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvoke(target, arguments, success, failure)))
            | MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvokePanic(target, arguments, success, panic)))
            | MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, arguments, success, failure, panic) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvokeFailurePanic(target, arguments, success, failure, panic)))
            | MirTryResult(result, okCase, success, errorCase, failure) ->
                value result
                |> Result.map (fun result -> MirTryResult(result, okCase, success, errorCase, failure))
            | MirBranch(condition, yes, no) ->
                value condition |> Result.map (fun condition -> MirBranch(condition, yes, no))
            | other -> Ok other

        body.Functions
        |> mapResults (fun function' ->
            function'.Blocks
            |> mapResults (fun block ->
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
                            { parameter with
                                Type = eraseType parameter.Type })
                    ResultType = eraseType function'.ResultType
                    FailureType = function'.FailureType |> Option.map eraseType
                    Blocks = blocks }))
        |> Result.map (fun functions ->
            let reachesPanic (panicFunctions: Set<FunctionId>) (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                let mutable panics = false
                pending.Enqueue function'.Blocks.Head.Id

                let enqueue target =
                    if reached.Add target then
                        pending.Enqueue target

                while pending.Count > 0 && not panics do
                    let block = blocks[pending.Dequeue()]

                    if blockHasCheckedIndex block then
                        panics <- true
                    else
                        match block.Terminator with
                        | Some MirPanic -> panics <- true
                        | Some(MirInvoke(_, _, success, failure)) ->
                            enqueue success
                            enqueue failure
                        | Some(MirBoxCreate(_, _, arguments, success, failure))
                        | Some(MirSystemBoxAllocate(_, _, arguments, success, failure)) ->
                            if
                                arguments
                                |> List.exists (fun argument ->
                                    match argument.Kind with
                                    | MirCall(target, _) -> panicFunctions.Contains target
                                    | _ -> false)
                            then
                                panics <- true
                            else
                                enqueue success
                                enqueue failure
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure))
                        | Some(MirSmallListAdd(_, _, success, failure)) ->
                            enqueue success
                            enqueue failure
                        | Some(MirSmallListSet(_, _, _, success, failure)) ->
                            enqueue success
                            enqueue failure
                        | Some(MirCheckedBinary(_, _, _, success, panic)) ->
                            enqueue success
                            enqueue panic
                        | Some(MirCheckedRefCount(_, _, _, success, panic)) ->
                            enqueue success
                            enqueue panic
                            panics <- true
                        | Some(MirInvokeNoPanic(_, _, success)) -> enqueue success
                        | Some(MirInvokePanic(target, _, success, panic)) ->
                            enqueue success

                            if panicFunctions.Contains target then
                                enqueue panic
                        | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                            enqueue success
                            enqueue failure

                            if panicFunctions.Contains target then
                                enqueue panic
                        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                            enqueue success
                            failure |> Option.iter enqueue

                            panic
                            |> Option.iter (fun target ->
                                enqueue target
                                panics <- true)
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) ->
                            enqueue success
                            enqueue failure
                        | Some(MirGoto target) -> enqueue target
                        | _ -> ()

                panics

            let mutable panicFunctions =
                body.ImportedFunctions
                |> List.choose (fun function' ->
                    if function'.MayPanic then
                        Some function'.FunctionId
                    else
                        None)
                |> Set.ofList

            let mutable changed = true

            while changed do
                let next =
                    functions
                    |> List.fold
                        (fun state function' ->
                            if reachesPanic panicFunctions function' then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                changed <- next <> panicFunctions
                panicFunctions <- next

            functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block ->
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
                            | current -> current

                        { block with Terminator = terminator })

                let byId = blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                pending.Enqueue blocks.Head.Id

                while pending.Count > 0 do
                    let target = pending.Dequeue()

                    if reached.Add target then
                        match byId[target].Terminator with
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirBoxCreate(_, _, _, success, failure))
                        | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure))
                        | Some(MirSmallListAdd(_, _, success, failure))
                        | Some(MirSmallListSet(_, _, _, success, failure))
                        | Some(MirCheckedBinary(_, _, _, success, failure))
                        | Some(MirCheckedRefCount(_, _, _, success, failure))
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                        | Some(MirInvokeNoPanic(_, _, success)) -> pending.Enqueue success
                        | Some(MirInvokePanic(_, _, success, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue panic
                        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                            pending.Enqueue panic
                        | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                            pending.Enqueue success
                            failure |> Option.iter pending.Enqueue
                            panic |> Option.iter pending.Enqueue
                        | Some(MirGoto successor) -> pending.Enqueue successor
                        | _ -> ()

                { function' with
                    Blocks = blocks |> List.filter (fun block -> reached.Contains block.Id) }))
        |> Result.map (fun functions ->
            functions,
            (selections
             |> Seq.distinct
             |> Seq.sortBy (fun selection ->
                 selection.SubjectTypeId,
                 selection.InterfaceId,
                 selection.SlotFunctionId,
                 selection.ConformanceId,
                 selection.BoundFunctionId)
             |> Seq.toList))

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        let (MirBody(builtins, authority, generic)) = body

        verifyEventEffectAuthority authority generic
        |> Result.bind (
            verifyUnchecked SemanticGeneric builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
        )
        |> Result.bind (fun _ ->
            let types = generic.Types @ materializeApplications builtins true generic

            let functions =
                materializeFunctions builtins true generic
                |> inferMaterializedRelations
                    builtins
                    (types |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                    generic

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

            let dispatchApplicationTemplates =
                (generic.Interfaces |> List.collect _.Methods |> List.map _.FunctionId)
                @ (generic.Conformances |> List.collect _.MethodBindings |> List.map snd)
                |> Set.ofList

            let applicationsById =
                generic.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let rec functionDependent visiting typeId =
                functionParameters.Contains typeId
                || (not (Set.contains typeId visiting)
                    && (Map.tryFind typeId applicationsById
                        |> Option.exists (fun application ->
                            functionParameters.Contains application.TemplateTypeId
                            || (application.Arguments
                                |> List.exists (functionDependent (Set.add typeId visiting))))))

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
                        | MirFixedArrayValue values -> many values
                        | MirInterfaceCall(subject, _, _, values) -> concreteId subject && many values
                        | MirClosedThunk(_, captures, result, failure) ->
                            many (captures |> List.map snd)
                            && concreteId result
                            && (failure |> Option.forall concreteId)
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _)
                        | MirAwait nested -> concreteValue nested
                        | MirBinary(left, _, right) -> many [ left; right ]
                        | MirAtomicOperation(_, values) -> many values
                        | MirProduct(owner, fields) -> concreteId owner && many (fields |> List.map snd)
                        | MirFixedArrayRepeat(nested, _) -> concreteValue nested
                        | MirOpaquePack(implementer, nested)
                        | MirErasedPack(implementer, _, nested) -> concreteId implementer && concreteValue nested
                        | _ -> true)

                let concreteInstruction =
                    function
                    | MirDeclareLocal(_, _, typeId)
                    | MirRetireLocal(_, typeId)
                    | MirStorageReclaim(_, typeId) -> concreteId typeId
                    | MirStoreLocal(_, value)
                    | MirEvaluate value -> concreteValue value
                    | MirStoreField(_, path, value) -> (path |> List.forall (fst >> concreteId)) && concreteValue value
                    | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                        captures |> List.forall (fun (_, _, typeId, _) -> concreteId typeId)
                    | MirRegisterCleanup(_, MirStaticCleanup(_, ownerType, _)) -> concreteId ownerType
                    | MirRegisterCleanup(_, MirIntrinsicCleanup(_, ownerType, _)) -> concreteId ownerType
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
                    | Some(MirInterfaceInvoke(subject, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(subject, _, _, values, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(subject, _, _, values, _, _, _)) ->
                        concreteId subject && many values
                    | Some(MirBoxCreate(payload, box, values, _, _))
                    | Some(MirSystemBoxAllocate(payload, box, values, _, _)) ->
                        concreteId payload && concreteId box && many values
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _)) -> many [ left; right ]
                    | Some(MirSmallListSet(receiver, index, value, _, _)) -> many [ receiver; index; value ]
                    | Some(MirCheckedBinary(left, _, right, _, _)) -> many [ left; right ]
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

                let cleanupTargets owner =
                    Map.tryFind owner importedCleanupTargets |> Option.defaultValue []

                let sharedCleanupTargets owner =
                    match Map.tryFind owner typeDefinitions with
                    | Some { Kind = MirShared payload } -> cleanupTargets payload
                    | _ -> []

                let storageCleanupTargets payload owner =
                    match Map.tryFind owner typeDefinitions with
                    | Some { Kind = MirBox owned }
                    | Some { Kind = MirShared owned } when owned = payload -> cleanupTargets payload
                    | _ -> []

                let rec valueTargets (value: MirValue) =
                    let many values = values |> List.collect valueTargets

                    match value.Kind with
                    | MirFunctionAddress target -> [ target ]
                    | MirCall(target, values)
                    | MirInterfaceCall(_, _, target, values) -> target :: many values
                    | MirClosedThunk(target, captures, _, _) ->
                        target :: (captures |> List.collect (snd >> valueTargets))
                    | MirCallableCall(callable, values) -> many (callable :: values)
                    | MirUnary(MirSharedRelease, nested) -> sharedCleanupTargets nested.Type @ valueTargets nested
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _)
                    | MirAwait nested
                    | MirFixedArrayRepeat(nested, _) -> valueTargets nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirAtomicOperation(_, values)
                    | MirFixedArrayValue values
                    | MirSumCase(_, _, values) -> many values
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> valueTargets)
                    | _ -> []

                let rec valueUsesNativeThread (value: MirValue) =
                    let many values =
                        values |> List.exists valueUsesNativeThread

                    match value.Kind with
                    | MirUnary((MirThreadSpawn _ | MirThreadJoin _), _) -> true
                    | MirBinary(_, MirThreadScopeSpawn _, _) -> true
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirAtomicOperation(_, values)
                    | MirFixedArrayValue values
                    | MirSumCase(_, _, values) -> many values
                    | MirCallableCall(callable, values) -> many (callable :: values)
                    | MirClosedThunk(_, captures, _, _)
                    | MirProduct(_, captures) -> captures |> List.map snd |> many
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _)
                    | MirAwait nested
                    | MirFixedArrayRepeat(nested, _) -> valueUsesNativeThread nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | _ -> false

                let instructionTargets =
                    function
                    | MirStoreLocal(_, value)
                    | MirStoreField(_, _, value)
                    | MirEvaluate value -> valueTargets value
                    | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                    | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> [ target ]
                    | MirRegisterCleanup(_, MirIntrinsicCleanup(_, owner, MirSharedRelease)) ->
                        sharedCleanupTargets owner
                    | _ -> []

                let terminatorTargets =
                    function
                    | Some(MirInvoke(target, values, _, _))
                    | Some(MirInvokeNoPanic(target, values, _))
                    | Some(MirInvokePanic(target, values, _, _))
                    | Some(MirInvokeFailurePanic(target, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, target, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, target, values, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, target, values, _, _, _)) ->
                        target :: (values |> List.collect valueTargets)
                    | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                        (callable :: values) |> List.collect valueTargets
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirBranch(value, _, _))
                    | Some(MirTryResult(value, _, _, _, _)) -> valueTargets value
                    | Some(MirBoxCreate(payload, owner, values, _, _))
                    | Some(MirSystemBoxAllocate(payload, owner, values, _, _)) ->
                        storageCleanupTargets payload owner @ (values |> List.collect valueTargets)
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _))
                    | Some(MirCheckedBinary(left, _, right, _, _)) -> [ left; right ] |> List.collect valueTargets
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        [ receiver; index; value ] |> List.collect valueTargets
                    | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueTargets value
                    | _ -> []

                let instructionUsesNativeThread =
                    function
                    | MirStoreLocal(_, value)
                    | MirStoreField(_, _, value)
                    | MirEvaluate value -> valueUsesNativeThread value
                    | _ -> false

                let valuesUseNativeThread values =
                    values |> List.exists valueUsesNativeThread

                let terminatorUsesNativeThread =
                    function
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirBranch(value, _, _))
                    | Some(MirTryResult(value, _, _, _, _)) -> valueUsesNativeThread value
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> valuesUseNativeThread values
                    | Some(MirCallableInvoke(callable, values, _, _, _)) -> valuesUseNativeThread (callable :: values)
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _))
                    | Some(MirCheckedBinary(left, _, right, _, _)) -> valuesUseNativeThread [ left; right ]
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        valuesUseNativeThread [ receiver; index; value ]
                    | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueUsesNativeThread value
                    | _ -> false

                let selectedConformanceIds =
                    resolveInterfaceCalls
                        { generic with
                            Types = types
                            Functions = functions }
                    |> Result.toOption
                    |> Option.map (snd >> List.map _.ConformanceId >> Set.ofList)
                    |> Option.defaultValue Set.empty

                let conformances =
                    if noCode then
                        []
                    else
                        generic.Conformances
                        |> List.filter (fun conformance ->
                            conformance.Parameters.IsEmpty
                            || selectedConformanceIds.Contains conformance.ConformanceId)

                let retainedMetadataParameters =
                    [ yield!
                          generic.TypeTemplates
                          |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                      yield!
                          conformances
                          |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId)
                      yield!
                          generic.Interfaces
                          |> List.collect (fun interface' ->
                              interface'.SelfTypeId
                              :: ((interface'.Parameters |> List.map _.TypeId)
                                  @ (interface'.AssociatedTypes |> List.map fst)
                                  @ (interface'.AssociatedConsts |> List.map fst)
                                  @ (interface'.Methods
                                     |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))) ]
                    |> Set.ofList

                let rec retainedMetadataDependent visiting typeId =
                    retainedMetadataParameters.Contains typeId
                    || (not (Set.contains typeId visiting)
                        && (Map.tryFind typeId applicationsById
                            |> Option.exists (fun application ->
                                retainedMetadataParameters.Contains application.TemplateTypeId
                                || (application.Arguments
                                    |> List.exists (retainedMetadataDependent (Set.add typeId visiting))))))

                let dispositionTargets dispositions =
                    dispositions
                    |> List.collect snd
                    |> List.choose (function
                        | Discharged target
                        | Committed target -> Some target
                        | Returned
                        | Transferred _ -> None)

                let referencedFunctions =
                    [ yield!
                          functions
                          |> List.collect (fun function' ->
                              function'.Blocks
                              |> List.collect (fun block ->
                                  (block.Instructions |> List.collect instructionTargets)
                                  @ terminatorTargets block.Terminator))
                      yield! conformances |> List.collect _.MethodBindings |> List.map snd ]
                    |> HashSet

                let semanticThreadCarrier (function': MirFunction) =
                    match function'.ConcurrencyPrimitive with
                    | Some NativeThreadSpawn
                    | Some NativeThreadJoin
                    | Some NativeThreadScope
                    | Some NativeThreadScopeSpawn -> true
                    | _ -> false

                let functions =
                    functions
                    |> List.filter (fun function' ->
                        not (semanticThreadCarrier function')
                        || referencedFunctions.Contains function'.FunctionId)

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

                { generic with
                    Phase = Instantiated
                    Types = types |> List.filter concreteType
                    FixedArrays =
                        generic.FixedArrays
                        |> List.filter (fun array -> not (functionDependent Set.empty array.ElementTypeId))
                    Functions = functions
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
                            |> List.filter (fun application ->
                                if application.Concrete then
                                    not (functionDependent Set.empty application.TypeId)
                                else
                                    retainedMetadataDependent Set.empty application.TypeId)
                    FunctionTemplates = []
                    FunctionApplications =
                        generic.FunctionApplications
                        |> List.filter (fun application ->
                            application.Concrete
                            && dispatchApplicationTemplates.Contains application.TemplateFunctionId) }

            verifyEventEffectAuthority authority instantiated
            |> Result.bind (
                verifyUnchecked Instantiated builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
            )
            |> Result.map (fun verified -> MirBody(builtins, authority, verified)))

    let specialize body : Result<MirBody<SpecializedState>, string> =
        let (MirBody(builtins, authority, instantiated)) = body

        verifyEventEffectAuthority authority instantiated
        |> Result.bind (
            verifyUnchecked Instantiated builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
        )
        |> Result.bind (fun _ ->
            resolveInterfaceCalls instantiated
            |> Result.bind (fun (functions, selections) ->
                MirAsync.specialize
                    instantiated.Types
                    instantiated.ImportedFunctions
                    instantiated.Interfaces
                    functions
                |> Result.bind (fun functions ->
                    let erasedInterfaceIds =
                        instantiated.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

                    let compileTimeInterfaceTypes =
                        [ yield!
                              instantiated.Interfaces
                              |> List.filter (fun interface' ->
                                  not (erasedInterfaceIds.Contains interface'.InterfaceId))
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

                    let rec interfaceDependent visiting typeId =
                        compileTimeInterfaceTypes.Contains typeId
                        || (not (Set.contains typeId visiting)
                            && (Map.tryFind typeId applicationsById
                                |> Option.exists (fun application ->
                                    compileTimeInterfaceTypes.Contains application.TemplateTypeId
                                    || (application.Arguments
                                        |> List.exists (interfaceDependent (Set.add typeId visiting))))))

                    let specialized =
                        { instantiated with
                            Phase = Specialized
                            TypeConstructors = []
                            TypeApplications =
                                instantiated.TypeApplications
                                |> List.filter (fun application ->
                                    not (interfaceDependent Set.empty application.TypeId))
                            FixedArrays =
                                instantiated.FixedArrays
                                |> List.filter (fun array -> not (interfaceDependent Set.empty array.ElementTypeId))
                            Interfaces =
                                instantiated.Interfaces
                                |> List.filter (fun interface' -> erasedInterfaceIds.Contains interface'.InterfaceId)
                            Conformances =
                                instantiated.Conformances
                                |> List.filter (fun conformance ->
                                    erasedInterfaceIds.Contains conformance.InterfaceId)
                            SpecializationSelections = selections
                            OpaqueInterfaces = []
                            FunctionApplications = []
                            Functions = functions }

                    verifyEventEffectAuthority authority specialized
                    |> Result.bind (
                        verifyUnchecked
                            Specialized
                            builtins
                            authority.ConcurrencyPrimitives
                            authority.ConcurrencySignatures
                    )
                    |> Result.map (fun verified -> MirBody(builtins, authority, verified)))))

    let primitive (MirBody(builtins, authority, body)) : Result<MirBody<PrimitiveState>, string> =
        verifyEventEffectAuthority authority body
        |> Result.bind (
            verifyUnchecked Specialized builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
        )
        |> Result.bind (fun _ ->
            let definitions =
                body.Types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let rec ownsStorage visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId definitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> ownsStorage (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> ownsStorage (Set.add typeId visiting) field.Type)
                    | None ->
                        fixedArrays
                        |> Map.tryFind typeId
                        |> Option.exists (fun array -> ownsStorage (Set.add typeId visiting) array.ElementTypeId)

            let boxTypes =
                (body.Types |> List.map _.TypeId) @ (body.FixedArrays |> List.map _.TypeId)
                |> List.filter (ownsStorage Set.empty)
                |> Set.ofList

            let retirements available (value: MirValue) =
                let rec visit available (value: MirValue) =
                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                    | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                        Set.remove local available
                    | MirTransfer(_, _, nested) -> visit available nested
                    | MirOpaquePack(_, nested) -> visit available nested
                    | MirErasedPack(_, _, nested) -> visit available nested
                    | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                    | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                        Set.remove local available
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> visit available nested
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirSumCase(_, _, values) -> List.fold visit available values
                    | MirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> List.fold visit available
                    | MirBinary(left, _, right) -> visit (visit available left) right
                    | MirProduct(_, values) -> values |> List.map snd |> List.fold visit available
                    | MirFixedArrayValue values -> values |> List.fold visit available
                    | MirFixedArrayRepeat(value, _) -> visit available value
                    | _ -> available

                visit available value

            let retireArguments available arguments =
                arguments |> List.fold retirements available

            let expandDefers (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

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

                let rec rewriteValue preserveTransfers stack (value: MirValue) =
                    let rewriteMany stack (values: MirValue list) =
                        values
                        |> List.fold
                            (fun (stack, values) value ->
                                let stack, value = rewriteValue preserveTransfers stack value
                                stack, value :: values)
                            (stack, [])
                        |> fun (stack, values) -> stack, List.rev values

                    let rewriteArguments stack (arguments: MirValue list) =
                        arguments
                        |> List.fold
                            (fun (stack, values) (argument: MirValue) ->
                                match argument.Kind with
                                | MirPass(index, mode, retires, cleanup, passed) ->
                                    let stack, passed = rewriteValue false stack passed
                                    let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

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
                    | MirInterfaceCall(subject, interfaceId, target, arguments) ->
                        let stack, arguments = rewriteArguments stack arguments

                        stack,
                        { value with
                            Kind = MirInterfaceCall(subject, interfaceId, target, arguments) }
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
                        let stack, nested = rewriteValue preserveTransfers stack nested
                        let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

                        stack,
                        { value with
                            Kind = MirPass(index, mode, retires, None, nested) }
                    | MirAwait nested ->
                        let stack, nested = rewriteValue preserveTransfers stack nested
                        stack, { value with Kind = MirAwait nested }
                    | MirUnary((MirListIntoIter | MirSmallListIntoIter | MirSharedRelease | MirWeakRelease as operation),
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
                    | MirCasePayload(nested, caseId, fieldId) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested

                        stack,
                        { value with
                            Kind = MirCasePayload(nested, caseId, fieldId) }
                    | MirSumCase(typeId, caseId, values) ->
                        let stack, values = rewriteMany stack values

                        stack,
                        { value with
                            Kind = MirSumCase(typeId, caseId, values) }
                    | MirClosedThunk(target, captures, resultType, failureType) ->
                        let stack, captures =
                            captures
                            |> List.fold
                                (fun (stack, captures) (field, capture) ->
                                    let stack, capture = rewriteValue true stack capture
                                    stack, (field, capture) :: captures)
                                (stack, [])

                        stack,
                        { value with
                            Kind = MirClosedThunk(target, List.rev captures, resultType, failureType) }
                    | MirBinary(left, MirListAddReserved, right) ->
                        let stack, left = rewriteValue false stack left
                        let stack, right = rewriteValue true stack right

                        stack,
                        { value with
                            Kind = MirBinary(left, MirListAddReserved, right) }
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
                                    let stack, value = rewriteValue preserveTransfers stack value
                                    stack, (field, value) :: fields)
                                (stack, [])

                        stack,
                        { value with
                            Kind = MirProduct(typeId, List.rev fields) }
                    | MirFixedArrayValue values ->
                        let stack, values = rewriteMany stack values

                        stack,
                        { value with
                            Kind = MirFixedArrayValue values }
                    | MirFixedArrayRepeat(item, length) ->
                        let stack, item = rewriteValue preserveTransfers stack item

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
                    | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure))
                    | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic))
                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                          interfaceId,
                                                          target,
                                                          arguments,
                                                          success,
                                                          failure,
                                                          panic)) ->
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
                                panic
                            )
                        )
                    | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure)) ->
                        let stack, arguments = rewriteStorageArguments stack boxType arguments
                        stack, Some(MirBoxCreate(payloadType, boxType, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) ->
                        let stack, arguments = rewriteStorageArguments stack boxType arguments
                        stack, Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure))
                    | Some(MirListReserve(receiver, additional, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, additional = rewriteValue false stack additional
                        stack, Some(MirListReserve(receiver, additional, success, failure))
                    | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, additional = rewriteValue false stack additional
                        stack, Some(MirSystemListReserve(receiver, additional, success, failure))
                    | Some(MirSmallListAdd(receiver, added, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, added = rewriteValue true stack added
                        stack, Some(MirSmallListAdd(receiver, added, success, failure))
                    | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, index = rewriteValue false stack index
                        let stack, value = rewriteValue true stack value
                        stack, Some(MirSmallListSet(receiver, index, value, success, failure))
                    | Some(MirCheckedBinary(left, operation, right, success, panic)) ->
                        let stack, left = rewriteValue false stack left
                        let stack, right = rewriteValue false stack right
                        stack, Some(MirCheckedBinary(left, operation, right, success, panic))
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

                                instructions.Add(
                                    MirEvaluate
                                        { Kind =
                                            MirUnary(
                                                operation,
                                                { Kind = MirTransfer(true, None, owner)
                                                  Type = ownerType }
                                            )
                                          Type = builtins.Unit }
                                )

                        for instruction in block.Instructions do
                            match instruction with
                            | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                            | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                                for cleanupId in cleanupIds do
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
                            | MirStoreLocal(local, value) ->
                                let next, value = rewriteValue true stack value
                                stack <- next
                                instructions.Add(MirStoreLocal(local, value))
                            | MirStoreField(local, path, value) ->
                                let next, value = rewriteValue false stack value
                                stack <- next
                                instructions.Add(MirStoreField(local, path, value))
                            | MirEvaluate value ->
                                let preserveTransfer =
                                    match value.Kind with
                                    | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
                                    | _ -> false

                                let next, value = rewriteValue preserveTransfer stack value
                                stack <- next
                                instructions.Add(MirEvaluate value)
                            | MirRetireLocal _ as retirement -> instructions.Add retirement
                            | other -> instructions.Add other

                        let nextStack, terminator = rewriteTerminator stack block.Terminator
                        stack <- nextStack

                        match terminator with
                        | Some(MirReturn _) when not stack.IsEmpty ->
                            problem <- Some "MIR049 return bypasses active defer"
                        | Some(MirFail _)
                        | Some MirPanic ->
                            while not stack.IsEmpty do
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
                            | Some(MirInterfaceInvoke(_, _, _, _, success, failure))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirListReserve(_, _, success, failure))
                            | Some(MirSystemListReserve(_, _, success, failure))
                            | Some(MirSmallListAdd(_, _, success, failure))
                            | Some(MirSmallListSet(_, _, _, success, failure))
                            | Some(MirCheckedBinary(_, _, _, success, failure))
                            | Some(MirCheckedRefCount(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic)) ->
                                [ success; failure; panic ]
                            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                                success :: (failure |> Option.toList) @ (panic |> Option.toList)
                            | Some(MirGoto target) -> [ target ]
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack)

                processSeed function'.Blocks.Head.Id

                for block in function'.Blocks do
                    processSeed block.Id

                match problem with
                | Some value -> Error value
                | None ->
                    Ok
                        { function' with
                            Blocks = function'.Blocks |> List.map (fun block -> rewritten[block.Id]) }

            let addReclaims (function': MirFunction) =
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

                let incoming = Dictionary<BlockId, Set<LocalId>>()
                let beforeTerminator = Dictionary<BlockId, Set<LocalId>>()
                let queue = Queue<BlockId>()
                let entry = function'.Blocks.Head.Id

                incoming[entry] <-
                    function'.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Mode = Take && boxTypes.Contains parameter.Type then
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
                    let block = blocks[queue.Dequeue()]
                    let mutable available = incoming[block.Id]

                    for instruction in block.Instructions do
                        match instruction with
                        | MirDeclareLocal(local, _, _) -> available <- Set.remove local available
                        | MirStoreLocal(local, value) ->
                            available <- retirements available value

                            if Map.tryFind local localTypes |> Option.exists boxTypes.Contains then
                                available <- Set.add local available
                        | MirStoreField(_, _, value) -> available <- retirements available value
                        | MirEvaluate value -> available <- retirements available value
                        | MirRetireLocal(local, _) -> available <- Set.remove local available
                        | MirStorageReclaim(local, _) -> available <- Set.remove local available
                        | MirRegisterCleanup _
                        | MirSuspendPoint _
                        | MirRunCleanups _ -> ()

                    beforeTerminator[block.Id] <- available

                    let propagate targets value =
                        let next = retirements available value
                        targets |> List.iter (fun target -> merge target next)

                    match block.Terminator with
                    | Some(MirInvoke(_, arguments, success, failure))
                    | Some(MirBoxCreate(_, _, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(_, _, arguments, success, failure)) ->
                        let next = retireArguments available arguments
                        [ success; failure ] |> List.iter (fun target -> merge target next)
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
                    | Some(MirCheckedBinary(left, _, right, success, panic)) ->
                        let next = retirements (retirements available left) right
                        [ success; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirCheckedRefCount(_, operand, _, success, panic)) ->
                        let next = retirements available operand
                        [ success; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirInvokeNoPanic(_, arguments, success)) ->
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

                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            match block.Terminator with
                            | Some(MirReturn value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                let available =
                                    match value.Kind with
                                    | MirLoadLocal local when boxTypes.Contains value.Type ->
                                        Set.remove local available
                                    | _ -> available

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some(MirFail value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                let available =
                                    match value.Kind with
                                    | MirLoadLocal local when boxTypes.Contains value.Type ->
                                        Set.remove local available
                                    | _ -> available

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirPanic ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if beforeTerminator[block.Id].Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some(MirGoto target) ->
                                let retained = incoming[target]

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if
                                                   beforeTerminator[block.Id].Contains local
                                                   && not (retained.Contains local)
                                               then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirTrap -> block
                            | _ -> block) }

            let specializedFunctions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        block.Terminator
                                        |> Option.map (function
                                            | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                                                MirSystemBoxAllocate(
                                                    payloadType,
                                                    boxType,
                                                    arguments,
                                                    success,
                                                    failure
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
                let primitive =
                    { body with
                        Phase = Primitive
                        Functions = functions |> List.rev |> List.map addReclaims |> MirAsync.primitive }

                verifyEventEffectAuthority authority primitive
                |> Result.bind (
                    verifyUnchecked Primitive builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
                )
                |> Result.map (fun verified -> MirBody(builtins, authority, verified))))

    let codegenReady (MirBody(builtins, authority, body)) =
        verifyEventEffectAuthority authority body
        |> Result.bind (
            verifyUnchecked Primitive builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
        )
        |> Result.bind (fun _ ->
            let ready =
                { body with
                    Phase = CodegenReady
                    Functions =
                        body.Functions
                        |> List.map (fun function' ->
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirRetireLocal(local, typeId) ->
                                                        MirEvaluate
                                                            { Kind =
                                                                MirTransfer(
                                                                    true,
                                                                    None,
                                                                    { Kind = MirLoadLocal local
                                                                      Type = typeId }
                                                                )
                                                              Type = typeId }
                                                    | instruction -> instruction) }) }) }

            verifyEventEffectAuthority authority ready
            |> Result.bind (
                verifyUnchecked CodegenReady builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
            )
            |> Result.map (fun verified -> VerifiedCodegenReady(MirBody(builtins, authority, verified))))

    let value (VerifiedCodegenReady(MirBody(_, _, body))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _))) = builtins
    let nativeThreadTemplates (VerifiedCodegenReady(MirBody(_, authority, _))) = authority.NativeThreadTemplates

    let fingerprint (MirBody(_, authority, body)) =
        ContentHash.ofString (sprintf "%A\n%A" authority body)

    let verifiedFingerprint (VerifiedCodegenReady(MirBody(_, authority, body))) =
        ContentHash.ofString (sprintf "%A\n%A" authority body)

    let dump (VerifiedCodegenReady(MirBody(_, _, body))) =
        let value (value: MirValue) = sprintf "%A" value.Kind

        let terminator =
            function
            | Some(MirReturn result) -> $"return {value result}"
            | Some(MirFail result) -> $"fail {value result}"
            | Some(MirInvoke(target, _, success, failure)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInvokeNoPanic(target, _, success)) ->
                $"invoke-no-panic func#{FunctionId.value target} bb{BlockId.value success}"
            | Some(MirInvokePanic(target, _, success, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                "callable-invoke bb"
                + string (BlockId.value success)
                + (failure
                   |> Option.map (fun block -> " fail bb" + string (BlockId.value block))
                   |> Option.defaultValue "")
                + (panic
                   |> Option.map (fun block -> " panic bb" + string (BlockId.value block))
                   |> Option.defaultValue "")
            | Some(MirInterfaceInvoke(_, _, target, _, success, failure)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInterfaceInvokePanic(_, _, target, _, success, panic)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, success, failure, panic)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirBoxCreate(_, _, _, success, failure)) ->
                $"box-create bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemBoxAllocate(_, _, _, success, failure)) ->
                $"system-box-allocate bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirListReserve(_, _, success, failure)) ->
                $"list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemListReserve(_, _, success, failure)) ->
                $"system-list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListAdd(_, _, success, failure)) ->
                $"small-list-add bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListSet(_, _, _, success, failure)) ->
                $"small-list-set bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirCheckedBinary(_, operation, _, success, panic)) ->
                $"checked-{operation} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirCheckedRefCount(operation, _, _, success, panic)) ->
                $"checked-{operation} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirTryResult(_, _, success, _, failure)) ->
                $"try-result bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some MirPanic -> "panic"
            | Some MirTrap -> "trap"
            | Some(MirGoto target) -> $"goto bb{BlockId.value target}"
            | Some(MirBranch(condition, yes, no)) ->
                $"branch {value condition} bb{BlockId.value yes} bb{BlockId.value no}"
            | Some MirUnreachable -> "unreachable"
            | None -> "invalid"

        let functions =
            body.Functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block -> $"bb{BlockId.value block.Id}: {terminator block.Terminator}")
                    |> String.concat "\n" in

                $"func#{FunctionId.value function'.FunctionId}\n{blocks}\n")
            |> String.concat ""

        $"mir CodegenReady {body.ModuleName}\n{functions}"
