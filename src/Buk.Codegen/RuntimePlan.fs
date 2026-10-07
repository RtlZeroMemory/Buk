// What this file is:
// RuntimePlan owns physical runtime and async plan assembly.
// What it does:
// Plans layouts, option/host carriers, frame fields, cancellation and ABI digests,
// and validates the executable runtime programs before returning the raw plan.
// Why and how:
// Verified MIR and the existing layout/ABI plans provide semantic identities and
// sizes. Checked arithmetic and normalized digest traversal remain local to this
// operation. Program construction and independent checking have separate earlier
// owners; the single typed failure catch preserves the existing error boundary.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module RuntimePlan =
    let schemaVersion = "buk.runtime-plan.v1"
    let compilerCohort = ProjectionCohort.current
    let frameAlignment = 16

    let allocation =
        { FrameBaseAlignment = frameAlignment
          AlignmentSlack = frameAlignment - 1 }

    let completion =
        { Success = 0uy
          Failure = 1uy
          Panic = 2uy }

    let schedulerPolicy =
        { Workers = SingleWorkerNonReentrant
          FramePool = IntrusiveFreeList
          ReadyQueue = BoundedFifo
          PendingTerminal = 255uy
          CapacityTerminal = 4uy
          FrameSlotsExhausted = 0uy
          FrameTooLarge = 1uy
          TrapOnStall = true }

    let entryAbi parameters =
        { InitializerParameters =
            [ RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeI32
              RuntimeI32
              RuntimePointer
              RuntimePointer ]
            @ parameters
          InitializerResult = RuntimeI64
          InitializerQueryMode = NullFrameReturnsRequiredSize
          ResumeParameters = [ RuntimePointer; RuntimePointer ]
          ResumeResult = RuntimeVoid
          CancelParameters = [ RuntimePointer; RuntimePointer ]
          CancelResult = RuntimeVoid
          CallingConvention = BukContinuationCallingConvention
          Linkage = DigestBoundCompanionLinkage }

    let private alignUp value alignment =
        if alignment <= 0 || value > Int32.MaxValue - (alignment - 1) then
            raise (RuntimePlanFailure "ABI019 runtime-plan layout arithmetic overflow")
        else
            (value + alignment - 1) / alignment * alignment

    let private checkedAdd left right =
        if left < 0 || right < 0 || left > Int32.MaxValue - right then
            raise (RuntimePlanFailure "ABI019 runtime-plan layout arithmetic overflow")
        else
            left + right

    let private digest (text: string) =
        text
        |> System.Text.Encoding.UTF8.GetBytes
        |> System.Security.Cryptography.SHA256.HashData
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    /// The physical capture environment of a structured child's closed work: a Look or
    /// Change capture is the captured place's address, any other capture is its value.
    /// The slot plan and the backend's fit check both read it, so they cannot disagree.
    let structuredCaptureEnvironment (captures: (FieldId * MirValue) list) =
        captures
        |> List.map (fun (_, capture) ->
            match capture.Kind with
            | MirPass(_, (Look | Change), _, _, _) -> RuntimePointer
            | MirPass(_, _, _, _, passed) -> RuntimeValue passed.Type
            | _ -> raise (RuntimePlanFailure "ABI016 structured child capture has no passing mode"))
        |> RuntimeStruct

    /// Every structured child start with closed work in the body, as its scope type and
    /// captures, in evaluation order. A start is found wherever its value is nested:
    /// `Handle(take scope.Spawn(...))` makes it an argument of a terminator, not an
    /// instruction root.
    let private structuredChildStarts (body: UncheckedMir) =
        let starts = ResizeArray<TypeId * (FieldId * MirValue) list>()
        let pending = Stack<MirValue>()

        let collect (root: MirValue) =
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirBinary(scope, MirStructuredChildStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    starts.Add(scope.Type, captures)
                | _ -> ()

                Pipeline.valueChildren value |> List.rev |> List.iter pending.Push

        for function' in body.Functions do
            for block in function'.Blocks do
                block.Instructions |> List.collect MirInstruction.values |> List.iter collect
                MirTerminator.blockValues block.Terminator |> List.iter collect

        List.ofSeq starts

    let private planUnchecked (target: TargetIdentity) (layout: LayoutPlan) (abi: AbiPlan) (mir: VerifiedCodegenReady) =
        if
            target.Triple <> "x86_64-pc-windows-msvc"
            && target.Triple <> "x86_64-unknown-linux-gnu"
        then
            raise (RuntimePlanFailure "ABI023 runtime plans currently require an admitted 64-bit target")

        let body = Pipeline.value mir
        let builtins = Pipeline.builtins mir

        let exits =
            abi.FunctionExits |> List.map (fun item -> item.FunctionId, item) |> Map.ofList

        let layouts =
            layout.Types
            |> List.map (fun item -> item.TypeId, (item.Size, item.Alignment))
            |> Map.ofList

        let valueLayout typeId =
            ValueLayout.tryBuiltin target builtins typeId
            |> Result.defaultWith (fun error -> raise (RuntimePlanFailure error))
            |> Option.defaultWith (fun () ->
                Map.tryFind typeId layouts
                |> Option.defaultWith (fun () ->
                    raise (RuntimePlanFailure "ABI002 runtime layout references an unknown type")))

        let rec physicalLayout =
            function
            | RuntimeVoid -> 0, 1
            | RuntimeBool -> 1, 1
            | RuntimeByte -> 1, 1
            | RuntimeI32 -> 4, 4
            | RuntimeI64
            | RuntimePointer -> 8, 8
            | RuntimeBytes size -> size, 1
            | RuntimeArray(element, count) ->
                if count < 0 then
                    raise (RuntimePlanFailure "ABI019 runtime-plan array count is negative")

                // Zero-length arrays still impose their element alignment. They
                // are the existing structured slot/header alignment carriers.
                let elementSize, alignment = physicalLayout element
                let stride = alignUp elementSize alignment

                if count > 0 && stride > Int32.MaxValue / count then
                    raise (RuntimePlanFailure "ABI019 runtime-plan layout arithmetic overflow")

                stride * count, alignment
            | RuntimeValue typeId -> valueLayout typeId
            | RuntimeFunctionExit functionId ->
                let exit = Map.find functionId exits

                RuntimeStruct
                    [ yield (if exit.TagBits = 8 then RuntimeByte else RuntimeBool)
                      yield RuntimeValue exit.SuccessType
                      yield! exit.FailureType |> Option.map RuntimeValue |> Option.toList ]
                |> physicalLayout
            | RuntimeStruct fields ->
                let size, alignment, _ = physicalFields fields
                size, alignment
            | RuntimeOverlay(size, alternatives) ->
                let layouts = alternatives |> List.map physicalLayout
                let alignment = layouts |> List.map snd |> List.max

                if layouts |> List.exists (fst >> (<) size) then
                    raise (RuntimePlanFailure "ABI019 runtime overlay is smaller than an alternative")

                alignUp size alignment, alignment

        and physicalFields types =
            ((0, 1, []), types)
            ||> List.fold (fun (offset, maximumAlignment, planned) physicalType ->
                let size, alignment = physicalLayout physicalType
                let offset = alignUp offset alignment

                checkedAdd offset size,
                max maximumAlignment alignment,
                { Index = uint32 planned.Length
                  Offset = offset
                  Size = size
                  Alignment = alignment
                  Type = physicalType }
                :: planned)
            |> fun (size, alignment, planned) -> alignUp size alignment, alignment, List.rev planned

        // Each start's capture environment is part of its scope's slot storage, because
        // the backend writes the environment into the slot.
        let childStarts = structuredChildStarts body

        let structuredSlots =
            match abi.NativeThread with
            | None -> Map.empty
            | Some native ->
                native.StructuredScopeOwners
                |> Map.map (fun scopeType shape ->
                    let work = Map.tryFind scopeType native.StructuredWork |> Option.map fst

                    let environment =
                        RuntimeStruct(
                            [ RuntimeValue shape.Outcome.OutcomeType ]
                            @ (work |> Option.map RuntimeValue |> Option.toList)
                        )

                    let captureEnvironments =
                        childStarts
                        |> List.filter (fun (candidateScope, _) -> candidateScope = scopeType)
                        |> List.map (snd >> structuredCaptureEnvironment)

                    let captureBytes =
                        captureEnvironments |> List.map (physicalLayout >> fst) |> List.fold max 0

                    let captureStorage =
                        RuntimeStruct(
                            (captureEnvironments
                             |> List.map (fun environment -> RuntimeArray(environment, 0)))
                            @ [ RuntimeArray(RuntimeByte, captureBytes) ]
                        )

                    let slotTypes =
                        [ RuntimeI32
                          RuntimeValue native.NativeHandleType
                          RuntimeArray(environment, 0)
                          environment
                          captureStorage ]

                    let slot = RuntimeStruct slotTypes
                    let slotSize, slotAlignment, slotFields = physicalFields slotTypes
                    let headerTypes = [ RuntimePointer; RuntimeArray(slot, 0) ]
                    let header = RuntimeStruct headerTypes
                    let headerSize, headerAlignment, headerFields = physicalFields headerTypes
                    let eventSize, eventAlignment = valueLayout shape.EventType

                    { ScopeType = scopeType
                      OutcomeType = shape.Outcome.OutcomeType
                      WorkType = work
                      Environment = environment
                      CaptureEnvironments = captureEnvironments
                      CaptureBytes = captureBytes
                      Slot = slot
                      SlotFields = slotFields
                      SlotSize = slotSize
                      SlotAlignment = slotAlignment
                      Header = header
                      HeaderFields = headerFields
                      HeaderSize = headerSize
                      HeaderAlignment = headerAlignment
                      EventType = shape.EventType
                      EventSize = eventSize
                      EventAlignment = eventAlignment
                      StateIndex = 0u
                      NativeIndex = 1u
                      EnvironmentIndex = 3u
                      CaptureIndex = 4u
                      HeaderEventsIndex = 0u
                      HeaderSlotsIndex = 1u
                      OutcomeIndex = 0u
                      WorkIndex = 1u })

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let definition typeId =
            Map.tryFind typeId definitions
            |> Option.defaultWith (fun () ->
                raise (RuntimePlanFailure "ABI016 runtime scope references an unknown type"))

        let oneField (case': MirCaseDefinition) =
            match case'.Fields with
            | [ field ] -> field
            | _ -> raise (RuntimePlanFailure "ABI016 runtime scope case payload is malformed")

        let uses roots =
            let pending = Stack<MirValue>()
            let plans = ResizeArray<_>()
            roots |> List.iter pending.Push

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirBinary(scope, MirScopeSpawn primitive, { Kind = MirClosedThunk _ }) ->
                    let capacity, accepted =
                        match (definition scope.Type).Fields with
                        | [ _; capacity; accepted ] -> capacity, accepted
                        | _ -> raise (RuntimePlanFailure "ABI016 runtime scope has invalid storage")

                    let started, capacityCase =
                        match (definition value.Type).Cases with
                        | [ started; capacity ] -> started, capacity
                        | _ -> raise (RuntimePlanFailure "ABI016 runtime scope spawn has invalid cases")

                    let startedField = oneField started
                    let child = definition startedField.Type

                    let outcomeType =
                        match child.Kind with
                        | MirOpaque representation -> representation
                        | _ -> raise (RuntimePlanFailure "ABI016 runtime scope child is not opaque")

                    let completed, failed, panicked =
                        match (definition outcomeType).Cases with
                        | completed :: failed :: _ :: panicked :: _ -> completed, failed, panicked
                        | _ -> raise (RuntimePlanFailure "ABI016 runtime scope outcome has invalid cases")

                    let childField =
                        match child.Fields with
                        | [ field ] -> field
                        | _ -> raise (RuntimePlanFailure "ABI016 runtime scope child representation is malformed")

                    plans.Add(
                        (scope.Type, value.Type, primitive),
                        { CapacityField = capacity.FieldId
                          AcceptedField = accepted.FieldId
                          StartedCase = started.CaseId
                          StartedField = startedField.FieldId
                          CapacityCase = capacityCase.CaseId
                          CapacityWorkField = (oneField capacityCase).FieldId
                          ChildType = child.TypeId
                          ChildOutcomeField = childField.FieldId
                          OutcomeType = outcomeType
                          CompletedCase = completed.CaseId
                          CompletedField = (oneField completed).FieldId
                          FailedCase = failed.CaseId
                          FailedField = (oneField failed).FieldId
                          PanickedCase = panicked.CaseId
                          PanickedField = (oneField panicked).FieldId
                          PanicReportType = (oneField panicked).Type }
                    )
                | _ -> ()

                Pipeline.valueChildren value |> List.iter pending.Push

            List.ofSeq plans

        let runtimeScopes =
            body.Functions
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    let instruction =
                        function
                        | MirSnapshotLocal(_, value)
                        | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> uses [ value ]
                        | _ -> []

                    let terminator =
                        function
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirBranch(value, _, _))
                        | Some(MirTryResult(value, _, _, _, _)) -> uses [ value ]
                        | Some(MirInvoke(_, values, _, _))
                        | Some(MirInvokeNoPanic(_, values, _))
                        | Some(MirInvokePanic(_, values, _, _))
                        | Some(MirInvokeFailurePanic(_, values, _, _, _))
                        | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                        | Some(MirBoxCreate(_, _, values, _, _, _))
                        | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> uses values
                        | Some(MirCallableInvoke(callable, values, _, _, _)) -> uses (callable :: values)
                        | Some(MirListReserve(left, right, _, _))
                        | Some(MirSystemListReserve(left, right, _, _))
                        | Some(MirSmallListAdd(left, right, _, _))
                        | Some(MirCheckedBinary(left, _, right, _, _, _)) -> uses [ left; right ]
                        | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                            uses ([ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList))
                        | Some(MirSmallListSet(receiver, index, value, _, _)) -> uses [ receiver; index; value ]
                        | Some(MirCheckedRefCount(_, value, _, _, _)) -> uses [ value ]
                        | _ -> []

                    (block.Instructions |> List.collect instruction) @ terminator block.Terminator))

            |> Map.ofList

        let headerRoles =
            [ FrameOccupied
              ResumeState
              ResumeEntry
              CancelEntry
              ParentFrame
              ParentSuccessState
              ParentFailureState
              ParentPanicState
              SuccessDestination
              FailureDestination
              ChildFrame
              PendingState
              CancellationRequested
              QueueMembership ]

        let headerTypes =
            [ RuntimeByte
              RuntimeI32
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeI32
              RuntimeI32
              RuntimePointer
              RuntimePointer
              RuntimePointer
              RuntimeI32
              RuntimeByte
              RuntimeByte ]

        let _, headerAlignment, headerFields = physicalFields headerTypes

        let header =
            List.zip headerRoles headerFields
            |> List.map (fun (role, field) -> ({ Role = role; Field = field }: RuntimeHeaderField))

        let freeLink =
            { Index = 0u
              Offset = 8
              Size = 8
              Alignment = 8
              Type = RuntimeI64 }

        let schedulerRoles =
            [ FramePool
              FrameCapacity
              FrameStride
              ReadyQueue
              QueueCapacity
              QueueHead
              QueueTail
              QueueCount
              RootTerminalTag
              CapacityKind
              CancelRequested
              FreeHead ]

        let _, _, schedulerFields =
            physicalFields
                [ RuntimePointer
                  RuntimeI64
                  RuntimeI64
                  RuntimePointer
                  RuntimeI64
                  RuntimeI64
                  RuntimeI64
                  RuntimeI64
                  RuntimeByte
                  RuntimeByte
                  RuntimeByte
                  RuntimeI64 ]

        let scheduler =
            List.zip schedulerRoles schedulerFields
            |> List.map (fun (role, field) -> ({ Role = role; Field = field }: RuntimeSchedulerField))

        let functions =
            body.Functions |> List.map (fun item -> item.FunctionId, item) |> Map.ofList

        let types = body.Types |> List.map (fun item -> item.TypeId, item) |> Map.ofList

        let representedAsI32 typeId =
            typeId = builtins.I32
            || (match Map.tryFind typeId types with
                | Some { Kind = MirOpaque representation } -> representation = builtins.I32
                | _ -> false)

        let fixedArrays =
            body.FixedArrays |> List.map (fun item -> item.TypeId, item) |> Map.ofList

        let interfaces =
            body.Interfaces |> List.map (fun item -> item.InterfaceId, item) |> Map.ofList

        let optionCarriers =
            body.AuthenticatedTypes
            |> Map.tryFind OptionType
            |> Option.map (fun optionTemplate ->
                body.TypeApplications
                |> List.filter (fun application -> application.TemplateTypeId = optionTemplate)
                |> List.map (fun application ->
                    match
                        application.Arguments,
                        Map.tryFind application.TypeId types,
                        Map.tryFind application.TypeId body.OptionRoles
                    with
                    | [ payload ], Some { Kind = MirUnion; Cases = cases }, Some roles when
                        roles.TypeId = application.TypeId && cases.Length = 2
                        ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        match Map.tryFind roles.NoneCase byId, Map.tryFind roles.SomeCase byId with
                        | Some none, Some some when
                            byId.Count = 2
                            && roles.NoneCase <> roles.SomeCase
                            && none.Fields.IsEmpty
                            && (match some.Fields with
                                | [ field ] -> field.FieldId = roles.SomeField && field.Type = payload
                                | _ -> false)
                            ->
                            application.TypeId,
                            { TypeId = application.TypeId
                              PayloadType = payload
                              NoneCase = roles.NoneCase
                              SomeCase = roles.SomeCase
                              SomeField = roles.SomeField }
                        | _ ->
                            raise (
                                RuntimePlanFailure
                                    $"ABI021 authenticated Option application #{TypeId.value application.TypeId} has an invalid carrier"
                            )
                    | _ ->
                        raise (
                            RuntimePlanFailure
                                $"ABI021 authenticated Option application #{TypeId.value application.TypeId} has an invalid carrier"
                        ))
                |> Map.ofList)
            |> Option.defaultValue Map.empty

        let runtimeHosts =
            body.Functions
            |> List.filter (fun function' -> function'.ConcurrencyPrimitive = Some RuntimeHostEntry)
            |> List.map (fun function' ->
                let invalid detail =
                    raise (
                        RuntimePlanFailure
                            $"ABI020 RuntimeHost function #{FunctionId.value function'.FunctionId} {detail}"
                    )

                if function'.Parameters.Length <> 4 then
                    invalid "does not have the authenticated four-parameter contract"

                let semanticRoles =
                    function'.RuntimeHostRoles
                    |> Option.defaultWith (fun () -> invalid "does not have authenticated semantic roles")

                let configParameter = function'.Parameters[0]
                let bodyParameter = function'.Parameters[1]

                let bodyDischargeParameter =
                    function'.Parameters
                    |> List.filter (fun parameter -> parameter.Role = UsingCapability)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not have one body-discharge capability")

                let storageParameter =
                    function'.Parameters
                    |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not have one storage destination")

                let localTypes =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                        | _ -> None)
                    |> Map.ofList

                // Selection is already sealed by MIR specialization. Match the exact
                // policy witness and Take-body contract, never a closure of similar shape.
                let dischargeLocal, dischargeTarget =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirSnapshotLocal(local,
                                           { Type = addressType
                                             Kind = MirFunctionAddress target })
                        | (MirInitializeLocal(local,
                                              { Type = addressType
                                                Kind = MirFunctionAddress target }) | MirStoreLocal(local,
                                                                                                    { Type = addressType
                                                                                                      Kind = MirFunctionAddress target })) when
                            addressType = builtins.USize
                            && Map.tryFind local localTypes = Some builtins.USize
                            ->
                            let signature =
                                match Map.tryFind target functions with
                                | Some selected ->
                                    Some(
                                        selected.Parameters |> List.map _.Mode,
                                        selected.Parameters |> List.map _.Type,
                                        selected.ResultType,
                                        selected.FailureType,
                                        selected.NoAlloc,
                                        selected.Execution
                                    )
                                | None ->
                                    body.ImportedFunctions
                                    |> List.tryFind (fun selected -> selected.FunctionId = target)
                                    |> Option.map (fun selected ->
                                        selected.ParameterModes,
                                        selected.ParameterTypes,
                                        selected.ResultType,
                                        selected.FailureType,
                                        selected.NoAlloc,
                                        selected.Execution)

                            let selectedPolicy =
                                body.SpecializationSelections
                                |> List.exists (fun selection ->
                                    selection.SubjectTypeId = bodyDischargeParameter.Type
                                    && selection.BoundFunctionId = target
                                    && Some selection.InterfaceId = Map.tryFind
                                        DischargeProtocol
                                        body.AuthenticatedProtocols)

                            if
                                selectedPolicy
                                && signature = Some(
                                    [ Take ],
                                    [ bodyParameter.Type ],
                                    builtins.Unit,
                                    None,
                                    true,
                                    Direct
                                )
                            then
                                Some(local, target)
                            else
                                None
                        | _ -> None)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () ->
                        invalid "does not define one exact rejected-body discharge policy")

                let dischargeType = builtins.USize

                let bodyContract =
                    match Map.tryFind bodyParameter.Type types with
                    | Some { Kind = MirCallable contract } -> contract
                    | _ -> invalid "body parameter is not callable"

                let bodyInvokeBlock, bodySuccessBlock, bodyFailureBlock, bodyPanicBlock =
                    let rec isBodyParameter (value: MirValue) =
                        match value.Kind with
                        | MirLoadLocal local -> local = bodyParameter.LocalId
                        | MirTransfer(_, _, nested)
                        | MirPass(_, _, _, _, nested) -> isBodyParameter nested
                        | _ -> false

                    function'.Blocks
                    |> List.choose (fun block ->
                        match block.Terminator with
                        | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) when
                            callable.Type = bodyParameter.Type
                            && isBodyParameter callable
                            && arguments.Length = bodyContract.ParameterTypes.Length
                            ->
                            Some(block.Id, success, failure, panic)
                        | _ -> None)
                    |> List.tryExactlyOne
                    |> Option.defaultWith (fun () -> invalid "does not contain one exact suspending body invocation")

                let configRepresentationType, configRepresentationField, configFields =
                    match Map.tryFind semanticRoles.ConfigType types with
                    | Some { Kind = MirOpaque representation
                             Fields = [ representationField ] } when
                        semanticRoles.ConfigType = configParameter.Type
                        && representation = semanticRoles.ConfigRepresentationType
                        && representationField.FieldId = semanticRoles.ConfigRepresentationField
                        && representationField.Type = representation
                        ->
                        match Map.tryFind representation types with
                        | Some { Kind = MirStruct; Fields = fields } ->
                            let byId = fields |> List.map (fun field -> field.FieldId, field) |> Map.ofList

                            let fieldRoles =
                                [ WorkerCount, semanticRoles.WorkerCountField
                                  ConfigQueueCapacity, semanticRoles.QueueCapacityField
                                  ConfigFrameCapacity, semanticRoles.FrameCapacityField
                                  ConfigFrameBytes, semanticRoles.FrameBytesField ]

                            match fieldRoles |> List.map snd |> Set.ofList with
                            | ids when
                                fields.Length = 4
                                && byId.Count = 4
                                && ids.Count = 4
                                && fieldRoles
                                   |> List.forall (fun (_, fieldId) ->
                                       Map.tryFind fieldId byId
                                       |> Option.exists (fun field -> field.Type = builtins.USize))
                                ->
                                representation,
                                representationField.FieldId,
                                fieldRoles
                                |> List.map (fun (role, fieldId) -> { Role = role; FieldId = fieldId })
                            | _ -> invalid "config representation does not have the exact runtime field schema"
                        | _ -> invalid "config representation does not have the exact runtime field schema"
                    | _ -> invalid "config parameter does not have the exact opaque representation"

                let runErrorType =
                    function'.FailureType
                    |> Option.defaultWith (fun () -> invalid "does not expose a typed runtime outcome")

                // A body that cannot fail instantiates the outcome's Body case
                // at the authenticated Never type (`fails Never` normalizes to
                // no failure); its invocation then has no failure edge.
                let bodyFailure =
                    bodyContract.FailureType
                    |> Option.orElse (Map.tryFind NeverType body.AuthenticatedTypes)
                    |> Option.defaultWith (fun () -> invalid "body callable does not expose a failure type")

                let (runErrorCases, capacityErrorType): RuntimeRunErrorCasePlan list * TypeId =
                    match Map.tryFind runErrorType types with
                    | Some { Kind = MirUnion; Cases = cases } when semanticRoles.RunErrorType = runErrorType ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        let panicPayloadType =
                            match Map.tryFind semanticRoles.PanicErrorCase byId with
                            | Some { Fields = [ field ] } when representedAsI32 field.Type -> field.Type
                            | _ -> invalid "typed runtime Panic outcome is not represented by i32"

                        let roleCases: (RuntimeRunErrorRole * CaseId * FieldId * TypeId) list =
                            [ StartError,
                              semanticRoles.StartErrorCase,
                              semanticRoles.StartErrorField,
                              builtins.AllocError
                              BodyError, semanticRoles.BodyErrorCase, semanticRoles.BodyErrorField, bodyFailure
                              CapacityError,
                              semanticRoles.CapacityErrorCase,
                              semanticRoles.CapacityErrorField,
                              semanticRoles.CapacityErrorType
                              PanicError, semanticRoles.PanicErrorCase, semanticRoles.PanicErrorField, panicPayloadType ]

                        if
                            cases.Length = 4
                            && byId.Count = 4
                            && (roleCases |> List.map (fun (_, caseId, _, _) -> caseId) |> Set.ofList).Count = 4
                            && roleCases
                               |> List.forall (fun (_, caseId, fieldId, payloadType) ->
                                   Map.tryFind caseId byId
                                   |> Option.exists (fun case' ->
                                       match case'.Fields with
                                       | [ field ] -> field.FieldId = fieldId && field.Type = payloadType
                                       | _ -> false))
                        then
                            roleCases
                            |> List.map (fun (role, caseId, fieldId, payloadType) ->
                                { Role = role
                                  CaseId = caseId
                                  PayloadField = fieldId
                                  PayloadType = payloadType }),
                            semanticRoles.CapacityErrorType
                        else
                            invalid "typed runtime outcome does not have the exact carrier schema"
                    | _ -> invalid "typed runtime outcome does not have the exact carrier schema"

                let bodyErrorCase: RuntimeRunErrorCasePlan =
                    runErrorCases |> List.find (_.Role >> (=) BodyError)

                let blockById =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let storedValues =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirSnapshotLocal(local, value)
                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) -> Some(local, value)
                        | _ -> None)
                    |> List.groupBy fst
                    |> List.map (fun (local, values) -> local, values |> List.map snd)
                    |> Map.ofList

                let rec carriesInvokeValue expected visiting (value: MirValue) =
                    match value.Kind with
                    | MirInvokeSuccess source when expected = true -> source = bodyInvokeBlock
                    | MirInvokeFailure source when expected = false -> source = bodyInvokeBlock
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirAwait nested -> carriesInvokeValue expected visiting nested
                    | MirLoadLocal local when not (Set.contains local visiting) ->
                        match Map.tryFind local storedValues with
                        | Some values when not values.IsEmpty ->
                            values |> List.forall (carriesInvokeValue expected (Set.add local visiting))
                        | _ -> false
                    | _ -> false

                let rec exactBodyFailure visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        match Map.tryFind blockId blockById |> Option.bind _.Terminator with
                        | Some(MirFail failed) ->
                            let rec exactFailureValue visiting (value: MirValue) =
                                match value.Kind with
                                | MirSumCase(typeId, caseId, [ payload ]) ->
                                    typeId = runErrorType
                                    && caseId = bodyErrorCase.CaseId
                                    && carriesInvokeValue false Set.empty payload
                                | MirTransfer(_, _, nested)
                                | MirPass(_, _, _, _, nested) -> exactFailureValue visiting nested
                                | MirLoadLocal local when not (Set.contains local visiting) ->
                                    match Map.tryFind local storedValues with
                                    | Some values when not values.IsEmpty ->
                                        values |> List.forall (exactFailureValue (Set.add local visiting))
                                    | _ -> false
                                | _ -> false

                            exactFailureValue Set.empty failed
                        | Some(MirGoto next) -> exactBodyFailure (Set.add blockId visiting) next
                        | _ -> false

                let rec exactBodySuccess visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        match Map.tryFind blockId blockById |> Option.bind _.Terminator with
                        | Some(MirReturn value) -> carriesInvokeValue true Set.empty value
                        | Some(MirGoto next) -> exactBodySuccess (Set.add blockId visiting) next
                        | _ -> false

                match bodyContract.FailureType, bodyFailureBlock with
                | Some _, Some failure when exactBodyFailure Set.empty failure -> ()
                | None, None -> ()
                | _ -> invalid "does not wrap the body failure in the authenticated runtime Body carrier"

                if not (exactBodySuccess Set.empty bodySuccessBlock) then
                    invalid "does not return the authenticated body success value unchanged"

                let capacityErrorCases =
                    match Map.tryFind capacityErrorType types with
                    | Some { Kind = MirEnum; Cases = cases } ->
                        let byId = cases |> List.map (fun case' -> case'.CaseId, case') |> Map.ofList

                        if
                            cases.Length = 2
                            && byId.Count = 2
                            && semanticRoles.FrameSlotsExhaustedCase <> semanticRoles.FrameTooLargeCase
                            && [ semanticRoles.FrameSlotsExhaustedCase; semanticRoles.FrameTooLargeCase ]
                               |> List.forall (fun caseId -> Map.tryFind caseId byId |> Option.exists _.Fields.IsEmpty)
                        then
                            [ { Role = FrameSlotsExhaustedError
                                CaseId = semanticRoles.FrameSlotsExhaustedCase }
                              { Role = FrameTooLargeError
                                CaseId = semanticRoles.FrameTooLargeCase } ]
                        else
                            invalid "capacity outcome does not have the exact carrier schema"
                    | _ -> invalid "capacity outcome does not have the exact carrier schema"

                function'.FunctionId,
                { FunctionId = function'.FunctionId
                  ConfigParameter = configParameter.LocalId
                  BodyParameter = bodyParameter.LocalId
                  BodyDischargeParameter = bodyDischargeParameter.LocalId
                  StorageParameter = storageParameter.LocalId
                  BodyDischargeLocal = dischargeLocal
                  BodyDischargeType = dischargeType
                  BodyDischargeTarget = dischargeTarget
                  BodyCallableType = bodyParameter.Type
                  BodyParameterModes = bodyContract.ParameterModes
                  BodyParameterPassing = abi.CallablePassing[bodyParameter.Type]
                  BodyParameterTypes = bodyContract.ParameterTypes
                  BodyInvokeBlock = bodyInvokeBlock
                  BodySuccessBlock = bodySuccessBlock
                  BodyFailureBlock = bodyFailureBlock
                  BodyPanicBlock = bodyPanicBlock
                  ConfigType = configParameter.Type
                  ConfigRepresentationType = configRepresentationType
                  ConfigRepresentationField = configRepresentationField
                  ConfigFields = configFields
                  RunErrorType = runErrorType
                  RunErrorCases = runErrorCases
                  CapacityErrorType = capacityErrorType
                  CapacityErrorCases = capacityErrorCases
                  Program =
                    RuntimePrograms.runtimeHostProgram
                        allocation
                        completion
                        schedulerPolicy
                        function'.FunctionId
                        configParameter.Type
                        bodyParameter.Type
                        dischargeType
                        builtins.Allocator
                        bodyContract.ResultType
                        bodyFailure
                        builtins.AllocError
                        (runErrorCases |> List.find (_.Role >> (=) PanicError) |> _.PayloadType)
                        semanticRoles
                        (List.zip (abi.CallablePassing[bodyParameter.Type]) bodyContract.ParameterTypes
                         |> List.map (fun (passing, typeId) ->
                             match passing with
                             | PassByAddress -> RuntimePointer
                             | PassByValue -> RuntimeValue typeId)) })
            |> Map.ofList

        let executablePrograms =
            [ yield RuntimePrograms.enqueueProgram.Role, RuntimePrograms.enqueueProgram
              yield RuntimePrograms.allocateFrameProgram.Role, RuntimePrograms.allocateFrameProgram
              yield RuntimePrograms.releaseFrameProgram.Role, RuntimePrograms.releaseFrameProgram
              yield!
                  runtimeHosts
                  |> Map.values
                  |> Seq.map (fun host -> host.Program.Role, host.Program) ]
            |> Map.ofList

        executablePrograms
        |> Map.iter (fun _ program ->
            RuntimeProgramVerify.validateProgram builtins types exits executablePrograms program
            |> ignore)

        let execution target =
            Map.tryFind target functions
            |> Option.map _.Execution
            |> Option.orElseWith (fun () ->
                body.ImportedFunctions
                |> List.tryFind (_.FunctionId >> (=) target)
                |> Option.map _.Execution)
            |> Option.defaultValue Direct

        let cancellationLocals (plan: MirCancellationPlan) =
            [ yield!
                  plan.Actions
                  |> List.collect (function
                      | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                      | MirStaticCleanup(local, _, _)
                      | MirIntrinsicCleanup(local, _, _)
                      | MirCallableCleanup(local, _) -> [ local ]
                      | MirStaticPlaceCleanup(place, _)
                      | MirIntrinsicPlaceCleanup(place, _)
                      | MirCallablePlaceCleanup place -> [ place.Root ])
              yield! plan.Reclaims |> List.map _.Root ]

        let invokeTypes terminator =
            match terminator with
            | MirInvoke(target, _, _, _)
            | MirInvokeFailurePanic(target, _, _, _, _) when execution target = Suspending ->
                let exit = Map.find target exits
                exit.FailureType |> Option.map (fun failure -> exit.SuccessType, failure)
            | MirInvokeNoPanic(target, _, _)
            | MirInvokePanic(target, _, _, _) when execution target = Suspending ->
                let result = (Map.find target exits).SuccessType
                Some(result, result)
            | MirCallableInvoke(callable, _, _, failure, _) ->
                match Map.tryFind callable.Type types with
                | Some { Kind = MirCallable contract } when contract.Execution = Suspending ->
                    match failure, contract.FailureType with
                    | Some _, Some failed -> Some(contract.ResultType, failed)
                    | None, None -> Some(contract.ResultType, contract.ResultType)
                    | _ -> None
                | _ -> None
            | MirInterfaceInvoke(_, interfaceId, slot, _, _, _, _)
            | MirInterfaceInvokeFailurePanic(_, interfaceId, slot, _, _, _, _, _) ->
                interfaces[interfaceId].Methods
                |> List.tryFind (fun method' -> method'.FunctionId = slot && method'.Execution = Suspending)
                |> Option.bind (fun method' ->
                    method'.FailureType |> Option.map (fun failure -> method'.ResultType, failure))
            | MirInterfaceInvokeNoPanic(_, interfaceId, slot, _, _, _)
            | MirInterfaceInvokePanic(_, interfaceId, slot, _, _, _, _) ->
                interfaces[interfaceId].Methods
                |> List.tryFind (fun method' -> method'.FunctionId = slot && method'.Execution = Suspending)
                |> Option.map (fun method' -> method'.ResultType, method'.ResultType)
            | _ -> None

        let semanticTypeIdentities = System.Collections.Generic.Dictionary<TypeId, string>()
        let mutable semanticTypeNodes = 0

        let rec stableSemanticTypeIdentity depth visiting typeId =
            if depth > 256 then
                raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded depth")
            elif semanticTypeIdentities.ContainsKey typeId then
                semanticTypeIdentities[typeId]
            else
                let builtin =
                    BuiltinTypeIdentity.all
                    |> List.tryPick (fun (identity, _) ->
                        if BuiltinTypes.id builtins identity = typeId then
                            Some("builtin:" + BuiltinTypeIdentity.name identity)
                        else
                            None)
                    |> Option.orElseWith (fun () ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array ->
                            let length =
                                match array.Length with
                                | KnownExtent length -> length
                                | DependentExtent _ -> invalidOp "dependent extent reached runtime type identity"

                            let size, alignment = valueLayout typeId

                            let element =
                                stableSemanticTypeIdentity (depth + 1) (Set.add typeId visiting) array.ElementTypeId

                            "fixed-array:" + digest $"{length}:{size}/{alignment}:{element}"))

                match builtin with
                | Some identity -> identity
                | None ->
                    semanticTypeNodes <- semanticTypeNodes + 1

                    if semanticTypeNodes > 4096 then
                        raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded node count")

                    let definition = Map.find typeId types
                    let size, alignment = valueLayout typeId
                    let name = $"{definition.Name.Length}:{definition.Name}"

                    if Set.contains typeId visiting then
                        $"recursive:{name}:{size}/{alignment}"
                    else
                        let visiting = Set.add typeId visiting
                        let nested = stableSemanticTypeIdentity (depth + 1) visiting

                        let kind =
                            match definition.Kind with
                            | MirStruct -> "struct"
                            | MirViewStruct -> "view-struct"
                            | MirEnum -> "enum"
                            | MirFlagsEnum -> "flags"
                            | MirUnion
                            | MirFailureSet _ -> "union"
                            | MirTuple elements -> "tuple:" + (elements |> List.map nested |> String.concat ",")
                            | MirOpaque representation -> "opaque:" + nested representation
                            | MirErasedInterface _ -> "erased-interface"
                            | MirBox payload -> "box:" + nested payload
                            | MirView payload -> "view:" + nested payload
                            | MirMutView payload -> "mut-view:" + nested payload
                            | MirSpan payload -> "span:" + nested payload
                            | MirMutableSpan payload -> "mutable-span:" + nested payload
                            | MirList payload -> "list:" + nested payload
                            | MirSmallList(payload, storage, KnownExtent capacity) ->
                                $"small-list:{nested payload}:{nested storage}:{capacity}"
                            | MirSmallList(_, _, DependentExtent _) ->
                                invalidOp "dependent SmallList capacity reached runtime type identity"
                            | MirSmallListIterator owner -> "small-list-iterator:" + nested owner
                            | MirOwnedArray payload -> "owned-array:" + nested payload
                            | MirShared payload -> "shared:" + nested payload
                            | MirWeak payload -> "weak:" + nested payload
                            | MirAtomic payload -> "atomic:" + nested payload
                            | MirRawPointer(pointerKind, payload) -> $"raw:{pointerKind}:{nested payload}"
                            | MirCFunctionPointer(convention, parameters, result) ->
                                let parameters = parameters |> List.map nested |> String.concat ","
                                $"c-function:{convention}:{parameters}->{nested result}"
                            | MirCallable contract ->
                                let failure = contract.FailureType |> Option.map nested |> Option.defaultValue "-"
                                let parameters = contract.ParameterTypes |> List.map nested |> String.concat ","

                                $"callable:{contract.Invocation}:{contract.Execution}:{contract.ParameterModes}:{parameters}->{nested contract.ResultType}:{failure}"

                        let fields =
                            definition.Fields
                            |> List.map (fun field -> $"{field.Name.Length}:{field.Name}:{nested field.Type}")
                            |> String.concat ","

                        let cases =
                            definition.Cases
                            |> List.map (fun case' ->
                                let fields =
                                    case'.Fields
                                    |> List.map (fun field -> $"{field.Name.Length}:{field.Name}:{nested field.Type}")
                                    |> String.concat ","

                                $"{case'.Name.Length}:{case'.Name}({fields})")
                            |> String.concat ","

                        let descriptor = $"{name}:{kind}:{size}/{alignment}:fields[{fields}]:cases[{cases}]"

                        if descriptor.Length > 1048576 then
                            raise (RuntimePlanFailure "ABI022 async ABI type identity exceeds the bounded output size")

                        let identity = "type:" + digest descriptor
                        semanticTypeIdentities[typeId] <- identity
                        identity

        let planFunction (function': MirFunction) =
            let awaits = function'.Frame |> Option.map _.AwaitPoints |> Option.defaultValue []

            let frameClosureStores = awaits |> List.collect _.FrameClosureStores |> Set.ofList

            let retained =
                [ yield! function'.Parameters |> List.map _.LocalId
                  for point in awaits do
                      yield! point.LiveLocals
                      yield! point.PendingLiveLocals
                      yield! cancellationLocals point.Cancellation

                      yield!
                          point.InvokeCancellation
                          |> Option.map cancellationLocals
                          |> Option.defaultValue [] ]
                |> Set.ofList

            let localTypes =
                [ yield!
                      List.zip function'.Parameters abi.ParameterPassing[function'.FunctionId]
                      |> List.map (fun (parameter, passing) ->
                          parameter.LocalId,
                          match passing with
                          | PassByAddress -> RuntimePointer
                          | PassByValue -> RuntimeValue parameter.Type)
                  yield!
                      function'.Blocks
                      |> List.collect _.Instructions
                      |> List.choose (function
                          | MirDeclareLocal(local, _, typeId) when retained.Contains local ->
                              Some(local, RuntimeValue typeId)
                          | _ -> None) ]
                |> List.distinctBy fst

            let closureTypes =
                function'.Blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> List.indexed
                    |> List.map (fun (index, instruction) -> block.Id, index, instruction))
                |> List.choose (fun (block, index, instruction) ->
                    match instruction with
                    | MirSnapshotLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) })
                    | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, _) }) | MirStoreLocal(_,
                                                                                                              { Kind = MirClosedThunk(_,
                                                                                                                                      captures,
                                                                                                                                      _,
                                                                                                                                      _,
                                                                                                                                      _) })) when
                        Set.contains (block, index) frameClosureStores
                        ->
                        let physicalType =
                            captures
                            |> List.map (fun (_, capture) ->
                                match capture.Kind with
                                | MirPass(_, (Look | Change), _, _, _) -> RuntimePointer
                                | MirPass _ -> RuntimeValue capture.Type
                                | _ -> invalidOp "verified closure capture lacks a passing mode")
                            |> RuntimeStruct

                        let _, alignment = physicalLayout physicalType
                        Some(block, index, physicalType, alignment)
                    | _ -> None)

            let resultTypes =
                function'.Blocks
                |> List.choose (fun block -> block.Terminator |> Option.bind invokeTypes)
                |> List.collect (fun (success, failure) -> [ success; failure ])
                |> List.distinct

            // The frame flattens the header fields; its first payload starts after the
            // last field, not after the standalone header struct's trailing padding.
            let mutable offset =
                headerFields |> List.last |> (fun field -> checkedAdd field.Offset field.Size)

            let mutable maximumAlignment = headerAlignment
            let planned = ResizeArray<AsyncFrameField>()

            let add role physicalType forcedAlignment =
                let size, naturalAlignment = physicalLayout physicalType
                let alignment = max naturalAlignment forcedAlignment
                offset <- alignUp offset alignment

                planned.Add
                    { Role = role
                      Field =
                        { Index = uint32 (header.Length + planned.Count)
                          Offset = offset
                          Size = size
                          Alignment = alignment
                          Type = physicalType } }

                offset <- checkedAdd offset size
                maximumAlignment <- max maximumAlignment alignment

            localTypes
            |> List.iter (fun (local, physicalType) -> add (RetainedLocal local) physicalType 1)

            closureTypes
            |> List.iter (fun (block, index, physicalType, alignment) ->
                add (ClosureEnvironment(block, index)) physicalType alignment)

            if not resultTypes.IsEmpty then
                let size = resultTypes |> List.map (valueLayout >> fst) |> List.max
                let physicalType = RuntimeOverlay(size, resultTypes |> List.map RuntimeValue)
                let _, alignment = physicalLayout physicalType
                add ResultArea physicalType alignment

            let resultSlots =
                if resultTypes.IsEmpty then
                    []
                else
                    let fieldIndex = planned |> Seq.find (_.Role >> (=) ResultArea) |> _.Field.Index

                    function'.Blocks
                    |> List.choose (fun block ->
                        block.Terminator |> Option.bind invokeTypes |> Option.map (fun _ -> block.Id))
                    |> List.map (fun block ->
                        { Block = block
                          FieldIndex = fieldIndex })

            let frameSize = alignUp offset maximumAlignment

            if maximumAlignment > frameAlignment then
                Error
                    $"ABI018 suspending frame for function #{FunctionId.value function'.FunctionId} requires unsupported alignment {maximumAlignment}"
            else
                let states =
                    [ if function'.CompilerPrimitive = Some SuspendExecution then
                          yield
                              { Role = PrimitiveInitialState
                                Encoding = 0 }
                      for index, block in
                          function'.Blocks
                          |> List.sortBy (fun block -> BlockId.value block.Id)
                          |> List.indexed do
                          yield
                              { Role = LogicalState block.Id
                                Encoding = int32 (index + 1) } ]

                let entryAbi =
                    List.zip function'.Parameters abi.ParameterPassing[function'.FunctionId]
                    |> List.map (fun (parameter, passing) ->
                        match passing with
                        | PassByAddress -> RuntimePointer
                        | PassByValue -> RuntimeValue parameter.Type)
                    |> entryAbi

                let rec physicalIdentity physicalType =
                    match physicalType with
                    | RuntimeVoid -> "void"
                    | RuntimeBool -> "bool"
                    | RuntimeByte -> "byte"
                    | RuntimeI32 -> "i32"
                    | RuntimeI64 -> "i64"
                    | RuntimePointer -> "pointer"
                    | RuntimeBytes size -> $"bytes:{size}"
                    | RuntimeArray(element, count) -> $"array({count};{physicalIdentity element})"
                    | RuntimeValue typeId -> "value:" + stableSemanticTypeIdentity 0 Set.empty typeId
                    | RuntimeFunctionExit functionId ->
                        let exit = Map.find functionId exits

                        let failureIdentity =
                            exit.FailureType
                            |> Option.map (stableSemanticTypeIdentity 0 Set.empty)
                            |> Option.defaultValue "-"

                        $"exit:{stableSemanticTypeIdentity 0 Set.empty exit.SuccessType}:{failureIdentity}:{exit.TagBits}:{exit.SuccessTag}:{exit.FailureTag}:{exit.PanicTag}"
                    | RuntimeStruct fields ->
                        fields
                        |> List.map physicalIdentity
                        |> String.concat ","
                        |> fun value -> $"struct({value})"
                    | RuntimeOverlay(size, alternatives) ->
                        alternatives
                        |> List.map physicalIdentity
                        |> List.sort
                        |> String.concat ","
                        |> fun value -> $"overlay({size};{value})"

                let frameRoleIdentity =
                    function
                    | RetainedLocal _ -> "retained"
                    | ClosureEnvironment _ -> "closure-environment"
                    | ResultArea -> "result"

                let cancellationTransitions =
                    awaits
                    |> List.map (fun point ->
                        let doubled = checkedAdd point.Point point.Point

                        { SuspensionPoint = point.Point
                          RequestedEncoding = int32 (checkedAdd doubled 1)
                          DrainingEncoding = int32 (checkedAdd doubled 2)
                          CleanupCount = point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length
                          CancelsActiveChild = true
                          DrainsActiveChild = true })

                let descriptor =
                    [ schemaVersion
                      compilerCohort
                      target.Triple
                      target.DataLayout
                      target.LinkerKind
                      $"pool-alignment:{frameAlignment}"
                      $"allocation:{allocation.FrameBaseAlignment}:{allocation.AlignmentSlack}"
                      $"policy:{schedulerPolicy.Workers}:{schedulerPolicy.FramePool}:{schedulerPolicy.ReadyQueue}:{schedulerPolicy.PendingTerminal}:{schedulerPolicy.CapacityTerminal}:{schedulerPolicy.FrameSlotsExhausted}:{schedulerPolicy.FrameTooLarge}:{schedulerPolicy.TrapOnStall}"
                      $"free-link:{physicalIdentity freeLink.Type}:{freeLink.Offset}:{freeLink.Size}:{freeLink.Alignment}"
                      scheduler
                      |> List.map (fun field ->
                          $"{field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      $"ready-entry:{physicalIdentity RuntimeI64}:0:8:8"
                      $"enqueue-program:{RuntimePrograms.enqueueBlocksText.Value}"
                      $"allocate-program:{RuntimePrograms.allocateFrameBlocksText.Value}"
                      $"release-program:{RuntimePrograms.releaseFrameBlocksText.Value}"
                      string frameSize
                      string maximumAlignment
                      header
                      |> List.map (fun field ->
                          $"{field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      planned
                      |> Seq.map (fun field ->
                          $"{frameRoleIdentity field.Role}:{physicalIdentity field.Field.Type}:{field.Field.Index}:{field.Field.Offset}:{field.Field.Size}:{field.Field.Alignment}")
                      |> String.concat ","
                      states
                      |> List.map (fun state -> $"{state.Role}:{state.Encoding}")
                      |> String.concat ","
                      cancellationTransitions
                      |> List.mapi (fun index transition ->
                          $"{index}:{transition.RequestedEncoding}:{transition.DrainingEncoding}:{transition.CleanupCount}:{transition.CancelsActiveChild}:{transition.DrainsActiveChild}")
                      |> String.concat ","
                      "entry:"
                      + (entryAbi.InitializerParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.InitializerResult}:{entryAbi.InitializerQueryMode}:{entryAbi.CallingConvention}:{entryAbi.Linkage}"
                      "resume:"
                      + (entryAbi.ResumeParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.ResumeResult}"
                      "cancel:"
                      + (entryAbi.CancelParameters |> List.map physicalIdentity |> String.concat ",")
                      + $"->{physicalIdentity entryAbi.CancelResult}"
                      $"terminal:success={completion.Success},failure={completion.Failure},panic={completion.Panic}"
                      "cancellation:cancel-child=true,drain-child=true" ]
                    |> String.concat "|"

                Ok(
                    function'.FunctionId,
                    { FunctionId = function'.FunctionId
                      FrameSize = frameSize
                      FrameAlignment = maximumAlignment
                      Fields = planned |> Seq.toList
                      ResultSlots = resultSlots
                      States = states
                      SuspensionPoints = awaits |> List.map _.Point |> List.sort
                      SuspensionEdges =
                        awaits
                        |> List.choose (fun point ->
                            point.InvokeBlockId
                            |> Option.map (fun invoke ->
                                { InvokeBlock = invoke
                                  SuspensionPoint = point.Point }))
                        |> List.sortBy (fun edge -> BlockId.value edge.InvokeBlock)
                      CancellationCleanupCounts =
                        awaits
                        |> List.map (fun point ->
                            point.Point, point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length)
                      Completion = completion
                      Cancellation =
                        { States = awaits |> List.map _.Point |> List.sort
                          CleanupCounts =
                            awaits
                            |> List.map (fun point ->
                                point.Point, point.Cancellation.Actions.Length + point.Cancellation.Reclaims.Length)
                          Transitions = cancellationTransitions
                          CancelsActiveChild = true
                          DrainsActiveChild = true }
                      EntryAbi = entryAbi
                      AsyncAbiDigest = digest descriptor }
                )

        body.Functions
        |> List.filter (_.Execution >> (=) Suspending)
        |> List.fold
            (fun state function' ->
                state
                |> Result.bind (fun plans ->
                    planFunction function' |> Result.map (fun (id, plan) -> Map.add id plan plans)))
            (Ok Map.empty)
        |> Result.map (fun asyncFunctions ->
            let stableType = stableSemanticTypeIdentity 0 Set.empty

            let typeOrdinal typeId fieldId =
                Map.find typeId types |> _.Fields |> List.findIndex (_.FieldId >> (=) fieldId)

            let caseOrdinal typeId caseId =
                Map.find typeId types |> _.Cases |> List.findIndex (_.CaseId >> (=) caseId)

            let caseFieldOrdinal typeId caseId fieldId =
                Map.find typeId types
                |> _.Cases
                |> List.find (_.CaseId >> (=) caseId)
                |> _.Fields
                |> List.findIndex (_.FieldId >> (=) fieldId)

            let normalizedHost (host: RuntimeHostFunctionPlan) =
                let rec semanticTypes =
                    function
                    | RuntimeValue typeId -> [ typeId ]
                    | RuntimeArray(element, _) -> semanticTypes element
                    | RuntimeStruct fields
                    | RuntimeOverlay(_, fields) -> fields |> List.collect semanticTypes
                    | _ -> []

                let locationTypes location = semanticTypes location.PhysicalType

                let operationTypes =
                    function
                    | ProgramInput(_, _, type')
                    | ZeroValue(_, type')
                    | LoadIndirect(_, _, type') -> semanticTypes type'
                    | ConstantSemanticI32(_, typeId, _) -> [ typeId ]
                    | Load(_, location)
                    | Store(location, _)
                    | AddressOf(_, location) -> locationTypes location
                    | ConstructCase(_, typeId, _, _) -> [ typeId ]
                    | _ -> []

                let programTypes =
                    [ yield! host.Program.Inputs |> List.collect (snd >> semanticTypes)
                      yield! semanticTypes host.Program.Result
                      yield!
                          host.Program.ProgramBlocks
                          |> List.collect (fun block -> block.Operations |> List.collect operationTypes) ]

                let typeIds =
                    [ yield host.ConfigType
                      yield host.ConfigRepresentationType
                      yield host.RunErrorType
                      yield host.CapacityErrorType
                      yield host.BodyDischargeType
                      yield host.BodyCallableType
                      yield! host.BodyParameterTypes
                      yield! host.RunErrorCases |> List.map _.PayloadType
                      yield! programTypes
                      match (Map.find host.BodyCallableType types).Kind with
                      | MirCallable contract ->
                          yield contract.ResultType
                          yield! contract.FailureType |> Option.toList
                      | _ -> () ]
                    |> List.distinct
                    |> List.sortBy stableType
                    |> List.mapi (fun index typeId -> typeId, TypeId.create index)
                    |> Map.ofList

                let normalizedType typeId =
                    Map.tryFind typeId typeIds
                    |> Option.defaultWith (fun () ->
                        raise (RuntimePlanFailure "ABI025 host program contains an unplanned semantic type"))

                let normalizedCase typeId caseId =
                    if typeId = host.RunErrorType then
                        CaseId.create (caseOrdinal typeId caseId)
                    elif typeId = host.CapacityErrorType then
                        CaseId.create (caseOrdinal typeId caseId)
                    else
                        CaseId.create 0

                let rec physical =
                    function
                    | RuntimeValue typeId -> RuntimeValue(normalizedType typeId)
                    | RuntimeFunctionExit _ -> RuntimeFunctionExit(FunctionId.create 0)
                    | RuntimeArray(element, count) -> RuntimeArray(physical element, count)
                    | RuntimeStruct fields -> RuntimeStruct(List.map physical fields)
                    | RuntimeOverlay(size, alternatives) -> RuntimeOverlay(size, List.map physical alternatives)
                    | other -> other

                let role =
                    function
                    | HostRunProgram _ -> HostRunProgram(FunctionId.create 0)
                    | other -> other

                let location location =
                    { location with
                        PhysicalType = physical location.PhysicalType }

                let operation =
                    function
                    | ProgramInput(value, input, type') -> ProgramInput(value, input, physical type')
                    | ConstantSemanticI32(value, typeId, constant) ->
                        ConstantSemanticI32(value, normalizedType typeId, constant)
                    | ZeroValue(value, type') -> ZeroValue(value, physical type')
                    | Load(value, address) -> Load(value, location address)
                    | LoadIndirect(value, address, type') -> LoadIndirect(value, address, physical type')
                    | Store(address, value) -> Store(location address, value)
                    | CallRuntimeProgram(result, target, arguments) ->
                        CallRuntimeProgram(result, role target, arguments)
                    | ConstructCase(result, typeId, caseId, arguments) ->
                        ConstructCase(result, normalizedType typeId, normalizedCase typeId caseId, arguments)
                    | ConstructFunctionExit(result, _, exit, value) ->
                        ConstructFunctionExit(result, FunctionId.create 0, exit, value)
                    | other -> other

                let program =
                    { host.Program with
                        Role = HostRunProgram(FunctionId.create 0)
                        Inputs = host.Program.Inputs |> List.map (fun (input, type') -> input, physical type')
                        Result = physical host.Program.Result
                        ProgramBlocks =
                            host.Program.ProgramBlocks
                            |> List.map (fun block ->
                                { block with
                                    Operations = List.map operation block.Operations }) }

                [ "host-run"
                  stableType host.ConfigType
                  $"config-representation:{stableType host.ConfigRepresentationType}:{typeOrdinal host.ConfigType host.ConfigRepresentationField}"
                  host.ConfigFields
                  |> List.sortBy _.Role
                  |> List.map (fun field -> $"{field.Role}:{typeOrdinal host.ConfigRepresentationType field.FieldId}")
                  |> String.concat ","
                  $"run-error:{stableType host.RunErrorType}"
                  host.RunErrorCases
                  |> List.sortBy _.Role
                  |> List.map (fun case' ->
                      $"{case'.Role}:{caseOrdinal host.RunErrorType case'.CaseId}:{caseFieldOrdinal host.RunErrorType case'.CaseId case'.PayloadField}:{stableType case'.PayloadType}")
                  |> String.concat ","
                  $"capacity-error:{stableType host.CapacityErrorType}"
                  host.CapacityErrorCases
                  |> List.sortBy _.Role
                  |> List.map (fun case' -> $"{case'.Role}:{caseOrdinal host.CapacityErrorType case'.CaseId}")
                  |> String.concat ","
                  host.BodyParameterModes |> List.map string |> String.concat ","
                  host.BodyParameterPassing |> List.map string |> String.concat ","
                  host.BodyParameterTypes |> List.map stableType |> String.concat ","
                  string program ]
                |> String.concat "|"

            let asyncAbiDigest =
                [ schemaVersion
                  compilerCohort
                  target.Triple
                  target.DataLayout
                  target.LinkerKind
                  RuntimePrograms.enqueueText.Value
                  RuntimePrograms.allocateFrameText.Value
                  RuntimePrograms.releaseFrameText.Value
                  runtimeHosts
                  |> Map.values
                  |> Seq.map normalizedHost
                  |> Seq.sort
                  |> String.concat "|"
                  asyncFunctions
                  |> Map.values
                  |> Seq.map _.AsyncAbiDigest
                  |> Seq.sort
                  |> String.concat "|" ]
                |> String.concat "|"
                |> digest

            let result: RuntimePrimitivePlan =
                { SchemaVersion = schemaVersion
                  CompilerCohort = compilerCohort
                  TargetIdentity = target
                  TargetLayoutIdentity = digest ($"{target.Triple}|{target.DataLayout}|{target.LinkerKind}")
                  AsyncAbiDigest = asyncAbiDigest
                  AsyncAbiSymbol = "__buk_async_abi_" + asyncAbiDigest
                  FrameAlignment = frameAlignment
                  Allocation = allocation
                  Completion = completion
                  Policy = schedulerPolicy
                  EnqueueProgram = RuntimePrograms.enqueueProgram
                  AllocateFrameProgram = RuntimePrograms.allocateFrameProgram
                  ReleaseFrameProgram = RuntimePrograms.releaseFrameProgram
                  Header = header
                  FreeLink = freeLink
                  Scheduler = scheduler
                  ReadyQueueEntry =
                    { Index = 0u
                      Offset = 0
                      Size = 8
                      Alignment = 8
                      Type = RuntimeI64 }
                  OptionCarriers = optionCarriers
                  RuntimeHosts = runtimeHosts
                  AsyncFunctions = asyncFunctions
                  StructuredSlots = structuredSlots
                  RuntimeScopes = runtimeScopes }

            result)

    let plan target layout abi mir =
        try
            planUnchecked target layout abi mir
        with RuntimePlanFailure message ->
            Error message

    let verify target layout abi mir plan' = plan target layout abi mir = Ok plan'
