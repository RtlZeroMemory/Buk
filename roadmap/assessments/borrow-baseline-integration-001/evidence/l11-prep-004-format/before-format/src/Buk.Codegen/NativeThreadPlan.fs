// What this file is:
// NativeThreadPlan owns native thread carrier and runtime-link contract planning.
// What it does:
// Scans MIR uses and produces exact support, handle, spawn and outcome identities.
// Why and how:
// One cumulative scan budget and ordered result folds preserve residue rejection and
// diagnostic precedence. Concrete definition maps are inputs; this owner adds no authority.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

[<RequireQualifiedAccess>]
module internal NativeThreadPlan =
    type private RuntimeLinkFunction =
        { Role: RuntimeLinkRole
          FunctionId: FunctionId
          OwnerTypeId: TypeId option
          IsCleanup: bool
          HasReceiver: bool
          UnsafeCallerObligation: bool
          CompilerPrimitive: CompilerPrimitive option
          ConcurrencyPrimitive: ConcurrencyPrimitive option
          Ffi: bool
          ParameterRoles: ParameterRole list
          ParameterModes: PassingMode list
          ParameterTypes: TypeId list
          ResultType: TypeId
          FailureType: TypeId option
          Execution: ExecutionKind }

    type private NativeThreadUse =
        | NativeSpawnUse of spawnType: TypeId * workType: TypeId * resultType: TypeId * failureType: TypeId option
        | NativeJoinUse of handleType: TypeId * outcomeType: TypeId * cleanupJoin: bool
        | NativeStructuredUse
        | InvalidNativeThreadUse

    let private nativeThreadUses (body: UncheckedMir) =
        // The budget is cumulative across all roots, blocks and functions in this scan.
        // Stack push/pop order and the over-budget invalid residue are part of admission.
        let mutable work = 0

        let uses cleanupJoin roots =
            let pending = Stack<MirValue>()
            let found = ResizeArray<NativeThreadUse>()
            roots |> List.iter pending.Push

            while pending.Count > 0 && work <= 1048576 do
                work <- work + 1
                let value = pending.Pop()

                match value.Kind with
                | MirBinary(_,
                            MirRetainedCallbackStart _,
                            ({ Kind = MirClosedThunk(_, _, resultType, failureType, _) } as work)) ->
                    found.Add(NativeSpawnUse(value.Type, work.Type, resultType, failureType))
                | MirBinary(_, MirRetainedCallbackStart _, _) -> found.Add InvalidNativeThreadUse
                | MirUnary(MirRetainedCallbackFinish _, handle) ->
                    found.Add(NativeJoinUse(handle.Type, value.Type, cleanupJoin))
                | MirStructuredCallbackScope _
                | MirBinary(_, MirStructuredChildStart _, _) -> found.Add NativeStructuredUse
                | _ -> ()

                Pipeline.valueChildren value |> List.iter pending.Push

            if work > 1048576 then
                [ InvalidNativeThreadUse ]
            else
                List.ofSeq found

        body.Functions
        |> List.collect (fun function' ->
            let cleanupJoin =
                function'.IsCleanup
                && function'.ConcurrencyPrimitive = Some RetainedCallbackFinish

            function'.Blocks
            |> List.collect (fun block ->
                let instruction =
                    function
                    | MirSnapshotLocal(_, value)
                    | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                    | MirStoreField(_, _, value)
                    | MirEvaluate value -> uses cleanupJoin [ value ]
                    | _ -> []

                let terminator =
                    function
                    | Some(MirReturn value)
                    | Some(MirFail value)
                    | Some(MirBranch(value, _, _))
                    | Some(MirTryResult(value, _, _, _, _)) -> uses cleanupJoin [ value ]
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> uses cleanupJoin values
                    | Some(MirCallableInvoke(callable, values, _, _, _)) -> uses cleanupJoin (callable :: values)
                    | Some(MirListReserve(left, right, _, _))
                    | Some(MirSystemListReserve(left, right, _, _))
                    | Some(MirSmallListAdd(left, right, _, _))
                    | Some(MirCheckedBinary(left, _, right, _, _, _)) -> uses cleanupJoin [ left; right ]
                    | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                        uses cleanupJoin ([ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList))
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        uses cleanupJoin [ receiver; index; value ]
                    | Some(MirCheckedRefCount(_, value, _, _, _)) -> uses cleanupJoin [ value ]
                    | _ -> []

                (block.Instructions |> List.collect instruction) @ terminator block.Terminator))

    exception private StructuredPlanFailure of string

    let private rejectStructured detail =
        raise (StructuredPlanFailure("ABI016 " + detail))

    // These exact carrier checks formerly ran during LLVM emission. Planning now
    // owns their ordered case/field selection before a native context can exist.
    let private structuredDefinition definitions typeId =
        Map.tryFind typeId definitions
        |> Option.defaultWith (fun () -> rejectStructured "structured carrier references an unknown type")

    let structuredOutcomeShape (mirTypes: Map<TypeId, MirTypeDefinition>) typeId : NativeThreadOutcomePlan =
        match (structuredDefinition mirTypes typeId) with
        | { Kind = MirUnion
            Cases = [ completed; failed; panicked ] } ->
            match completed.Fields, failed.Fields, panicked.Fields with
            | [ completedField ], [ failedField ], [ panickedField ] ->
                { OutcomeType = typeId
                  CompletedCase = completed.CaseId
                  CompletedValueField = completedField.FieldId
                  FailedCase = failed.CaseId
                  FailedErrorField = failedField.FieldId
                  FailureType = failedField.Type
                  PanickedCase = panicked.CaseId
                  PanickedReportField = panickedField.FieldId
                  PanickedReportType = panickedField.Type }
            | _ -> rejectStructured "verified structured outcome has malformed cases"
        | _ -> rejectStructured "verified structured outcome is not a three-case union"

    let structuredScopeShape
        (builtins: BuiltinTypes)
        (mirTypes: Map<TypeId, MirTypeDefinition>)
        (structuredOutcomeShape: TypeId -> NativeThreadOutcomePlan)
        resultType
        bodyType
        =
        let representationType, representationField =
            match (structuredDefinition mirTypes resultType) with
            | { Kind = MirOpaque representation
                Fields = [ field ] } -> representation, field.FieldId
            | _ -> rejectStructured "verified structured scope result is not an opaque owner"

        let eventType =
            match (structuredDefinition mirTypes representationType).Kind with
            | MirList payload -> payload
            | _ -> rejectStructured "verified structured scope result is not backed by List"

        let bodyEvent, childEvent, rejectedEvent =
            match (structuredDefinition mirTypes eventType) with
            | { Kind = MirUnion
                Cases = [ bodyEvent; childEvent; rejectedEvent ] } -> bodyEvent, childEvent, rejectedEvent
            | _ -> rejectStructured "verified structured scope event contract is malformed"

        let single (case': MirCaseDefinition) detail =
            match case'.Fields with
            | [ field ] -> field
            | _ -> rejectStructured $"verified structured scope {detail} event is malformed"

        let bodyField = single bodyEvent "body"
        let childField = single childEvent "child"
        let rejectedField = single rejectedEvent "rejected"

        let childIndex, childOutcome =
            match (structuredDefinition mirTypes childField.Type) with
            | { Kind = MirStruct
                Fields = [ index; outcome ] } when index.Type = builtins.USize -> index, outcome
            | _ -> rejectStructured "verified structured child event payload is malformed"

        let rejectedIndex, rejectedError =
            match (structuredDefinition mirTypes rejectedField.Type) with
            | { Kind = MirStruct
                Fields = [ index; error ] } when index.Type = builtins.USize -> index, error
            | _ -> rejectStructured "verified structured rejection event payload is malformed"

        let allocation, platform =
            match (structuredDefinition mirTypes rejectedError.Type) with
            | { Kind = MirUnion
                Cases = [ allocation; platform ] } -> allocation, platform
            | _ -> rejectStructured "verified structured start error is malformed"

        let allocationField = single allocation "allocation"
        let platformField = single platform "platform"

        if
            allocationField.Type <> builtins.AllocError
            || platformField.Type <> builtins.I32
        then
            rejectStructured "verified structured start error payloads are malformed"

        let bodyContract =
            match (structuredDefinition mirTypes bodyType).Kind with
            | MirCallable contract -> contract
            | _ -> rejectStructured "structured body is not callable"

        let scopeType =
            match bodyContract.ParameterModes, bodyContract.ParameterTypes with
            | [ Change ], [ scopeType ] -> scopeType
            | _ -> rejectStructured "structured body callable is malformed"

        let capacityField, acceptedField, stateField =
            match (structuredDefinition mirTypes scopeType) with
            | { Kind = MirViewStruct
                Fields = [ capacity; accepted; state ] } when
                capacity.Type = builtins.USize && accepted.Type = builtins.USize
                ->
                capacity, accepted, state
            | _ -> rejectStructured "verified structured scope carrier is malformed"

        { ResultType = resultType
          RepresentationType = representationType
          RepresentationField = representationField
          EventType = eventType
          BodyEventCase = bodyEvent.CaseId
          BodyEventField = bodyField.FieldId
          ChildEventCase = childEvent.CaseId
          ChildEventField = childField.FieldId
          ChildRecordType = childField.Type
          ChildIndexField = childIndex.FieldId
          ChildOutcomeField = childOutcome.FieldId
          RejectedEventCase = rejectedEvent.CaseId
          RejectedEventField = rejectedField.FieldId
          RejectedRecordType = rejectedField.Type
          RejectedIndexField = rejectedIndex.FieldId
          RejectedErrorField = rejectedError.FieldId
          StartErrorType = rejectedError.Type
          AllocationErrorCase = allocation.CaseId
          AllocationErrorField = allocationField.FieldId
          PlatformErrorCase = platform.CaseId
          PlatformErrorField = platformField.FieldId
          ScopeType = scopeType
          ScopeCapacityField = capacityField.FieldId
          ScopeAcceptedField = acceptedField.FieldId
          ScopeStateField = stateField.FieldId
          Outcome = structuredOutcomeShape bodyField.Type }

    let structuredChildShape (mirTypes: Map<TypeId, MirTypeDefinition>) spawnType workType startErrorType =
        let started, notStarted, capacity =
            match (structuredDefinition mirTypes spawnType) with
            | { Kind = MirUnion
                Cases = [ started; notStarted; capacity ] } -> started, notStarted, capacity
            | _ -> rejectStructured "verified structured child result is malformed"

        if not started.Fields.IsEmpty then
            rejectStructured "verified structured child Started case carries a value"

        let single (case': MirCaseDefinition) detail =
            match case'.Fields with
            | [ field ] -> field
            | _ -> rejectStructured $"verified structured child {detail} case is malformed"

        let notStartedField = single notStarted "NotStarted"
        let capacityField = single capacity "Capacity"

        let failureWork, failureError =
            match (structuredDefinition mirTypes notStartedField.Type) with
            | { Kind = MirStruct
                Fields = [ work; error ] } when work.Type = workType && error.Type = startErrorType -> work, error
            | _ -> rejectStructured "verified structured child start failure is malformed"

        let capacityWork =
            match (structuredDefinition mirTypes capacityField.Type) with
            | { Kind = MirStruct; Fields = [ work ] } when work.Type = workType -> work
            | _ -> rejectStructured "verified structured child capacity failure is malformed"

        { SpawnType = spawnType
          StartedCase = started.CaseId
          NotStartedCase = notStarted.CaseId
          NotStartedField = notStartedField.FieldId
          NotStartedType = notStartedField.Type
          NotStartedWorkField = failureWork.FieldId
          NotStartedErrorField = failureError.FieldId
          CapacityCase = capacity.CaseId
          CapacityField = capacityField.FieldId
          CapacityType = capacityField.Type
          CapacityWorkField = capacityWork.FieldId }

    let private structuredPlans builtins (definitions: Map<TypeId, MirTypeDefinition>) (body: UncheckedMir) =
        let signatures =
            [ yield!
                  body.Functions
                  |> List.map (fun f -> f.ConcurrencyPrimitive, f.Parameters |> List.map _.Type, f.ResultType)
              yield!
                  body.ImportedFunctions
                  |> List.map (fun f -> f.ConcurrencyPrimitive, f.ParameterTypes, f.ResultType) ]

        let scopes =
            signatures
            |> List.choose (function
                | Some StructuredCallbackScope, [ _; bodyType; _; _ ], resultType ->
                    Some(
                        (resultType, bodyType),
                        structuredScopeShape
                            builtins
                            definitions
                            (structuredOutcomeShape definitions)
                            resultType
                            bodyType
                    )
                | Some StructuredCallbackScope, _, _ -> rejectStructured "structured scope signature is malformed"
                | _ -> None)

        let exact values =
            values
            |> List.distinct
            |> List.tryExactlyOne
            |> Option.defaultWith (fun () -> rejectStructured "structured carrier has conflicting contracts")

        let scopeMap =
            scopes
            |> List.groupBy fst
            |> List.map (fun (key, items) -> key, exact (List.map snd items))
            |> Map.ofList

        let owners =
            scopes
            |> List.map snd
            |> List.groupBy _.ScopeType
            |> List.map (fun (key, items) -> key, exact items)
            |> Map.ofList

        let childSignatures =
            signatures
            |> List.choose (function
                | Some StructuredChildStart, [ scope; work ], result -> Some(scope, work, result)
                | Some StructuredChildStart, _, _ -> rejectStructured "structured child signature is malformed"
                | _ -> None)

        let work =
            childSignatures
            |> List.groupBy (fun (scope, _, _) -> scope)
            |> List.map (fun (scope, items) ->
                let shape =
                    Map.tryFind scope owners
                    |> Option.defaultWith (fun () ->
                        rejectStructured "structured child has no unique enclosing scope contract")

                let workType = items |> List.map (fun (_, work, _) -> work) |> exact

                let contract =
                    match Map.tryFind workType definitions with
                    | Some { Kind = MirCallable contract } when
                        contract.ParameterTypes.IsEmpty
                        && contract.ResultType = builtins.Unit
                        && contract.FailureType = Some shape.Outcome.FailureType
                        ->
                        contract
                    | _ -> rejectStructured "structured child work has the wrong terminal contract"

                scope, (workType, contract))
            |> Map.ofList

        let children =
            childSignatures
            |> List.map (fun (scope, work, result) ->
                let startError = owners[scope].StartErrorType
                (result, work, startError), structuredChildShape definitions result work startError)
            |> List.groupBy fst
            |> List.map (fun (key, items) -> key, exact (List.map snd items))
            |> Map.ofList

        let bodies =
            signatures
            |> List.choose (function
                | Some StructuredCallbackScope, [ _; bodyType; _; _ ], resultType ->
                    match (structuredDefinition definitions bodyType).Kind with
                    | MirCallable bodyContract -> Some((resultType, bodyType), bodyContract)
                    | _ -> rejectStructured "structured body callable is malformed"
                | _ -> None)
            |> Map.ofList

        scopeMap, owners, children, work, bodies

    let plan
        (targetKind: CodegenTarget)
        (target: TargetIdentity)
        (builtins: BuiltinTypes)
        (threadTemplates: NativeThreadTemplateAuthority)
        (definitions: Map<TypeId, MirTypeDefinition>)
        (body: UncheckedMir)
        : Result<NativeThreadRuntimePlan option, string> =
        // Local roles precede imported roles. Resolve all native uses before later ABI
        // result selection, retaining the unique paired-role and exact-instantiation checks.
        let runtimeLinks =
            [ yield!
                  body.Functions
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole
                      |> Option.map (fun role ->
                          { Role = role
                            FunctionId = function'.FunctionId
                            OwnerTypeId = function'.OwnerTypeId
                            IsCleanup = function'.IsCleanup
                            HasReceiver = function'.HasReceiver
                            UnsafeCallerObligation = function'.UnsafeCallerObligation
                            CompilerPrimitive = function'.CompilerPrimitive
                            ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                            Ffi = false
                            ParameterRoles = function'.Parameters |> List.map _.Role
                            ParameterModes = function'.Parameters |> List.map _.Mode
                            ParameterTypes = function'.Parameters |> List.map _.Type
                            ResultType = function'.ResultType
                            FailureType = function'.FailureType
                            Execution = function'.Execution }))
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.RuntimeLinkRole
                      |> Option.map (fun role ->
                          { Role = role
                            FunctionId = function'.FunctionId
                            OwnerTypeId = function'.OwnerTypeId
                            IsCleanup = function'.IsCleanup
                            HasReceiver = function'.HasReceiver
                            UnsafeCallerObligation = function'.UnsafeCallerObligation
                            CompilerPrimitive = None
                            ConcurrencyPrimitive = function'.ConcurrencyPrimitive
                            Ffi = function'.Ffi.IsSome
                            ParameterRoles = function'.ParameterRoles
                            ParameterModes = function'.ParameterModes
                            ParameterTypes = function'.ParameterTypes
                            ResultType = function'.ResultType
                            FailureType = function'.FailureType
                            Execution = function'.Execution })) ]

        let nativeUses = nativeThreadUses body

        let nativeThreadPlan =
            if nativeUses.IsEmpty then
                Ok None
            else
                let exact role =
                    runtimeLinks |> List.filter (_.Role >> (=) role) |> List.tryExactlyOne

                let nativeLinks =
                    runtimeLinks
                    |> List.filter (fun function' ->
                        function'.Role = ForeignThreadStartSupport
                        || function'.Role = ForeignThreadJoinSupport)

                let one (values: Set<TypeId>) =
                    values |> Set.toList |> List.tryExactlyOne

                let hasSpawnUse =
                    nativeUses
                    |> List.exists (function
                        | NativeSpawnUse _ -> true
                        | _ -> false)

                // Structured children have their own carrier plans. Retained handle
                // templates are required only by retained spawn/join operations.
                let hasRetainedUse =
                    nativeUses
                    |> List.exists (function
                        | NativeSpawnUse _
                        | NativeJoinUse _ -> true
                        | _ -> false)

                let retainedTemplate templates =
                    if hasRetainedUse then one templates else Some builtins.Unit

                match
                    (if hasSpawnUse then
                         one threadTemplates.SpawnTypeTemplates
                     else
                         Some builtins.Unit),
                    retainedTemplate threadTemplates.HandleTypeTemplates,
                    retainedTemplate threadTemplates.OutcomeTypeTemplates,
                    exact ForeignThreadStartSupport,
                    exact ForeignThreadJoinSupport
                with
                | Some spawnTypeTemplate, Some handleTypeTemplate, Some outcomeTypeTemplate, Some start, Some join when
                    nativeLinks.Length = 2
                    ->
                    let common (function': RuntimeLinkFunction) =
                        function'.OwnerTypeId.IsNone
                        && not function'.IsCleanup
                        && not function'.HasReceiver
                        && not function'.UnsafeCallerObligation
                        && function'.CompilerPrimitive.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && not function'.Ffi
                        && function'.FailureType.IsNone
                        && function'.Execution = Direct

                    let nullableVoid typeId =
                        match Map.tryFind typeId definitions with
                        | Some { Kind = MirRawPointer(NullableMutablePointer, payload) } -> payload = builtins.CVoid
                        | _ -> false

                    let applications =
                        body.TypeApplications
                        |> List.map (fun application -> application.TypeId, application)
                        |> Map.ofList

                    let instantiation template arguments =
                        body.TypeApplications
                        |> List.filter (fun application ->
                            application.TemplateTypeId = template
                            && application.Arguments = arguments
                            && application.Concrete)
                        |> List.tryExactlyOne

                    let representedAsI32 typeId =
                        typeId = builtins.I32
                        || (match Map.tryFind typeId definitions with
                            | Some { Kind = MirOpaque representation } -> representation = builtins.I32
                            | _ -> false)

                    let outcomePlan resultType failureType =
                        match instantiation outcomeTypeTemplate [ resultType; failureType ] with
                        | Some application ->
                            match Map.tryFind application.TypeId definitions with
                            | Some { Kind = MirUnion
                                     Cases = [ completed; failed; panicked ] } ->
                                match completed.Fields, failed.Fields, panicked.Fields with
                                | [ completedValue ], [ failedError ], [ panickedReport ] when
                                    completedValue.Type = resultType
                                    && failedError.Type = failureType
                                    && representedAsI32 panickedReport.Type
                                    ->
                                    Ok
                                        { OutcomeType = application.TypeId
                                          FailureType = failureType
                                          CompletedCase = completed.CaseId
                                          CompletedValueField = completedValue.FieldId
                                          FailedCase = failed.CaseId
                                          FailedErrorField = failedError.FieldId
                                          PanickedCase = panicked.CaseId
                                          PanickedReportField = panickedReport.FieldId
                                          PanickedReportType = panickedReport.Type }
                                | _ -> Error "ABI016 invalid native Thread outcome cases"
                            | _ -> Error "ABI016 invalid native Thread outcome contract"
                        | None -> Error "ABI016 invalid native Thread outcome instantiation"

                    let handlePlan nativeHandleType resultType failureType handleType =
                        match Map.tryFind handleType applications, Map.tryFind handleType definitions with
                        | Some application,
                          Some { Kind = MirOpaque storageType
                                 MoveOnlyRoot = true
                                 MustDropRoot = true
                                 Fields = [ handleStorageField ] } when
                            application.TemplateTypeId = handleTypeTemplate
                            && application.Concrete
                            && application.Arguments = [ resultType; failureType ]
                            && handleStorageField.Type = storageType
                            ->
                            match Map.tryFind storageType definitions with
                            | Some { Kind = MirStruct
                                     Fields = [ nativeField; stateField ] } when
                                nativeField.Type = nativeHandleType && nullableVoid stateField.Type
                                ->
                                outcomePlan resultType failureType
                                |> Result.map (fun outcome ->
                                    { HandleType = handleType
                                      HandleStorageField = handleStorageField.FieldId
                                      StorageType = storageType
                                      NativeField = nativeField.FieldId
                                      StateField = stateField.FieldId
                                      Outcome = outcome })
                            | _ -> Error "ABI016 invalid native Thread handle storage contract"
                        | _ -> Error "ABI016 invalid native Thread handle contract"

                    let spawnPlan nativeHandleType spawnType workType resultType failureType =
                        let failureType = defaultArg failureType builtins.Unit

                        let sameCallable left right =
                            left = right
                            || (match Map.tryFind left definitions, Map.tryFind right definitions with
                                | Some { Kind = MirCallable left }, Some { Kind = MirCallable right } -> left = right
                                | _ -> false)

                        match Map.tryFind spawnType applications, Map.tryFind spawnType definitions with
                        | Some application,
                          Some { Kind = MirUnion
                                 Cases = [ started; notStarted ] } when
                            application.TemplateTypeId = spawnTypeTemplate
                            && application.Concrete
                            && application.Arguments = [ resultType; failureType ]
                            ->
                            match started.Fields, notStarted.Fields with
                            | [ startedHandle ], [ notStartedFailure ] ->
                                match
                                    Map.tryFind notStartedFailure.Type applications,
                                    Map.tryFind notStartedFailure.Type definitions
                                with
                                | Some failureApplication,
                                  Some { Kind = MirStruct
                                         Fields = [ failureWork; failureError ] } when
                                    failureApplication.Concrete
                                    && failureApplication.Arguments = [ resultType; failureType ]
                                    && sameCallable failureWork.Type workType
                                    ->
                                    match Map.tryFind failureError.Type definitions with
                                    | Some { Kind = MirUnion
                                             Cases = [ allocation; platform ] } ->
                                        match allocation.Fields, platform.Fields with
                                        | [ allocationError ], [ platformError ] when
                                            allocationError.Type = builtins.AllocError
                                            && platformError.Type = builtins.I32
                                            ->
                                            handlePlan nativeHandleType resultType failureType startedHandle.Type
                                            |> Result.map (fun handle ->
                                                { SpawnType = spawnType
                                                  WorkType = workType
                                                  StartedCase = started.CaseId
                                                  StartedHandleField = startedHandle.FieldId
                                                  NotStartedCase = notStarted.CaseId
                                                  NotStartedFailureField = notStartedFailure.FieldId
                                                  FailureType = notStartedFailure.Type
                                                  FailureWorkField = failureWork.FieldId
                                                  FailureErrorField = failureError.FieldId
                                                  StartErrorType = failureError.Type
                                                  AllocationErrorCase = allocation.CaseId
                                                  AllocationErrorField = allocationError.FieldId
                                                  PlatformErrorCase = platform.CaseId
                                                  PlatformErrorField = platformError.FieldId
                                                  HandleType = startedHandle.Type },
                                                handle)
                                        | _ -> Error "ABI016 invalid native Thread start-error cases"
                                    | _ -> Error "ABI016 invalid native Thread start-error contract"
                                | _ -> Error "ABI016 invalid native Thread start-failure contract"
                            | _ -> Error "ABI016 invalid native Thread spawn cases"
                        | _ -> Error "ABI016 invalid native Thread spawn contract"

                    let addExact key value values =
                        match Map.tryFind key values with
                        | None -> Ok(Map.add key value values)
                        | Some existing when existing = value -> Ok values
                        | Some _ -> Error "ABI016 conflicting native Thread instantiation contract"

                    let highLevelPlans nativeHandleType =
                        nativeUses
                        |> List.fold
                            (fun state use' ->
                                state
                                |> Result.bind (fun (handles, spawns) ->
                                    match use' with
                                    | NativeSpawnUse(spawnType, workType, resultType, failureType) ->
                                        spawnPlan nativeHandleType spawnType workType resultType failureType
                                        |> Result.bind (fun (spawn, handle) ->
                                            addExact handle.HandleType handle handles
                                            |> Result.bind (fun handles ->
                                                addExact spawn.SpawnType spawn spawns
                                                |> Result.map (fun spawns -> handles, spawns)))
                                    | NativeJoinUse(handleType, outcomeType, cleanupJoin) ->
                                        match Map.tryFind handleType applications with
                                        | Some { TemplateTypeId = template
                                                 Arguments = [ resultType; failureType ]
                                                 Concrete = true } when template = handleTypeTemplate ->
                                            handlePlan nativeHandleType resultType failureType handleType
                                            |> Result.bind (fun handle ->
                                                if
                                                    (cleanupJoin && outcomeType <> builtins.Unit)
                                                    || (not cleanupJoin && outcomeType <> handle.Outcome.OutcomeType)
                                                then
                                                    Error "ABI016 native Thread join outcome mismatch"
                                                else
                                                    addExact handle.HandleType handle handles
                                                    |> Result.map (fun handles -> handles, spawns))
                                        | _ -> Error "ABI016 invalid native Thread join instantiation"
                                    | NativeStructuredUse -> Ok(handles, spawns)
                                    | InvalidNativeThreadUse -> Error "ABI016 invalid native Thread carrier residue"))
                            (Ok(Map.empty, Map.empty))

                    match start.ParameterTypes, Map.tryFind start.ResultType definitions, join.ParameterTypes with
                    | [ callbackType; contextType ],
                      Some { Kind = MirUnion
                             Cases = [ started; failed ] },
                      [ joinHandleType ] when
                        common start
                        && common join
                        && start.ParameterRoles = [ Ordinary; Ordinary ]
                        && start.ParameterModes = [ Look; Look ]
                        && join.ParameterRoles = [ Ordinary ]
                        && join.ParameterModes = [ Take ]
                        && join.ResultType = builtins.Bool
                        && nullableVoid contextType
                        && started.Fields.Length = 1
                        && failed.Fields.Length = 1
                        && failed.Fields.Head.Type = builtins.I32
                        && joinHandleType = started.Fields.Head.Type
                        && (match Map.tryFind callbackType definitions with
                            | Some { Kind = MirCFunctionPointer(convention, [ parameter ], result) } ->
                                convention = (match targetKind with
                                              | WindowsX64 -> WinApi
                                              | LinuxX64Llvm -> C)
                                && parameter = contextType
                                && result = (match targetKind with
                                             | WindowsX64 -> builtins.U32
                                             | LinuxX64Llvm -> contextType)
                            | _ -> false)
                        && (match Map.tryFind joinHandleType definitions with
                            | Some { Kind = MirOpaque _
                                     MoveOnlyRoot = true } -> true
                            | _ -> false)
                        ->
                        highLevelPlans joinHandleType
                        |> Result.map (fun (handles, spawns) ->
                            let callbackConvention =
                                match targetKind with
                                | WindowsX64 -> "winapi"
                                | LinuxX64Llvm -> "c"

                            let abiDigest =
                                String.concat
                                    "|"
                                    [ "buk-native-thread-abi-v1"
                                      ProjectionCohort.current
                                      target.Triple
                                      target.DataLayout
                                      callbackConvention
                                      "one-shot-retained-callback-v1"
                                      "allocator-owned-control-v1"
                                      "internalabi-panic-report-i32-v1"
                                      "trap-fatal-process-v1"
                                      "crossing-send-share-v1"
                                      "structured-scope-slot-v2" ]
                                |> ContentHash.ofString
                                |> ContentHash.value

                            Some
                                { AbiDigest = abiDigest
                                  CallbackReturnsI32 = targetKind = WindowsX64
                                  StartFunctionId = start.FunctionId
                                  JoinFunctionId = join.FunctionId
                                  NativeHandleType = joinHandleType
                                  StartResultType = start.ResultType
                                  StartedCase = started.CaseId
                                  StartedHandleField = started.Fields.Head.FieldId
                                  FailedCase = failed.CaseId
                                  FailedErrorField = failed.Fields.Head.FieldId
                                  Handles = handles
                                  Spawns = spawns
                                  StructuredScopes = Map.empty
                                  StructuredScopeOwners = Map.empty
                                  StructuredChildren = Map.empty
                                  StructuredWork = Map.empty
                                  StructuredBodies = Map.empty })
                    | _ -> Error "ABI016 invalid native thread runtime-link contract"
                | _ -> Error "ABI016 native thread runtime-link roles must be unique and paired"

        nativeThreadPlan
        |> Result.bind (function
            | None -> Ok None
            | Some native ->
                try
                    let scopes, owners, children, work, bodies =
                        structuredPlans builtins definitions body

                    Ok(
                        Some
                            { native with
                                StructuredScopes = scopes
                                StructuredScopeOwners = owners
                                StructuredChildren = children
                                StructuredWork = work
                                StructuredBodies = bodies }
                    )
                with StructuredPlanFailure problem ->
                    Error problem)
