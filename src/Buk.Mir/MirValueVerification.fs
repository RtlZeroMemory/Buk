// What this file is:
// MirValueVerification owns MIR value shape and call authority checks.
// What it does:
// Checks values against current type, call and control-flow observations.
// Why and how:
// Expression checks consume the supplied type, call and CFG facts at one program point. They report shape or authority failures without scheduling blocks or admitting a program.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


module internal MirValueVerification =
    /// MIR006 for a value without its payload (MirValue.payloadPresent): the early gates
    /// (malformedFunction) and this verifier's fallback report it with one message.
    let malformedValueMessage =
        "MIR006 malformed value: a missing value or a string constant without its payload"

    /// A body holding a value no producer can build: a missing nested value or kind, or a
    /// string constant without its payload (Unchecked.defaultof, forged MIR). Every later
    /// pass hashes, compares or matches values structurally, which would throw on it, so the
    /// program verification (MirVerification) and each body's (MirFlowVerification) reject it
    /// with MIR006 before any of them reads a value (ruling BP-R93).
    let malformedFunction (function': MirFunction) =
        let rec malformed (value: MirValue) =
            obj.ReferenceEquals(value, null)
            || obj.ReferenceEquals(value.Kind, null)
            || not (MirValue.payloadPresent value)
            || (MirValue.children value |> List.exists malformed)

        function'.Blocks
        |> List.exists (fun block ->
            (block.Instructions
             |> List.exists (MirInstruction.values >> List.exists malformed))
            || (block.Terminator
                |> Option.exists (MirTerminator.values >> List.exists malformed)))

    open MirFacts

    let validDisjointResult
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (isMutablePlace: MirValue -> bool)
        (left: MirValue)
        (right: MirValue)
        (resultType: TypeId)
        =
        match Map.tryFind resultType fixedArrays, Map.tryFind right.Type fixedArrays with
        | Some result, Some indices when result.Length = indices.Length && indices.ElementTypeId = builtins.USize ->
            match Map.tryFind result.ElementTypeId typeDefinitions with
            | Some { Kind = MirMutView payload } ->
                match left.Kind, Map.tryFind left.Type typeDefinitions with
                | MirTransfer(true, _, source), _ ->
                    Map.tryFind source.Type typeDefinitions
                    |> Option.exists (fun definition -> definition.Kind = MirMutableSpan payload)
                | _, Some { Kind = MirMutableSpan sourcePayload } when sourcePayload = payload && isMutablePlace left ->
                    true
                | _ -> false
            | _ -> false
        | _ -> false

    let validCheckedBinaryFailure
        (builtins: BuiltinTypes)
        (authenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (isMutablePlace: MirValue -> bool)
        (operation: MirBinaryOperator)
        (left: MirValue)
        (right: MirValue)
        (resultType: TypeId)
        (failureType: TypeId)
        (outOfBounds: CaseId)
        (duplicate: CaseId)
        =
        operation = MirMutableSpanGetDisjointMut
        && Map.tryFind DisjointIndexErrorType authenticatedTypes = Some failureType
        && (Map.tryFind failureType typeDefinitions
            |> Option.exists (fun definition ->
                definition.Kind = MirEnum
                && definition.Cases
                   |> List.filter (fun case' -> case'.Fields.IsEmpty)
                   |> List.map _.CaseId
                   |> Set.ofList
                   |> (=) (set [ outOfBounds; duplicate ])
                && [ outOfBounds; duplicate ]
                   |> List.forall (fun caseId ->
                       Map.tryFind caseId cases
                       |> Option.exists (fun (owner, case') -> owner = failureType && case'.Fields.IsEmpty))))
        && validDisjointResult builtins typeDefinitions fixedArrays isMutablePlace left right resultType

    // Every value root a function evaluates, through the canonical traversals (BA3).
    let private functionValueRoots (function': MirFunction) =
        [ for block in function'.Blocks do
              for instruction in block.Instructions do
                  yield! MirInstruction.values instruction

                  match MirInstruction.argumentWindow instruction with
                  | Some(_, Some value) -> yield value
                  | _ -> ()

              yield! MirTerminator.blockValues block.Terminator ]

    // MIR021's shape: a sum construction names a case of its own type, with exactly that case's
    // payload arity.
    let private sumShapeHolds (cases: Map<CaseId, TypeId * MirCaseDefinition>) (value: MirValue) =
        match value.Kind with
        | MirSumCase(typeId, caseId, payload) ->
            match Map.tryFind caseId cases with
            | Some(owner, case) -> owner = typeId && case.Fields.Length = payload.Length
            | None -> false
        | _ -> true

    // Whether any value of the function breaks a shape rule (an explicit stack: values nest deeply).
    let private malformedShape cases (function': MirFunction) =
        let pending = Stack<MirValue>(functionValueRoots function')
        let mutable malformed = false

        while not malformed && pending.Count > 0 do
            let value = pending.Pop()

            if sumShapeHolds cases value then
                for child in MirValue.children value do
                    pending.Push child
            else
                malformed <- true

        malformed

    /// The context-free shape rules (PERF-VERIFY-001 T3.11, ruling R17): MIR021, a sum construction
    /// names a case of its own type with exactly that case's payload arity. MIR verification runs it
    /// over every effective function, in every policy, after its header checks and SemanticGeneric
    /// materialization and before any flow, borrow, relation-inference or provenance fact producer,
    /// whose payload walks presume it; verifyValue checks the same rule again with types. At
    /// SemanticGeneric admission the authority and P6 refinement checks run first (a source contract
    /// error dominates verifier invariants; ruling R56). No source program produces MIR021.
    let verifyShapes cases (functions: MirFunction list) =
        if functions |> List.exists (malformedShape cases) then
            Error "MIR021 invalid sum construction"
        else
            Ok()

    let verifyValue
        (builtins: BuiltinTypes)
        (authenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>)
        (validTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (crossingState: MirCrossingFacts)
        (fields: Map<FieldId, TypeId * TypeId>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (callableSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (compilerPrimitives: Map<FunctionId, CompilerPrimitive option>)
        (concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>)
        (concurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (functionRoles: Map<FunctionId, ParameterRole list>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        (opaqueOwnedTypes: Set<TypeId>)
        (importedOpaqueBodyIds: Set<FunctionId>)
        (opaqueAccessRows: Map<FunctionId, MirOpaqueAccess>)
        (sealedTypes: Set<TypeId>)
        (sealedOwnedTypes: Set<TypeId>)
        (currentFunctionId: FunctionId)
        (currentFunctionOwner: TypeId option)
        (opaqueTypes: Map<TypeId, TypeId>)
        (opaqueInterfaces: Map<TypeId, InterfaceId>)
        (checkWork: unit -> unit)
        (substitutionCatalog: MirSubstitutionCatalog)
        (typeFacts: MirTypeFacts)
        (callFacts: MirCallFacts)
        (boundaryTypes: MirBoundaryTypeFacts)
        (storageReachableTypes: Set<TypeId>)
        (requireClosureCleanup: bool)
        (constantParameters: Map<TypeId, TypeId>)
        (locals: Map<LocalId, TypeId>)
        (mutableLocals: Set<LocalId>)
        (assigned: Set<LocalId>)
        (caseFacts: Set<MirValue * CaseId>)
        (_importedFunctionTemplateIds: Set<FunctionId>)
        (invokeValues: Map<BlockId, TypeId * TypeId * BlockId * BlockId>)
        (flowFacts: MirFunctionFacts)
        (currentBlock: BlockId)
        (passedMode: PassingMode option)
        (value: MirValue)
        =
        let crossingFacts = MirFacts.queryCrossingFacts crossingState

        let substituteType =
            MirMaterialization.substituteWithCatalog checkWork substitutionCatalog

        let neverType = Map.tryFind NeverType authenticatedTypes

        let cleanupSafe = MirFacts.cleanupFunctionSafe typeFacts callFacts Set.empty
        let intrinsicCleanupSafe = MirFacts.validIntrinsicCleanup typeDefinitions
        let drainSafe = MirFacts.drainFunctionSafe typeFacts callFacts Set.empty
        let callableTargetSafe = MirCallContracts.callableTargetSafe typeFacts callFacts
        let mustDrop = typeFacts.RequiresCleanup
        let ownsStorage typeId = storageReachableTypes.Contains typeId

        let opaqueAccess =
            Map.tryFind currentFunctionId opaqueAccessRows
            |> Option.orElseWith (fun () ->
                Map.tryFind currentFunctionId functionApplications
                |> Option.bind (fun application -> Map.tryFind application.TemplateFunctionId opaqueAccessRows))
            |> Option.map id

        let importedBody =
            importedOpaqueBodyIds.Contains currentFunctionId || opaqueAccess.IsSome

        let opaqueReceiverMode typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirView _ } -> OpaqueView
            | Some { Kind = MirMutView _ } -> OpaqueMutView
            | _ -> OpaqueDirect

        let opaqueAccessAllowed owner =
            opaqueOwnedTypes.Contains owner || currentFunctionOwner = Some owner

        let applicationTemplate typeId =
            applicationTemplateWithFacts boundaryTypes typeId

        let opaqueConstructionAllowed typeId =
            let imported =
                match importedBody, opaqueAccess with
                | true, Some access ->
                    let direct = access.Construction.Contains typeId

                    let selectedApplication =
                        Map.tryFind typeId typeApplications
                        |> Option.exists (fun application ->
                            access.Construction
                            |> Set.exists (fun authorized ->
                                authorized = application.TemplateTypeId
                                || applicationTemplate authorized = Some application.TemplateTypeId))

                    direct || selectedApplication
                | _ -> false

            opaqueAccessAllowed typeId || imported

        let sealedConstructionAllowed typeId =
            sealedOwnedTypes.Contains typeId
            || (importedBody
                && (opaqueAccess
                    |> Option.exists (fun access ->
                        access.Construction.Contains typeId
                        || (Map.tryFind typeId typeApplications
                            |> Option.exists (fun application ->
                                access.Construction.Contains application.TemplateTypeId)))))

        let matchesApplicationField (application: MirTypeApplication) sourceOwner sourceField field =
            matchesApplicationFieldWithFacts boundaryTypes application sourceOwner sourceField field

        let importedOpaqueOperationAllowed owner field mode required =
            opaqueAccess
            |> Option.exists (fun access ->
                opaqueOperationAllowedWithFacts boundaryTypes access owner field mode required)

        let importedOpaqueFieldAccess owner field =
            opaqueAccess
            |> Option.exists (fun access ->
                let applicationFieldMatch =
                    Map.tryFind owner typeApplications
                    |> Option.exists (fun application ->
                        access.Fields
                        |> Set.exists (fun (sourceOwner, sourceField) ->
                            matchesApplicationField application sourceOwner sourceField field))

                access.Fields.Contains(owner, field) || applicationFieldMatch)

        let opaqueFieldAccessAllowed owner field mode required =
            opaqueAccessAllowed owner
            || (importedBody
                && importedOpaqueFieldAccess owner field
                && importedOpaqueOperationAllowed owner field mode required)

        let aggregateOwner typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(MirView payload)
            | Some(MirMutView payload) -> payload
            | _ -> typeId

        let fieldOperationAllowed (receiver: MirValue) (field: FieldId) operation =
            let owner = aggregateOwner receiver.Type

            match Map.tryFind owner typeDefinitions with
            | Some { Kind = MirOpaque _ } ->
                opaqueFieldAccessAllowed owner field (opaqueReceiverMode receiver.Type) operation
            | Some definition when definition.Sealed && operation <> AccessLook ->
                sealedOwnedTypes.Contains owner
                || currentFunctionOwner = Some owner
                || (importedBody
                    && importedOpaqueOperationAllowed owner field (opaqueReceiverMode receiver.Type) operation)
            | _ -> true

        let rec takeProjectionAllowed (candidate: MirValue) =
            match candidate.Kind with
            | MirTransfer(_, _, nested) -> takeProjectionAllowed nested
            | MirField(receiver, field) ->
                if fieldOperationAllowed receiver field AccessTake then
                    takeProjectionAllowed receiver
                else
                    Error "MIR018 invalid opaque field authority"
            | MirCasePayload(receiver, _, field, _) ->
                let owner = aggregateOwner receiver.Type

                if fieldOperationAllowed receiver field AccessTake then
                    takeProjectionAllowed receiver
                elif sealedTypes.Contains owner then
                    Error "MIR190 sealed payload extraction is module-owned"
                else
                    Error "MIR018 opaque payload extraction is module-owned"
            | _ -> Ok()

        let dominates = MirFacts.dominates flowFacts

        // HIR keeps Option[Self.Item]; catalog substitution rebuilds
        // Option[I.Item]. Iterator.Next await edges carry the HIR identity.
        let sameGenericConstructor left right =
            left = right
            || (match Map.tryFind left typeApplications, Map.tryFind right typeApplications with
                | Some leftApp, Some rightApp -> leftApp.TemplateTypeId = rightApp.TemplateTypeId
                | Some leftApp, None -> leftApp.TemplateTypeId = right
                | None, Some rightApp -> rightApp.TemplateTypeId = left
                | None, None -> false)

        let isInteger typeId =
            (IntegerConversion.admitted builtins typeId).IsSome

        let rec nominalDefinition visiting typeId =
            if Set.contains typeId visiting then
                None
            else
                let visiting = Set.add typeId visiting

                match Map.tryFind typeId typeDefinitions with
                | Some definition -> Some definition
                | None ->
                    match Map.tryFind typeId boundaryTypes.Templates with
                    | Some definition -> Some definition
                    | None ->
                        match Map.tryFind typeId typeApplications with
                        | Some application -> nominalDefinition visiting application.TemplateTypeId
                        | None ->
                            match Map.tryFind typeId boundaryTypes.ApplicationTemplates with
                            | Some templateId -> nominalDefinition visiting templateId
                            | None -> None

        let tagOnly typeId =
            match nominalDefinition Set.empty typeId with
            | Some definition ->
                match definition.Kind with
                | MirEnum
                | MirFlagsEnum -> definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty)
                | _ -> false
            | None -> false

        let flagsType typeId =
            match nominalDefinition Set.empty typeId with
            | Some definition -> definition.Kind = MirFlagsEnum && definition.FiniteScalar.IsSome
            | None -> false

        let authenticatedApplication identity typeId =
            match Map.tryFind identity authenticatedTypes, Map.tryFind typeId typeApplications with
            | Some template, Some application -> application.TemplateTypeId = template
            | _ -> false

        let validOption payload (result: MirTypeDefinition) =
            authenticatedApplication OptionType result.TypeId
            && (match result.Cases with
                | [ none; some ] -> none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                | _ -> false)

        let sendable typeId =
            crossingFacts typeId |> Set.contains SendRequired

        // The body's proven Copy bound (GC4): a Copy-bounded element is read by copy.
        let isCopy = typeFacts.Copy.Bound

        let rec isAllocatorImplementation visiting typeId =
            if typeId = builtins.Allocator then
                true
            elif Set.contains typeId visiting then
                false
            else
                Map.tryFind typeId typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOpaque representation -> isAllocatorImplementation (Set.add typeId visiting) representation
                    | _ -> false)

        let hasConcurrencySignature target primitive modes types result failure =
            Map.tryFind target concurrencyPrimitives = Some(Some primitive)
            && Map.tryFind target concurrencySignatures = Some(modes, types, result, failure)

        let callableSlotAdmits requiredType actualType =
            match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
            | Some { Kind = MirCallable required }, Some { Kind = MirCallable actual } ->
                CallableContract.argumentAdmits
                    neverType
                    (MirParameterPassing.borrowClassifier
                        builtins.StringView
                        (fun _ -> false)
                        typeDefinitions
                        fixedArrays)
                    true
                    required
                    actual
            | _ -> true

        let passedValue mode (passed: MirValue) =
            let checkedSlot slot =
                if slot |> Option.exists (callableSlotAdmits passed.Type >> not) then
                    Error "MIR018 invalid callable Change slot refinement"
                else
                    Ok passed

            match mode, passed.Kind with
            | Take, _ -> takeProjectionAllowed passed |> Result.map (fun () -> passed)
            | Change, MirLoadLocal local -> checkedSlot (Map.tryFind local locals)
            | Change, MirUnary(MirViewRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = MirMutView payload } when not (callableSlotAdmits passed.Type payload) ->
                    Error "MIR018 invalid callable Change slot refinement"
                | Some { Kind = MirMutView payload } when payload = passed.Type ->
                    match operand.Kind with
                    | MirField(receiver, field) when not (fieldOperationAllowed receiver field AccessChange) ->
                        Error "MIR018 invalid opaque field authority"
                    | _ -> Ok operand
                | _ -> Ok passed
            // A Look of the payload behind an exclusive view (a BA10 field alias) reads it in
            // place through the view's address, as a shared View's Look does.
            | Look, MirUnary(MirViewRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = MirMutView payload } when payload = passed.Type -> Ok operand
                | _ -> Ok passed
            | Change, MirField(receiver, field) ->
                if not (fieldOperationAllowed receiver field AccessChange) then
                    Error "MIR018 invalid opaque field authority"
                else
                    checkedSlot (Map.tryFind field fields |> Option.map snd)
            | _ -> Ok passed

        let rec place (candidate: MirValue) =
            match candidate.Kind with
            | MirLoadLocal _ -> true
            | MirField(receiver, _) ->
                place receiver
                || (Map.tryFind receiver.Type typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirView _
                        | MirMutView _ -> true
                        | _ -> false))
            | MirUnary(MirViewRead, address) ->
                match Map.tryFind address.Type typeDefinitions with
                | Some { Kind = MirView payload }
                | Some { Kind = MirMutView payload } -> payload = candidate.Type
                | _ -> false
            | _ -> false

        let mutablePlace = MirFacts.mutablePlace typeDefinitions mutableLocals

        let mutablePlaceOrScopedCallable =
            MirFacts.mutablePlaceOrScopedCallable typeDefinitions mutableLocals

        let callableTypeSatisfies requiredType actualType =
            match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
            | Some { Kind = MirCallable required }, Some { Kind = MirCallable actual } ->
                CallableContract.satisfies
                    (Map.tryFind NeverType typeFacts.Body.AuthenticatedTypes)
                    (MirParameterPassing.borrowClassifier
                        builtins.StringView
                        (fun _ -> false)
                        typeDefinitions
                        fixedArrays)
                    required
                    actual
            | _ -> false

        let closedThunkFields (captures: (FieldId * MirValue) list) =
            match captures with
            | [] -> true
            | _ ->
                let captured =
                    captures
                    |> List.map (fun (field, capture) ->
                        Map.tryFind field fields
                        |> Option.map (fun (owner, fieldType) -> owner, field, fieldType, capture.Type))

                match captured |> List.tryFind Option.isNone with
                | Some _ -> false
                | None ->
                    let captured = captured |> List.choose id
                    let owner, _, _, _ = captured.Head

                    captured
                    |> List.forall (fun (candidate, _, fieldType, captureType) ->
                        candidate = owner && fieldType = captureType)
                    && (Map.tryFind owner typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Kind = MirStruct
                            && definition.Cases.IsEmpty
                            && (definition.Fields |> List.map (fun field -> field.FieldId, field.Type)) = (captures
                                                                                                           |> List.map
                                                                                                               (fun
                                                                                                                   (field,
                                                                                                                    capture) ->
                                                                                                                   field,
                                                                                                                   capture.Type))))

        let singleFieldOwner (candidate: MirValue) =
            MirFacts.singleFieldRoot typeDefinitions isCopy candidate |> Option.isSome

        let rec verify (value: MirValue) =
            if not (validTypes.Contains value.Type) then
                Error "MIR001 invalid value type"
            else
                match value.Kind with
                | MirInt32Constant _ when value.Type = builtins.I32 -> Ok()
                | MirFloatConstant bits when
                    value.Type = builtins.F64
                    || (value.Type = builtins.F32 && bits <= uint64 System.UInt32.MaxValue)
                    ->
                    Ok()
                | MirInt64Constant number when IntegerConversion.signedConstantFits builtins value.Type number -> Ok()
                | MirScalarConstantRecipe term when
                    typeFacts.ExpectedPhase = SemanticGeneric && term.ValueType = value.Type
                    ->
                    Ok()
                | MirConstantParameter identity when Map.tryFind identity constantParameters = Some value.Type -> Ok()
                | MirUnsignedConstant number when IntegerConversion.unsignedConstantFits builtins value.Type number ->
                    Ok()
                | MirStringConstant _ when value.Type = builtins.StringView && MirValue.payloadPresent value -> Ok()
                | MirBooleanConstant _ when value.Type = builtins.Bool -> Ok()
                | MirUnitConstant when value.Type = builtins.Unit -> Ok()
                | MirScratchAllocator(_, KnownExtent _) when value.Type = builtins.Allocator -> Ok()
                // Generic MIR carries the authenticated const identity until its
                // materialization owner rechecks and resolves exact usize.
                | MirScratchAllocator(_, DependentExtent _) when value.Type = builtins.Allocator -> Ok()
                | MirLoadLocal local when
                    assigned.Contains local
                    && (Map.tryFind local locals
                        |> Option.exists (fun actualType ->
                            actualType = value.Type || callableTypeSatisfies value.Type actualType))
                    ->
                    Ok()
                | MirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                    if
                        value.Type = builtins.USize
                        && validTypes.Contains subject
                        && (typeFacts.ExpectedPhase = SemanticGeneric
                            || typeFacts.ExpectedPhase = Instantiated)
                        && validDischargeAddress
                            builtins
                            typeFacts.Body.AuthenticatedProtocols
                            interfaceMethods
                            typeFacts.Body.Conformances
                            typeFacts.Body.Interfaces
                            functionApplications
                            signatures
                            typeFacts.Body.SpecializationSelections
                            (fun candidate -> cleanupSafe candidate)
                            (arguments |> List.tryHead |> Option.defaultValue builtins.Unit)
                            value
                    then
                        Ok()
                    else
                        let detail =
                            match arguments with
                            | [] -> $"unknown slot #{FunctionId.value target} arity 0"
                            | payload :: _ ->
                                [ if value.Type <> builtins.USize then
                                      $"address-type #{TypeId.value value.Type}"
                                  if arguments.Length <> 1 then
                                      $"arity {arguments.Length}"
                                  if not (validTypes.Contains subject) then
                                      $"missing-subject #{TypeId.value subject}"
                                  if not (validTypes.Contains payload) then
                                      $"missing-payload #{TypeId.value payload}"
                                  if
                                      Map.tryFind DischargeProtocol typeFacts.Body.AuthenticatedProtocols
                                      <> Some interfaceId
                                      && not (
                                          typeFacts.Body.SpecializationSelections
                                          |> List.exists (fun selection ->
                                              selection.SubjectTypeId = subject
                                              && selection.InterfaceId = interfaceId
                                              && selection.BoundFunctionId = target)
                                      )
                                  then
                                      "protocol"
                                  if
                                      typeFacts.ExpectedPhase <> SemanticGeneric
                                      && typeFacts.ExpectedPhase <> Instantiated
                                  then
                                      $"phase {typeFacts.ExpectedPhase}" ]
                                |> function
                                    | [] -> "unmatched shape"
                                    | flags -> String.concat ", " flags

                        Error $"MIR078 invalid selected Discharge address ({detail})"
                | MirFunctionAddress target ->
                    let signature =
                        Map.tryFind target signatures
                        |> Option.orElseWith (fun () -> Map.tryFind target callableSignatures)

                    match Map.tryFind value.Type typeDefinitions, signature with
                    | Some { Kind = MirCFunctionPointer(_, parameters, result) }, Some targetSignature when
                        targetSignature = (List.replicate parameters.Length Look, parameters, result, None)
                        ->
                        Ok()
                    | Some { Kind = MirCallable contract }, Some targetSignature when
                        targetSignature = (contract.ParameterModes,
                                           contract.ParameterTypes,
                                           contract.ResultType,
                                           contract.FailureType)
                        && callableTargetSafe contract target
                        ->
                        Ok()
                    | _, Some _ when value.Type = builtins.USize -> Ok()
                    | _ -> Error "MIR078 invalid function-pointer address"
                | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                    let signature =
                        Map.tryFind target signatures
                        |> Option.orElseWith (fun () -> Map.tryFind target callableSignatures)

                    match Map.tryFind value.Type typeDefinitions, signature with
                    | Some { Kind = MirCallable contract }, Some(parameterModes, parameterTypes, result, failure) when
                        resultType = contract.ResultType
                        && failureType = contract.FailureType
                        && result = resultType
                        && failure = failureType
                        && callableTargetSafe contract target
                        && closedThunkFields captures
                        && parameterModes = ((captures
                                              |> List.map (
                                                  snd
                                                  >> fun capture ->
                                                      match capture.Kind with
                                                      | MirPass(_, mode, _, _, _) -> mode
                                                      | _ -> Look
                                              ))
                                             @ contract.ParameterModes)
                        && parameterTypes = (captures |> List.map (snd >> _.Type)) @ contract.ParameterTypes
                        ->
                        let capturesValid =
                            captures
                            |> List.mapi (fun index (field, capture) ->
                                match Map.tryFind field fields, capture.Kind with
                                | Some(_, fieldType), MirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && fieldType = capture.Type
                                    && passed.Type = capture.Type
                                    && (CallableContract.invocationAdmits contract.Invocation mode
                                        || (mode = Take && not retires && isCopy capture.Type))
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode passed
                                | _ -> Error "MIR079 invalid callable capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())

                        let captured =
                            captures
                            |> List.map (fun (field, value) ->
                                match value.Kind with
                                | MirPass(_, mode, retires, _, _) -> field, (value.Type, mode, retires)
                                | _ -> field, (value.Type, Look, false))
                            |> Map.ofList

                        let fieldValid field typeId =
                            Map.tryFind field captured
                            |> Option.exists (fun (capturedType, _, _) -> capturedType = typeId)

                        let actionValid =
                            function
                            | MirClosureDeferredThunk(target, actionCaptures) ->
                                cleanupSafe target
                                && (Map.tryFind target signatures
                                    |> Option.orElseWith (fun () -> Map.tryFind target callableSignatures)
                                    |> Option.exists (fun (modes, types, result, failure) ->
                                        modes = (actionCaptures |> List.map (fun (_, mode, _) -> mode))
                                        && types = (actionCaptures |> List.map (fun (_, _, typeId) -> typeId))
                                        && result = builtins.Unit
                                        && failure.IsNone))
                                && (actionCaptures
                                    |> List.forall (fun (field, _, typeId) -> fieldValid field typeId))
                            | MirClosureStaticCleanup(field, typeId, target) ->
                                fieldValid field typeId
                                && cleanupSafe target
                                && (Map.tryFind target signatures
                                    |> Option.orElseWith (fun () -> Map.tryFind target callableSignatures)
                                    |> Option.exists (fun (modes, types, result, failure) ->
                                        modes = [ Take ]
                                        && types = [ typeId ]
                                        && result = builtins.Unit
                                        && failure.IsNone))
                            | MirClosureIntrinsicCleanup(field, typeId, operation) ->
                                fieldValid field typeId && intrinsicCleanupSafe typeId operation
                            | MirClosureCallableCleanup(field, typeId) ->
                                fieldValid field typeId
                                && (Map.tryFind typeId typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirCallable contract -> contract.Invocation = Take
                                        | _ -> false))

                        let discharged =
                            cleanup.Actions
                            |> List.collect (function
                                | MirClosureDeferredThunk(_, actionCaptures) ->
                                    actionCaptures
                                    |> List.choose (fun (field, mode, _) -> if mode = Take then Some field else None)
                                | MirClosureStaticCleanup(field, _, _)
                                | MirClosureIntrinsicCleanup(field, _, _)
                                | MirClosureCallableCleanup(field, _) -> [ field ])

                        // An unmarked callable capture is a storage owner (CE1): the plan
                        // reclaims it, or disposes of it through the cleanup word when a moved
                        // `use` registration became its action. Every other Take callable and
                        // every MustDrop capture is an action.
                        let callableActionFields =
                            cleanup.Actions
                            |> List.choose (function
                                | MirClosureCallableCleanup(field, _) -> Some field
                                | MirClosureDeferredThunk _
                                | MirClosureStaticCleanup _
                                | MirClosureIntrinsicCleanup _ -> None)
                            |> Set.ofList

                        let takeCallable typeId =
                            Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract -> contract.Invocation = Take
                                | _ -> false)

                        let expectedDischarged =
                            captures
                            |> List.rev
                            |> List.choose (fun (field, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, _) when
                                    mustDrop capture.Type
                                    || (takeCallable capture.Type
                                        && (not (ownsStorage capture.Type) || callableActionFields.Contains field))
                                    ->
                                    Some field
                                | _ -> None)

                        // MIR079 (CE8): a closure typed as an unmarked callable holds an
                        // obligation-free environment, so its plan has no semantic action: no
                        // static `@cleanup`, deferred thunk or intrinsic discharge, and no
                        // nested `must_drop` callable cleanup. Its word runs only storage reclaim.
                        let obligationFreePlan =
                            contract.MustDrop
                            || (cleanup.Actions
                                |> List.forall (function
                                    | MirClosureCallableCleanup(_, typeId) -> not (mustDrop typeId)
                                    | MirClosureDeferredThunk _
                                    | MirClosureStaticCleanup _
                                    | MirClosureIntrinsicCleanup _ -> false))

                        let expectedReclaims =
                            captures
                            |> List.rev
                            |> List.choose (fun (field, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, _) when
                                    ownsStorage capture.Type && not (expectedDischarged |> List.contains field)
                                    ->
                                    Some(field, capture.Type)
                                | _ -> None)

                        let exactFields (actual: FieldId list) (expected: FieldId list) =
                            List.length actual = (actual |> Set.ofList |> Set.count)
                            && Set.ofList actual = Set.ofList expected

                        let originIds = cleanup.Origins |> List.map fst
                        let originActions = cleanup.Origins |> List.map snd

                        let originsExact =
                            (originIds |> Set.ofList |> Set.count) = originIds.Length
                            && originActions = cleanup.Actions
                            && (cleanup.Origins
                                |> List.forall (function
                                    | MirRegisteredCleanup _, _ -> true
                                    | MirCanonicalFieldCleanup(field, typeId),
                                      MirClosureStaticCleanup(owner, ownerType, _)
                                    | MirCanonicalFieldCleanup(field, typeId),
                                      MirClosureIntrinsicCleanup(owner, ownerType, _)
                                    | MirCanonicalFieldCleanup(field, typeId),
                                      MirClosureCallableCleanup(owner, ownerType) -> field = owner && typeId = ownerType
                                    | MirCanonicalLocalCleanup _, _ -> false
                                    | _ -> false))

                        if
                            Result.isOk capturesValid
                            && (not requireClosureCleanup
                                || (originsExact
                                    && obligationFreePlan
                                    && List.forall actionValid originActions
                                    && exactFields discharged expectedDischarged
                                    && cleanup.Reclaims.Length = (cleanup.Reclaims
                                                                  |> List.map fst
                                                                  |> Set.ofList
                                                                  |> Set.count)
                                    && Set.ofList cleanup.Reclaims = Set.ofList expectedReclaims))
                        then
                            Ok()
                        else
                            Error "MIR079 invalid callable closure cleanup plan"
                    | _ -> Error "MIR079 invalid callable closure"
                | MirTransfer(retires, cleanup, transferred) when transferred.Type = value.Type ->
                    match retires, cleanup, transferred.Kind with
                    | true, _, MirLoadLocal _ -> verify transferred
                    | true, _, _ when singleFieldOwner transferred ->
                        takeProjectionAllowed transferred |> Result.bind (fun () -> verify transferred)
                    | true, _, MirCasePayload _ ->
                        takeProjectionAllowed transferred |> Result.bind (fun () -> verify transferred)
                    | false, None, _ -> verify transferred
                    | _ -> Error "MIR056 invalid storage transfer"
                | MirCall(target, arguments) ->
                    match Map.tryFind target signatures, Map.tryFind target functionRoles with
                    | Some(parameterModes, parameterTypes, resultType, None), Some parameterRoles when
                        // A callable result may carry the contract it was coerced to (HIR026).
                        (resultType = value.Type || callableTypeSatisfies value.Type resultType)
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        && parameterRoles.Length = arguments.Length
                        ->
                        (arguments
                         |> List.sortBy (fun argument ->
                             match argument.Kind with
                             | MirPass(index, _, _, _, _) -> index
                             | _ -> -1)
                         |> List.mapi (fun index argument ->
                             let expectedMode = parameterModes[index]
                             let expectedType = parameterTypes[index]

                             let compatibleType actualType =
                                 actualType = expectedType
                                 || (parameterRoles[index] = StorageDestination
                                     && isAllocatorImplementation Set.empty actualType
                                     && isAllocatorImplementation Set.empty expectedType)

                             match argument.Kind with
                             | MirPass(parameterIndex, mode, retires, _, passed) when
                                 parameterIndex = index
                                 && mode = expectedMode
                                 && (mode = Take || not retires)
                                 && compatibleType argument.Type
                                 && compatibleType passed.Type
                                 && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                 ->
                                 verifyPassed mode passed
                             | _ ->
                                 let message =
                                     "MIR002 call argument passing mode mismatch at "
                                     + string index
                                     + " expectedType="
                                     + string (TypeId.value expectedType)
                                     + " actualType="
                                     + string (TypeId.value argument.Type)

                                 Error message)
                         |> List.tryFind Result.isError
                         |> Option.defaultValue (Ok()))
                    | Some(parameterModes, parameterTypes, resultType, failureType), _ ->
                        Error
                            $"MIR003 invalid call signature #{FunctionId.value target}: expected %A{parameterModes}/%A{parameterTypes} -> {TypeId.value resultType} fails %A{failureType}, found %A{arguments |> List.map (fun argument -> argument.Type)} -> {TypeId.value value.Type}"
                    | None, _ -> Error $"MIR003 invalid call target #{FunctionId.value target}"
                | MirCallableCall(callable, arguments) ->
                    match Map.tryFind callable.Type typeDefinitions with
                    | Some { Kind = MirCallable contract } when
                        (value.Type = contract.ResultType
                         || callableTypeSatisfies value.Type contract.ResultType)
                        && contract.FailureType.IsNone
                        && arguments.Length = contract.ParameterTypes.Length
                        ->
                        (match callable.Kind with
                         | MirPass(0, mode, retires, _, passed) when
                             mode = contract.Invocation
                             && callable.Type = passed.Type
                             && (mode = Take || not retires)
                             && (mode <> Change || mutablePlaceOrScopedCallable passed)
                             ->
                             verifyPassed mode passed
                         | _ -> Error "MIR079 invalid callable receiver")
                        |> Result.bind (fun () ->
                            arguments
                            |> List.sortBy (fun argument ->
                                match argument.Kind with
                                | MirPass(index, _, _, _, _) -> index
                                | _ -> -1)
                            |> List.mapi (fun index argument ->
                                match argument.Kind with
                                | MirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && mode = contract.ParameterModes[index]
                                    && argument.Type = contract.ParameterTypes[index]
                                    && passed.Type = contract.ParameterTypes[index]
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode passed
                                | _ -> Error "MIR079 invalid callable argument")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR079 invalid callable invocation"
                | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) when
                    validTypes.Contains subject
                    && (interfaceArguments |> List.forall validTypes.Contains)
                    && (Map.tryFind subject opaqueInterfaces |> Option.forall ((=) interfaceId))
                    && (Map.tryFind subject typeDefinitions
                        |> Option.forall (fun definition ->
                            match definition.Kind with
                            | MirErasedInterface erasedInterface -> erasedInterface = interfaceId
                            | _ -> true))
                    ->
                    let selectedMethod =
                        selectInterfaceMethod interfaceMethods functionApplications target

                    match selectedMethod with
                    | Some((owner, interface', method'), methodArguments) when owner = interfaceId ->
                        match
                            interfaceCallContract
                                substituteType
                                typeFacts.TypeApplications
                                interface'
                                method'
                                methodArguments
                                interfaceArguments
                                subject
                                (arguments |> List.map _.Type)
                        with
                        | None -> Error "MIR031 invalid interface call signature"
                        | Some contract when (specializedInterfaceFailure neverType method' contract).IsNone ->
                            let parameterTypes = method'.ParameterTypes |> List.map contract

                            let resultType = contract method'.ResultType

                            if
                                (resultType <> value.Type && not (callableTypeSatisfies value.Type resultType))
                                || method'.ParameterModes.Length <> arguments.Length
                                || parameterTypes.Length <> arguments.Length
                            then
                                Error "MIR031 invalid interface call signature"
                            else
                                arguments
                                |> List.sortBy (fun argument ->
                                    match argument.Kind with
                                    | MirPass(index, _, _, _, _) -> index
                                    | _ -> -1)
                                |> List.mapi (fun index argument ->
                                    let expectedMode = method'.ParameterModes[index]
                                    let expectedType = parameterTypes[index]

                                    match argument.Kind with
                                    | MirPass(parameterIndex, mode, retires, _, passed) when
                                        parameterIndex = index
                                        && mode = expectedMode
                                        && (mode = Take || not retires)
                                        && expectedType = argument.Type
                                        && expectedType = passed.Type
                                        && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                        ->
                                        verifyPassed mode passed
                                    | _ -> Error "MIR031 invalid interface call passing mode")
                                |> List.tryFind Result.isError
                                |> Option.defaultValue (Ok())
                        | Some _ -> Error "MIR031 invalid interface call signature"
                    | _ -> Error "MIR031 invalid interface call signature"
                | MirInterfaceCall(_, _, _, _, _) -> Error "MIR031 invalid interface call signature"
                | MirOpaquePack(implementer, nested) when
                    Map.tryFind value.Type opaqueTypes = Some implementer
                    && nested.Type = implementer
                    ->
                    verify nested
                | MirErasedPack(implementer, interfaceId, ({ Kind = MirLoadLocal _ } as nested)) when
                    nested.Type = implementer
                    && (Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition -> definition.Kind = MirErasedInterface interfaceId))
                    ->
                    verify nested
                | MirUnary(MirNegate, operand) when
                    IntegerConversion.admitted builtins value.Type |> Option.exists snd
                    && operand.Type = value.Type
                    ->
                    verify operand
                | MirUnary(MirNot, operand) when value.Type = builtins.Bool && operand.Type = builtins.Bool ->
                    verify operand
                | MirUnary(MirBitNot, operand) when
                    (isInteger operand.Type || flagsType operand.Type) && value.Type = operand.Type
                    ->
                    verify operand
                | MirUnary(MirIntegerConvert mode, operand) when
                    FiniteScalarConversion.admits
                        builtins
                        mode
                        operand.Type
                        value.Type
                        (Map.tryFind operand.Type typeDefinitions |> Option.bind _.FiniteScalar)
                        (Map.tryFind value.Type typeDefinitions
                         |> Option.exists (fun definition -> definition.Kind = MirFlagsEnum))
                        (Map.tryFind value.Type typeDefinitions |> Option.bind _.FiniteScalar)
                    ->
                    verify operand
                | MirUnary(MirNullPointer, operand) ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((NullableReadPointer | NullableMutablePointer), _) } when
                        operand.Type = builtins.Unit
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid null pointer construction"
                | MirUnary(MirPointerNullable, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirRawPointer(ReadPointer, source) },
                      Some { Kind = MirRawPointer(NullableReadPointer, target) }
                    | Some { Kind = MirRawPointer(MutablePointer, source) },
                      Some { Kind = MirRawPointer(NullableMutablePointer, target) } when source = target ->
                        verify operand
                    | _ -> Error "MIR080 invalid nullable pointer conversion"
                | MirUnary(MirPointerIsNotNull, operand) when value.Type = builtins.Bool ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((NullableReadPointer | NullableMutablePointer), _) } -> verify operand
                    | _ -> Error "MIR081 invalid nullable pointer test"
                | MirUnary(MirBorrowPlace, operand) ->
                    let trackedPlace = MirFacts.heldPlace operand || MirValue.isViewRead operand

                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirView payload } when payload = operand.Type && trackedPlace ->
                        verifyPassed Look operand
                    | _ -> Error "MIR070 invalid shared place capture"
                | MirUnary(MirViewRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirView payload } when value.Type = payload -> verify operand
                    | Some { Kind = MirMutView payload } when value.Type = payload && isCopy payload -> verify operand
                    // A write token held behind an exclusive view (a token bound through a
                    // nested pattern over a field, FR1 C9) is read in place as a reborrow, as
                    // one held in a field is (OD2b); the borrow walk follows it to what it views.
                    | Some { Kind = MirMutView payload } when
                        value.Type = payload && MirParameterPassing.writeToken typeDefinitions payload
                        ->
                        verify operand
                    | _ -> Error "MIR070 invalid Copy read through View"
                | MirUnary(MirPointerRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((ReadPointer | MutablePointer), payload) } when
                        value.Type = payload && isCopy payload
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid raw pointer read"
                | MirUnary(MirPointerTake, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirRawPointer(MutablePointer, payload) } when value.Type = payload -> verify operand
                    | _ -> Error "MIR079 invalid raw pointer take"
                | MirUnary(MirOwnedArrayAsPointer, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirOwnedArray payload }, Some { Kind = MirRawPointer(MutablePointer, pointed) } when
                        payload = pointed
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid OwnedArray stable pointer"
                | MirUnary(MirPointerReinterpret, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirRawPointer(sourceKind, _) }, Some { Kind = MirRawPointer(resultKind, _) } when
                        sourceKind = resultKind
                        && (sourceKind = ReadPointer
                            || sourceKind = MutablePointer
                            || sourceKind = NullableReadPointer
                            || sourceKind = NullableMutablePointer)
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid raw pointer reinterpretation"
                | MirUnary((MirViewFromRaw _ | MirMutViewFromRaw _ as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | MirViewFromRaw _, MirRawPointer(ReadPointer, payload), MirView viewed
                         | MirMutViewFromRaw _, MirRawPointer(MutablePointer, payload), MirMutView viewed ->
                             payload = viewed
                         | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR083 invalid raw view reconstruction"
                | MirUnary(MirAssumeNonNull, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirRawPointer(NullableReadPointer, payload) },
                      Some { Kind = MirRawPointer(ReadPointer, result) }
                    | Some { Kind = MirRawPointer(NullableMutablePointer, payload) },
                      Some { Kind = MirRawPointer(MutablePointer, result) } when payload = result -> verify operand
                    | _ -> Error "MIR079 invalid nullable pointer assumption"
                | MirUnary((MirOutTake | MirAssumeInit as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((OutValue | OutPointer), payload) } when
                        operation = MirOutTake && value.Type = payload
                        ->
                        verify operand
                    | Some { Kind = MirRawPointer(Uninitialized, payload) } when
                        operation = MirAssumeInit && value.Type = payload
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid output initialization transition"
                | MirUnary(MirUninitCreate, operand) ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((OutValue | Uninitialized), _) } when operand.Type = builtins.Unit ->
                        verify operand
                    | _ -> Error "MIR079 invalid uninitialized storage creation"
                | MirUnary(MirStringByteCount, operand) when
                    value.Type = builtins.USize && operand.Type = builtins.StringView
                    ->
                    verify operand
                | MirUnary(MirStringAsBytes, operand) ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSpan payload } when operand.Type = builtins.StringView && payload = builtins.U8 ->
                        verify operand
                    | _ -> Error "MIR070 invalid StringView.AsBytes"
                | MirUnary(MirBoxGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    // A Box behind a MutView (a borrowing pattern's binding over a mutable
                    // holder, BA10) is observed in place, as HIR verifies it.
                    | Some { Kind = MirBox payload }, Some { Kind = MirView viewed } when payload = viewed ->
                        verifyObserved operand
                    | _ -> Error "MIR070 invalid Box.Get address construction"
                | MirUnary(MirBoxGetMut, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirBox payload }, Some { Kind = MirMutView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR070 invalid Box.GetMut address construction"
                | MirUnary(MirBoxIntoInner, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirBox payload } when payload = value.Type -> verify operand
                    | _ -> Error "MIR070 invalid Box.IntoInner"
                // Failure-set casts move between flattened sets whose member lists nest; a
                // non-set member type is its one-member set. Never is never a member.
                | MirUnary(MirFailureSetCast, operand) ->
                    let members typeId =
                        match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
                        | Some(MirFailureSet members) -> Some members, true
                        | _ -> Some [ typeId ], false

                    match members operand.Type, members value.Type with
                    | (Some source, sourceSet), (Some target, targetSet) when
                        operand.Type <> value.Type
                        && (sourceSet || targetSet)
                        && not (List.isEmpty source)
                        && not (List.isEmpty target)
                        && (List.forall (fun member' -> List.contains member' target) source
                            || List.forall (fun member' -> List.contains member' source) target)
                        ->
                        verify operand
                    | _ -> Error "MIR084 invalid failure-set cast"
                | MirUnary(MirFailureSetTest members, operand) ->
                    match Map.tryFind operand.Type typeDefinitions |> Option.map _.Kind with
                    | Some(MirFailureSet owned) when
                        value.Type = builtins.Bool
                        && not members.IsEmpty
                        && List.distinct members = members
                        && List.forall (fun member' -> List.contains member' owned) members
                        ->
                        verify operand
                    | _ -> Error "MIR085 invalid failure-set membership test"
                | MirUnary(MirSharedGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirShared payload }, Some { Kind = MirView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR081 invalid Shared.Get address construction"
                // Retain and Downgrade observe their owner: one behind a write token (the field view
                // of a token's referent, `b.State.Retain()`) stays in place, as HIR's does
                // (SPAN-INDEX-VIEW-COPY-001, TV-15); no owner value leaves the view. Get through a
                // token is MutView.Get (Copy payloads, SEM039), never MirSharedGet.
                | MirUnary((MirSharedRetain | MirSharedDowngrade as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirShared payload }, Some result when
                        (operation = MirSharedRetain && result.Kind = MirShared payload)
                        || (operation = MirSharedDowngrade && result.Kind = MirWeak payload)
                        ->
                        verifyObserved operand
                    | _ -> Error "MIR081 invalid Shared ownership operation"
                | MirUnary((MirSharedRelease | MirWeakRelease as operation), operand) when value.Type = builtins.Unit ->
                    match operation, Map.tryFind operand.Type typeDefinitions with
                    | MirSharedRelease, Some { Kind = MirShared _ }
                    | MirWeakRelease, Some { Kind = MirWeak _ } -> verify operand
                    | _ -> Error "MIR081 invalid shared owner release"
                | MirUnary(MirWeakUpgrade, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirWeak payload }, Some result when
                        authenticatedApplication OptionType result.TypeId
                        && (match result.Cases with
                            | [ none; some ] ->
                                none.Fields.IsEmpty
                                && some.Fields.Length = 1
                                && (Map.tryFind some.Fields.Head.Type typeDefinitions
                                    |> Option.exists (fun definition -> definition.Kind = MirShared payload))
                            | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR081 invalid Weak.Upgrade result"
                | MirUnary((MirSpanCount | MirMutableSpanCount as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some definition when
                        value.Type = builtins.USize
                        && (match operation, definition.Kind with
                            | MirSpanCount, MirSpan _
                            | MirMutableSpanCount, MirMutableSpan _ -> true
                            | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span.Count"
                | MirUnary(MirMutableSpanAsSpan, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirMutableSpan payload }, Some { Kind = MirSpan viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR071 invalid MutableSpan.AsSpan"
                | MirUnary((MirSpanAsPointer | MirMutableSpanAsPointer as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | MirSpanAsPointer, MirSpan payload, MirRawPointer(ReadPointer, pointed)
                         | MirMutableSpanAsPointer, MirMutableSpan payload, MirRawPointer(MutablePointer, pointed) ->
                             payload = pointed
                         | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR080 invalid Span.AsPointer"
                | MirUnary(MirSpanUtf8View, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSpan payload } when payload = builtins.U8 && value.Type = builtins.StringView ->
                        verify operand
                    | _ -> Error "MIR074 invalid authenticated UTF-8 view"
                | MirUnary(MirFixedArrayCount, operand) when
                    fixedArrays.ContainsKey operand.Type && value.Type = builtins.USize
                    ->
                    verifyObserved operand
                | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan as operation), operand) ->
                    match
                        Map.tryFind operand.Type fixedArrays, Map.tryFind value.Type typeDefinitions, operand.Kind
                    with
                    | Some array, Some result, _ when
                        ((operation = MirFixedArrayAsSpan
                          && result.Kind = MirSpan array.ElementTypeId
                          && place operand)
                         || (operation = MirFixedArrayAsMutableSpan
                             && result.Kind = MirMutableSpan array.ElementTypeId
                             && mutablePlace operand))
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid fixed-array span construction"
                | MirUnary((MirSpanIter | MirMutableSpanIter | MirMutableSpanMut as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | MirSpanIter, MirSpan payload, MirSpan viewed
                         | MirMutableSpanIter, MirMutableSpan payload, MirSpan viewed
                         | MirMutableSpanMut, MirMutableSpan payload, MirMutableSpan viewed -> payload = viewed
                         | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span iterator construction"
                | MirUnary((MirSpanNext | MirMutableSpanNext as operation), operand) ->
                    let expectedPayload =
                        match Map.tryFind operand.Type typeDefinitions, operation with
                        | Some { Kind = MirSpan payload }, MirSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirMutView payload)
                            |> Option.map _.TypeId
                        | _ -> None

                    match expectedPayload, Map.tryFind value.Type typeDefinitions, operand.Kind with
                    | Some payload, Some result, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload result
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span iterator Next"
                | MirUnary((MirListCount | MirListCapacity | MirListIsEmpty as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirList _ } when
                        ((operation = MirListIsEmpty && value.Type = builtins.Bool)
                         || (operation <> MirListIsEmpty && value.Type = builtins.USize))
                        ->
                        verifyObserved operand
                    | Some { Kind = MirOwnedArray _ } when
                        operation <> MirListCapacity
                        && ((operation = MirListIsEmpty && value.Type = builtins.Bool)
                            || (operation = MirListCount && value.Type = builtins.USize))
                        ->
                        verifyObserved operand
                    | _ -> Error "MIR072 invalid List query"
                | MirUnary((MirListAsSpan | MirListAsMutableSpan as operation), operand) ->
                    let verifyReceiver = if operation = MirListAsSpan then verifyObserved else verify

                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verifyReceiver operand
                    | Some { Kind = MirOwnedArray payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verifyReceiver operand
                    | _ -> Error "MIR072 invalid List span construction"
                | MirUnary(MirListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some { Kind = MirList result } when payload = result ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, Some { Kind = MirOwnedArray result } when payload = result ->
                        verify operand
                    | _ -> Error "MIR072 invalid List.IntoIter"
                | MirUnary(MirListNext, operand) ->
                    let hasValidOption payload =
                        Map.tryFind value.Type typeDefinitions |> Option.exists (validOption payload)

                    match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                    | Some { Kind = MirList payload }, MirLoadLocal local when
                        mutableLocals.Contains local && hasValidOption payload
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, MirLoadLocal local when
                        mutableLocals.Contains local && hasValidOption payload
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List iterator Next"
                | MirUnary(MirOwnedArrayFromList, operand) ->
                    match
                        Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions, operand.Kind
                    with
                    | Some { Kind = MirList payload },
                      Some { Kind = MirOwnedArray result },
                      MirPass(0, Take, retires, _, passed) when
                        payload = result
                        && passed.Type = operand.Type
                        // Only a temporary moves in without retiring a binding.
                        && (retires
                            || (match passed.Kind with
                                | MirLoadLocal _ -> false
                                | _ -> true))
                        ->
                        verify passed
                    | _ -> Error "MIR072 invalid OwnedArray.FromList"
                | MirUnary(MirSmallListCreate, operand) ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList(payload, _, _) } when
                        operand.Type = builtins.USize
                        && (match operand.Kind with
                            | MirFunctionAddress target ->
                                Map.tryFind target callableSignatures
                                |> Option.exists (fun (modes, types, result, failure) ->
                                    modes = [ Take ]
                                    && types = [ payload ]
                                    && result = builtins.Unit
                                    && failure.IsNone
                                    && cleanupSafe target)
                            | MirInterfaceMethodAddress(_, _, _, [ argument ]) ->
                                argument = payload
                                && validDischargeAddress
                                    builtins
                                    typeFacts.Body.AuthenticatedProtocols
                                    interfaceMethods
                                    typeFacts.Body.Conformances
                                    typeFacts.Body.Interfaces
                                    functionApplications
                                    signatures
                                    typeFacts.Body.SpecializationSelections
                                    (fun candidate -> cleanupSafe candidate)
                                    payload
                                    operand
                            | _ -> false)
                        ->
                        verify operand
                    | Some { Kind = MirSmallList _ } when
                        operand.Type = builtins.USize
                        && (match operand.Kind with
                            | MirUnsignedConstant 0UL -> true
                            | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Create"
                | MirUnary(MirSmallListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirSmallList _ }, MirLoadLocal _
                    | Some { Kind = MirSmallListIterator _ }, MirLoadLocal _ when value.Type = builtins.Unit ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.DischargeRemaining"
                | MirUnary(MirListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirList _ }, MirLoadLocal _
                    | Some { Kind = MirOwnedArray _ }, MirLoadLocal _ when value.Type = builtins.Unit -> verify operand
                    | _ -> Error "MIR073 invalid collection DischargeRemaining"
                | MirUnary(MirCallableDischarge, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirCallable contract }, MirLoadLocal _ when
                        contract.Invocation = Take && value.Type = builtins.Unit
                        ->
                        verify operand
                    | _ -> Error "MIR079 invalid callable environment discharge"
                | MirUnary((MirSmallListCount | MirSmallListCapacity as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.USize -> verifyObserved operand
                    | _ -> Error $"MIR073 invalid SmallList query {operation}"
                | MirUnary(MirSmallListClear, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.Unit && mutablePlace operand ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Clear"
                | MirUnary(MirSmallListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ }, Some { Kind = MirSmallListIterator representation } when
                        representation = operand.Type
                        ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.IntoIter"
                | MirUnary((MirSmallListAsSpan | MirSmallListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList(payload, _, _) }, Some result when
                        (operation = MirSmallListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirSmallListAsMutableSpan
                            && result.Kind = MirMutableSpan payload
                            && mutablePlace operand)
                        ->
                        if operation = MirSmallListAsSpan then
                            verifyObserved operand
                        else
                            verify operand
                    | _ -> Error "MIR073 invalid SmallList span construction"
                | MirBinary(left, MirSmallListDrain, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = MirSmallList(payload, _, _) }, MirCall(target, captures) when
                        value.Type = builtins.Unit
                        && right.Type = builtins.Unit
                        && mutablePlace left
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun capture ->
                                             match capture.Kind with
                                             | MirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                        @ [ Take ]
                                && types = (captures |> List.map _.Type) @ [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && drainSafe target))
                        ->
                        verify left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun position capture ->
                                match capture.Kind with
                                | MirPass(index, mode, false, None, nested) when
                                    index = position
                                    && capture.Type = nested.Type
                                    && (mode <> Change || mutablePlace nested)
                                    && (mode <> Take || isCopy capture.Type)
                                    ->
                                    verify nested
                                | _ -> Error "MIR073 invalid SmallList.Drain capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR073 invalid SmallList.Drain"
                | MirBinary(left, MirSmallListRemove, right) ->
                    let hasValidOption payload =
                        Map.tryFind value.Type typeDefinitions |> Option.exists (validOption payload)

                    let payload =
                        match Map.tryFind left.Type typeDefinitions with
                        | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                        | Some { Kind = MirSmallListIterator representation } ->
                            match Map.tryFind representation typeDefinitions with
                            | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                            | _ -> None
                        | _ -> None

                    match payload with
                    | Some payload when right.Type = builtins.USize && mutablePlace left && hasValidOption payload ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR073 invalid SmallList.Remove"
                | MirBinary(left, MirStringGetByteChecked, right) ->
                    let validOption =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (validOption builtins.U8)

                    if left.Type = builtins.StringView && right.Type = builtins.USize && validOption then
                        verify left |> Result.bind (fun () -> verify right)
                    else
                        Error "MIR073 invalid StringView checked byte access"
                | MirBinary(left, (MirSpanFromRaw _ | MirMutableSpanFromRaw _ as operation), right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        right.Type = builtins.USize
                        && (match operation, source.Kind, result.Kind with
                            | MirSpanFromRaw _, MirRawPointer(ReadPointer, payload), MirSpan viewed
                            | MirMutableSpanFromRaw _, MirRawPointer(MutablePointer, payload), MirMutableSpan viewed ->
                                payload = viewed
                            | _ -> false)
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR083 invalid raw span reconstruction"
                | MirBinary(left, (MirSpanPrefix | MirSpanSuffix), right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSpan payload }, Some { Kind = MirSpan result }
                    | Some { Kind = MirMutableSpan payload }, Some { Kind = MirMutableSpan result } when
                        payload = result && right.Type = builtins.USize
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span partition"
                | MirBinary(left, (MirSpanSlice | MirMutableSpanSlice as operation), right) ->
                    let applicationPayload identity typeId =
                        match Map.tryFind identity authenticatedTypes, Map.tryFind typeId typeApplications with
                        | Some template, Some application when
                            application.TemplateTypeId = template && application.Arguments.Length = 1
                            ->
                            Some application.Arguments.Head
                        | _ -> None

                    let admitted =
                        match
                            operation,
                            Map.tryFind left.Type typeDefinitions |> Option.map _.Kind,
                            Map.tryFind value.Type typeDefinitions |> Option.map _.Kind,
                            applicationPayload RangeType right.Type
                        with
                        | MirSpanSlice, Some(MirSpan payload), Some(MirSpan result), Some boundPayload
                        | MirMutableSpanSlice,
                          Some(MirMutableSpan payload),
                          Some(MirMutableSpan result),
                          Some boundPayload -> payload = result && boundPayload = builtins.USize
                        | _ -> false

                    if admitted then
                        verify left |> Result.bind (fun () -> verify right)
                    else
                        Error "MIR071 invalid span slice"
                | MirBinary(left, MirMutableSpanSplitAt, right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirMutableSpan _ }, Some { Kind = MirTuple [ first; second ] } when
                        first = left.Type
                        && second = left.Type
                        && right.Type = builtins.USize
                        && (match left.Kind with
                            | MirLoadLocal _ -> true
                            | _ -> mutablePlace left)
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid MutableSpan.SplitAtMut"
                | MirBinary(left, MirMutableSpanGetDisjointMut, right) ->
                    let validResult =
                        validDisjointResult builtins typeDefinitions fixedArrays mutablePlace left right value.Type

                    if validResult then
                        verify left |> Result.bind (fun () -> verify right)
                    else
                        Error "MIR071 MutableSpan.GetDisjointMut is restricted to the authenticated source owner"
                | MirBinary(left, MirFixedArrayIndex, right) ->
                    let receiverKind = Map.tryFind left.Type typeDefinitions |> Option.map _.Kind

                    let arrayType =
                        match receiverKind with
                        | Some(MirView payload | MirMutView payload) -> payload
                        | _ -> left.Type

                    let element =
                        match Map.tryFind arrayType typeDefinitions |> Option.map _.Kind with
                        | Some(MirSpan payload) -> Some(payload, false)
                        | Some(MirMutableSpan payload) -> Some(payload, true)
                        | _ ->
                            Map.tryFind arrayType fixedArrays
                            |> Option.map (fun array ->
                                array.ElementTypeId,
                                (receiverKind = Some(MirMutView arrayType)
                                 || (receiverKind <> Some(MirView arrayType) && mutablePlace left)))

                    match element with
                    | Some(payload, writable) when right.Type = builtins.USize && place left ->
                        let validResult =
                            if
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirMutView payload)
                            then
                                writable
                            elif
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirView payload)
                            then
                                true // The source place was authenticated above.
                            else
                                isCopy payload && value.Type = payload

                        if validResult then
                            verify left |> Result.bind (fun () -> verify right)
                        else
                            Error "MIR073 invalid element index result"
                    | _ -> Error "MIR073 invalid element index"
                | MirBinary(storage, MirRetainedCallbackStart primitiveTarget, operand) ->
                    let validSpawn =
                        hasConcurrencySignature
                            primitiveTarget
                            RetainedCallbackStart
                            [ Take; Look ]
                            [ operand.Type; storage.Type ]
                            value.Type
                            None

                    match operand.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal _ }) when
                        validSpawn && isAllocatorImplementation Set.empty storage.Type
                        ->
                        verify storage |> Result.bind (fun () -> verify operand)
                    | MirClosedThunk(target, captures, resultType, failureType, _) when
                        validSpawn
                        && isAllocatorImplementation Set.empty storage.Type
                        && sendable resultType
                        && (failureType |> Option.forall sendable)
                        && (Map.tryFind operand.Type typeDefinitions
                            |> Option.exists (fun callable ->
                                match callable.Kind with
                                | MirCallable contract ->
                                    contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = resultType
                                    && contract.FailureType = Some(failureType |> Option.defaultValue builtins.Unit)
                                | _ -> false))
                        && closedThunkFields captures
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = List.replicate captures.Length Take
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        verify storage
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | MirPass(parameterIndex, Take, retires, cleanup, passed) when
                                    parameterIndex = index
                                    && passed.Type = capture.Type
                                    && sendable capture.Type
                                    && (retires || (cleanup.IsNone && isCopy capture.Type))
                                    ->
                                    verify passed
                                | _ -> Error "MIR078 invalid Thread.Spawn capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR078 invalid Thread.Spawn"
                | MirUnary(((MirProcessArgumentCount target | MirProcessArgument target) as operation), operand) ->
                    let primitive, modes, types, input =
                        match operation with
                        | MirProcessArgumentCount _ -> ProcessArgumentCount, [], [], builtins.Unit
                        | _ -> ProcessArgument, [ Look ], [ builtins.USize ], builtins.USize

                    if
                        operand.Type = input
                        && Map.tryFind target compilerPrimitives = Some(Some primitive)
                        && Map.tryFind target signatures = Some(modes, types, value.Type, None)
                    then
                        verify operand
                    else
                        Error "MIR078 invalid startup argument primitive"
                | MirUnary(MirRetainedCallbackFinish primitiveTarget, operand) ->
                    if
                        hasConcurrencySignature
                            primitiveTarget
                            RetainedCallbackFinish
                            [ Take ]
                            [ operand.Type ]
                            value.Type
                            None
                        && (match operand.Kind with
                            | MirTransfer(true, _, _)
                            | MirPass(_, Take, true, _, _) -> true
                            | _ -> false)
                    then
                        verify operand
                    else
                        Error "MIR078 invalid ThreadHandle.Join"
                | MirBinary(left, MirFixedArrayIntoIter, right) ->
                    match Map.tryFind left.Type fixedArrays, Map.tryFind value.Type typeDefinitions with
                    | Some array, Some { Kind = MirSmallListIterator representation } ->
                        match Map.tryFind representation typeDefinitions with
                        | Some { Kind = MirSmallList(payload, storage, capacity) } when
                            payload = array.ElementTypeId
                            && storage = array.TypeId
                            && capacity = array.Length
                            && right.Type = builtins.USize
                            ->
                            verify left |> Result.bind (fun () -> verify right)
                        | _ -> Error "MIR073 invalid fixed-array IntoIter representation"
                    | _ -> Error "MIR073 invalid fixed-array IntoIter"
                | MirBinary(left, operation, right) when
                    operation = MirSpanGetChecked
                    || operation = MirMutableSpanGetChecked
                    || operation = MirMutableSpanGetMutChecked
                    || operation = MirFixedArrayGetChecked
                    || operation = MirFixedArrayGetMutChecked
                    || operation = MirListGetChecked
                    ->
                    let expectedPayload =
                        match Map.tryFind left.Type typeDefinitions, operation with
                        | Some { Kind = MirSpan payload }, MirSpanGetChecked
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirList payload }, MirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirOwnedArray payload }, MirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanGetMutChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirMutView payload)
                            |> Option.map _.TypeId
                        | None, MirFixedArrayGetChecked ->
                            Map.tryFind left.Type fixedArrays
                            |> Option.bind (fun array ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = MirView array.ElementTypeId)
                                |> Option.map _.TypeId)
                        | None, MirFixedArrayGetMutChecked ->
                            Map.tryFind left.Type fixedArrays
                            |> Option.bind (fun array ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = MirMutView array.ElementTypeId)
                                |> Option.map _.TypeId)
                        | _ -> None

                    let hasValidOption payload =
                        Map.tryFind value.Type typeDefinitions |> Option.exists (validOption payload)

                    let validReceiver =
                        match operation with
                        | MirFixedArrayGetChecked -> place left
                        | MirFixedArrayGetMutChecked -> mutablePlace left
                        | _ -> true

                    match expectedPayload with
                    | Some payload when right.Type = builtins.USize && hasValidOption payload && validReceiver ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span checked access"
                | MirBinary(left, MirListAddReserved, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = MirList payload }, MirPass(0, Take, _, _, passed) when
                        right.Type = payload
                        && passed.Type = payload
                        && value.Type = builtins.Unit
                        && mutablePlace left
                        ->
                        verifyPassed Change left |> Result.bind (fun () -> verify passed)
                    | _ -> Error "MIR072 invalid List.AddReserved"
                | MirBinary(left, MirStructuredChildStart primitiveTarget, right) ->
                    let validPrimitive =
                        match
                            Map.tryFind primitiveTarget concurrencyPrimitives,
                            Map.tryFind primitiveTarget concurrencySignatures
                        with
                        | Some(Some StructuredChildStart),
                          Some([ Change; Take ], [ scopeType; workType ], resultType, None) ->
                            scopeType = left.Type
                            && resultType = value.Type
                            && (match Map.tryFind workType typeDefinitions with
                                | Some { Kind = MirCallable contract } ->
                                    contract.Scoped
                                    && contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = builtins.Unit
                                    && (match right.Kind with
                                        | MirClosedThunk(_, _, actualResult, actualFailure, _) ->
                                            actualResult = contract.ResultType && actualFailure = contract.FailureType
                                        | _ -> right.Type = workType)
                                | _ -> false)
                        | _ -> false

                    match
                        Map.tryFind left.Type typeApplications, Map.tryFind value.Type typeApplications, right.Kind
                    with
                    | Some scope, Some spawn, MirTransfer(true, _, { Kind = MirLoadLocal _ }) when
                        validPrimitive
                        && scope.Arguments.Length = 1
                        && spawn.Arguments = scope.Arguments
                        && mutablePlace left
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | Some scope, Some spawn, MirClosedThunk(target, captures, resultType, failureType, _) when
                        validPrimitive
                        && scope.Arguments.Length = 1
                        && spawn.Arguments = scope.Arguments
                        && resultType = builtins.Unit
                        && failureType = Some scope.Arguments.Head
                        && sendable scope.Arguments.Head
                        && mutablePlace left
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract ->
                                    contract.Scoped
                                    && contract.Invocation = Take
                                    && contract.ParameterModes.IsEmpty
                                    && contract.ParameterTypes.IsEmpty
                                    && contract.ResultType = builtins.Unit
                                    && contract.FailureType = failureType
                                | _ -> false))
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun (_, capture) ->
                                             match capture.Kind with
                                             | MirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        verify left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | MirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode passed
                                | _ -> Error "MIR078 invalid structured child capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR078 invalid structured child start"
                | MirBinary(left, MirScopeSpawn primitiveTarget, right) ->
                    let validRuntimeScope =
                        hasConcurrencySignature
                            primitiveTarget
                            RuntimeScopeSpawn
                            [ Change; Take ]
                            [ left.Type; right.Type ]
                            value.Type
                            None

                    let runtimeOutcome resultType failureType childType =
                        Map.tryFind childType typeDefinitions
                        |> Option.bind (fun child ->
                            match child.Kind, child.Fields with
                            | MirOpaque representation, [ field ] when field.Type = representation ->
                                Map.tryFind representation typeDefinitions
                            | _ -> None)
                        |> Option.exists (fun outcome ->
                            match outcome.Cases with
                            | completed :: failed :: _ ->
                                completed.Fields |> List.map _.Type = [ resultType ]
                                && (failureType
                                    |> Option.forall (fun expected -> failed.Fields |> List.map _.Type = [ expected ]))
                            | _ -> false)

                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions, right.Kind with
                    | Some scope, Some spawn, MirClosedThunk(target, captures, resultType, failureType, _) when
                        sendable resultType
                        && (failureType |> Option.forall sendable)
                        && mutablePlace left
                        // The closed environment is data; only the selected thunk
                        // establishes whether this synchronous child can execute.
                        && (Map.tryFind target typeFacts.Functions
                            |> Option.map (fun function' ->
                                if typeFacts.ExpectedPhase = SemanticGeneric then
                                    function'.PublishedExecution
                                else
                                    function'.Execution)
                            |> Option.orElseWith (fun () ->
                                Map.tryFind target typeFacts.Imports |> Option.map _.Execution)) = Some Direct
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun environment ->
                                environment.Fields
                                |> List.map (fun field -> field.FieldId, field.Type)
                                |> (=) (captures |> List.map (fun (field, capture) -> field, capture.Type))))
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun (_, capture) ->
                                             match capture.Kind with
                                             | MirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        && (if validRuntimeScope then
                                match
                                    Map.tryFind left.Type typeApplications,
                                    Map.tryFind value.Type typeApplications,
                                    scope.Fields,
                                    spawn.Cases
                                with
                                | Some scopeApplication,
                                  Some spawnApplication,
                                  [ _; capacityField; acceptedField ],
                                  [ started; capacity ] when
                                    scopeApplication.Arguments.Length = 1
                                    && spawnApplication.Arguments = [ resultType
                                                                      scopeApplication.Arguments.Head
                                                                      right.Type ]
                                    && capacityField.Type = builtins.USize
                                    && acceptedField.Type = builtins.USize
                                    && started.Fields.Length = 1
                                    && capacity.Fields |> List.map _.Type = [ right.Type ]
                                    ->
                                    runtimeOutcome resultType failureType started.Fields.Head.Type
                                | _ -> false
                            else
                                false)
                        ->
                        verify left
                        |> Result.bind (fun () ->
                            captures
                            |> List.mapi (fun index (_, capture) ->
                                match capture.Kind with
                                | MirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verifyPassed mode passed
                                | _ -> Error "MIR078 invalid Scope.Spawn capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR078 invalid Scope.Spawn"
                | MirBinary(left, MirViewReplace, right) ->
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = MirMutView payload } when right.Type = payload && value.Type = payload && place left ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR079 invalid authenticated view update"
                | MirBinary(left, MirPointerWrite, right) ->
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = MirRawPointer(MutablePointer, payload) } when
                        right.Type = payload && value.Type = builtins.Unit
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR079 invalid raw pointer write"
                | MirBinary(left, MirPointerOffset, right) ->
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((ReadPointer | MutablePointer), _) } when
                        right.Type = builtins.USize && value.Type = left.Type
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR079 invalid raw pointer offset"
                | MirStructuredCallbackScope(primitiveTarget, operands) ->
                    let parameterTypes =
                        Map.tryFind primitiveTarget concurrencySignatures
                        |> Option.map (fun (_, types, _, _) -> types)
                        |> Option.defaultValue []

                    let validDischarge =
                        match operands, parameterTypes with
                        | [ capacity; body; discharge; storage ], [ capacityType; bodyType; _; storageType ] when
                            capacity.Type = capacityType
                            && body.Type = bodyType
                            && storage.Type = storageType
                            ->
                            validDischargeAddress
                                builtins
                                typeFacts.Body.AuthenticatedProtocols
                                interfaceMethods
                                typeFacts.Body.Conformances
                                typeFacts.Body.Interfaces
                                functionApplications
                                signatures
                                typeFacts.Body.SpecializationSelections
                                cleanupSafe
                                bodyType
                                discharge
                        | _ -> false

                    let validPrimitive =
                        hasConcurrencySignature
                            primitiveTarget
                            StructuredCallbackScope
                            [ Look; Take; Look; Look ]
                            parameterTypes
                            value.Type
                            (Some builtins.AllocError)

                    match operands with
                    | [ capacity; body; discharge; storage ] when
                        validPrimitive && validDischarge && capacity.Type = builtins.USize
                        ->
                        let verifyConsumed (operand: MirValue) =
                            match operand.Kind with
                            | MirTransfer(true, None, ({ Kind = MirLoadLocal _ } as local)) -> verify local
                            | _ -> Error "MIR078 invalid structured callback owner transfer"

                        [ verify capacity; verifyConsumed body; verify discharge; verify storage ]
                        |> List.fold (fun state next -> state |> Result.bind (fun () -> next)) (Ok())
                    | [ _; _; _; _ ] ->
                        let dischargeDetail =
                            match operands, parameterTypes with
                            | [ _; body; discharge; _ ], [ _; bodyType; provider; _ ] ->
                                match discharge.Kind with
                                | MirFunctionAddress target ->
                                    let signature = Map.tryFind target signatures

                                    let selected =
                                        typeFacts.Body.SpecializationSelections
                                        |> List.tryFind (fun selection -> selection.BoundFunctionId = target)

                                    let selectedSubject =
                                        selected
                                        |> Option.map (fun selection -> TypeId.value selection.SubjectTypeId)
                                        |> Option.defaultValue -1

                                    $"fn sig={signature} cleanup={cleanupSafe target} usize={discharge.Type = builtins.USize} body=#{TypeId.value body.Type}/#{TypeId.value bodyType} provider=#{TypeId.value provider} selSubject={selectedSubject}"
                                | MirInterfaceMethodAddress(subject, _, _, arguments) ->
                                    $"iface subject=#{TypeId.value subject} provider=#{TypeId.value provider} args={arguments.Length}"
                                | _ -> "other-discharge"
                            | _ ->
                                $"arity operands={operands.Length} params={parameterTypes.Length} prim={validPrimitive} disc={validDischarge}"

                        Error $"MIR078 invalid structured callback scope ({dischargeDetail})"
                    | _ -> Error "MIR078 invalid structured callback scope"
                | MirAtomicOperation(operation, plan, operands) ->
                    let atomicPayload (receiver: MirValue) =
                        let rec payload typeId =
                            Map.tryFind typeId typeDefinitions
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | MirAtomic atomic -> Some atomic
                                | MirView atomic
                                | MirMutView atomic -> payload atomic
                                | _ -> None)

                        payload receiver.Type

                    let orderValue expectedIdentity (order: MirValue) =
                        let order =
                            match order.Kind with
                            | MirPass(_, _, _, _, passed) -> passed
                            | _ -> order

                        match Map.tryFind order.Type typeDefinitions, order.Kind with
                        | Some definition, MirSumCase(typeId, caseId, []) when typeId = order.Type ->
                            let index = definition.Cases |> List.tryFindIndex (_.CaseId >> (=) caseId)

                            match expectedIdentity, definition.Cases.Length, index with
                            | LoadOrderType, 3, Some 0
                            | StoreOrderType, 3, Some 0
                            | RmwOrderType, 5, Some 0
                            | CompareFailureOrderType, 3, Some 0 -> Some AtomicRelaxed
                            | LoadOrderType, 3, Some 1
                            | RmwOrderType, 5, Some 1
                            | CompareFailureOrderType, 3, Some 1 -> Some AtomicAcquire
                            | StoreOrderType, 3, Some 1
                            | RmwOrderType, 5, Some 2 -> Some AtomicRelease
                            | RmwOrderType, 5, Some 3 -> Some AtomicAcquireRelease
                            | LoadOrderType, 3, Some 2
                            | StoreOrderType, 3, Some 2
                            | RmwOrderType, 5, Some 4
                            | CompareFailureOrderType, 3, Some 2 -> Some AtomicSequentiallyConsistent
                            | _ -> None
                        | _ -> None

                    let validShape =
                        match operation, operands with
                        | AtomicIsAlwaysLockFree, [] ->
                            value.Type = builtins.Bool && plan = { Orders = []; ResultCases = None }
                        | AtomicCreate, [ initial ] ->
                            Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Kind = MirAtomic initial.Type
                                && plan = { Orders = []; ResultCases = None })
                        | AtomicLoad, [ receiver; order ] ->
                            atomicPayload receiver = Some value.Type
                            && plan.Orders = (orderValue LoadOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                        | AtomicStore, [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && value.Type = builtins.Unit
                            && plan.Orders = (orderValue StoreOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                        | (AtomicExchange | AtomicFetchAdd), [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && value.Type = desired.Type
                            && plan.Orders = (orderValue RmwOrderType order |> Option.toList)
                            && plan.ResultCases.IsNone
                            && (operation <> AtomicFetchAdd || desired.Type <> builtins.Bool)
                        | (AtomicCompareExchange | AtomicCompareExchangeWeak),
                          [ receiver; expected; desired; success; failure ] ->
                            atomicPayload receiver = Some expected.Type
                            && desired.Type = expected.Type
                            && (match
                                    orderValue RmwOrderType success,
                                    orderValue CompareFailureOrderType failure,
                                    plan.ResultCases,
                                    Map.tryFind value.Type typeDefinitions
                                with
                                | Some successOrder, Some failureOrder, Some resultCases, Some definition ->
                                    AtomicSemantics.validComparison successOrder failureOrder
                                    && plan.Orders = [ successOrder; failureOrder ]
                                    && definition.Cases.Length = (if operation = AtomicCompareExchange then 2 else 3)
                                    && resultCases.Exchanged = definition.Cases[0].CaseId
                                    && resultCases.Mismatch = definition.Cases[1].CaseId
                                    && resultCases.Spurious = (if operation = AtomicCompareExchange then
                                                                   None
                                                               else
                                                                   Some definition.Cases[2].CaseId)
                                | _ -> false)
                        | _ -> false

                    if validShape then
                        let verifyArgument index (operand: MirValue) =
                            match operand.Kind with
                            | MirPass(actual, Look, false, None, passed) when actual = index -> verify passed
                            | _ -> Error "MIR083 invalid atomic argument"

                        let verified =
                            match operation, operands with
                            | AtomicIsAlwaysLockFree, [] -> []
                            | AtomicCreate, [ initial ] -> [ verifyArgument 0 initial ]
                            | AtomicLoad, [ receiver; order ] -> [ verify receiver; verifyArgument 0 order ]
                            | AtomicStore, [ receiver; desired; order ]
                            | (AtomicExchange | AtomicFetchAdd), [ receiver; desired; order ] ->
                                [ verify receiver; verifyArgument 0 desired; verifyArgument 1 order ]
                            | (AtomicCompareExchange | AtomicCompareExchangeWeak),
                              [ receiver; expected; desired; success; failure ] ->
                                [ verify receiver
                                  verifyArgument 0 expected
                                  verifyArgument 1 desired
                                  verifyArgument 2 success
                                  verifyArgument 3 failure ]
                            | _ -> [ Error "MIR083 invalid atomic operation" ]

                        verified |> List.tryFind Result.isError |> Option.defaultValue (Ok())
                    else
                        Error "MIR083 invalid atomic operation"
                | MirFloatOperation(operation, operands) ->
                    if
                        FloatOperation.valid
                            builtins
                            operation
                            value.Type
                            (List.map (fun (operand: MirValue) -> operand.Type) operands)
                    then
                        operands
                        |> List.map verify
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    else
                        Error "MIR004 invalid float operation"
                | MirIntegerNamed(operation, operands) ->
                    let signed typeId =
                        IntegerConversion.admitted builtins typeId |> Option.exists snd

                    let width typeId =
                        IntegerConversion.admitted builtins typeId |> Option.map fst

                    let hashState typeId =
                        Map.tryFind HashStateType authenticatedTypes = Some typeId

                    let optionResult payload =
                        Map.tryFind value.Type typeDefinitions |> Option.exists (validOption payload)

                    let verifyOperands expected =
                        if operands.Length <> expected then
                            Error "MIR004 invalid arithmetic"
                        else
                            operands
                            |> List.fold (fun state operand -> state |> Result.bind (fun () -> verify operand)) (Ok())

                    match operation, operands with
                    | IntegerHashMix, [ state; bits ] when
                        hashState state.Type
                        && value.Type = state.Type
                        && (isInteger bits.Type || tagOnly bits.Type)
                        ->
                        verifyOperands 2
                    | IntegerHashSeed, [ bits ] when hashState value.Type && bits.Type = builtins.U32 ->
                        verifyOperands 1
                    | IntegerWrappingNeg, [ operand ] when signed operand.Type && value.Type = operand.Type ->
                        verifyOperands 1
                    | (IntegerLeadingZeros | IntegerTrailingZeros | IntegerPopCount), [ operand ] when
                        isInteger operand.Type && value.Type = builtins.U32
                        ->
                        verifyOperands 1
                    | IntegerByteSwap, [ operand ] when isInteger operand.Type && value.Type = operand.Type ->
                        verifyOperands 1
                    | (IntegerToLittleEndianBytes | IntegerToBigEndianBytes), [ operand ] ->
                        match width operand.Type, Map.tryFind value.Type fixedArrays with
                        | Some bits, Some array when
                            isInteger operand.Type
                            && array.ElementTypeId = builtins.U8
                            && array.Length = KnownExtent(uint64 (bits / 8))
                            ->
                            verifyOperands 1
                        | _ -> Error "MIR004 invalid arithmetic"
                    | (IntegerFromLittleEndianBytes | IntegerFromBigEndianBytes), [ bytes ] ->
                        match width value.Type, Map.tryFind bytes.Type fixedArrays with
                        | Some bits, Some array when
                            isInteger value.Type
                            && array.ElementTypeId = builtins.U8
                            && array.Length = KnownExtent(uint64 (bits / 8))
                            ->
                            verifyOperands 1
                        | _ -> Error "MIR004 invalid arithmetic"
                    | (IntegerRotateLeft | IntegerRotateRight), [ operand; count ] when
                        isInteger operand.Type && count.Type = builtins.U32 && value.Type = operand.Type
                        ->
                        verifyOperands 2
                    | IntegerCheckedShl, [ operand; count ] when
                        isInteger operand.Type && count.Type = builtins.U32 && optionResult operand.Type
                        ->
                        verifyOperands 2
                    | (IntegerCheckedAdd | IntegerCheckedSub | IntegerCheckedMul | IntegerCheckedDiv), [ left; right ] when
                        isInteger left.Type && left.Type = right.Type && optionResult left.Type
                        ->
                        verifyOperands 2
                    | (IntegerWrappingAdd | IntegerWrappingSub | IntegerWrappingMul | IntegerSaturatingAdd | IntegerSaturatingSub | IntegerSaturatingMul),
                      [ left; right ] when isInteger left.Type && left.Type = right.Type && value.Type = left.Type ->
                        verifyOperands 2
                    | _ -> Error "MIR004 invalid arithmetic"
                | MirBinary(left, MirRangeContains, right) ->
                    let applicationPayload identity typeId =
                        match Map.tryFind identity authenticatedTypes, Map.tryFind typeId typeApplications with
                        | Some template, Some application when
                            application.TemplateTypeId = template && application.Arguments.Length = 1
                            ->
                            Some application.Arguments.Head
                        | _ -> None

                    let payload =
                        applicationPayload RangeType left.Type
                        |> Option.orElseWith (fun () -> applicationPayload RangeInclusiveType left.Type)

                    match payload with
                    | Some payload when isInteger payload && right.Type = payload && value.Type = builtins.Bool ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR080 invalid range Contains"
                | MirBinary(left, MirRangeIterStepBy, right) ->
                    let applicationPayload identity typeId =
                        match Map.tryFind identity authenticatedTypes, Map.tryFind typeId typeApplications with
                        | Some template, Some application when
                            application.TemplateTypeId = template && application.Arguments.Length = 1
                            ->
                            Some application.Arguments.Head
                        | _ -> None

                    match applicationPayload RangeIterType left.Type with
                    | Some payload when isInteger payload && right.Type = builtins.USize && value.Type = left.Type ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR080 invalid range StepBy"
                | MirBinary(left, operation, right) when
                    left.Type = right.Type || operation = MirShiftLeft || operation = MirShiftRight
                    ->
                    let arithmetic =
                        match operation with
                        | MirAdd
                        | MirSubtract
                        | MirMultiply
                        | MirDivide
                        | MirRemainder
                        | MirBitAnd
                        | MirBitOr
                        | MirBitXor -> true
                        | _ -> false

                    let shift = operation = MirShiftLeft || operation = MirShiftRight
                    let logical = operation = MirAnd
                    let comparison = not arithmetic && not logical && not shift

                    if shift then
                        if
                            not (isInteger left.Type)
                            || right.Type <> builtins.U32
                            || value.Type <> left.Type
                        then
                            Error "MIR004 invalid arithmetic"
                        else
                            verify left |> Result.bind (fun () -> verify right)
                    elif
                        (operation = MirBitAnd || operation = MirBitOr || operation = MirBitXor)
                        && left.Type = right.Type
                        && value.Type = left.Type
                        && flagsType left.Type
                    then
                        verify left |> Result.bind (fun () -> verify right)
                    elif
                        (operation = MirEqual || operation = MirNotEqual)
                        && left.Type = right.Type
                        && value.Type = builtins.Bool
                        && tagOnly left.Type
                    then
                        verify left |> Result.bind (fun () -> verify right)
                    elif arithmetic && (not (isInteger left.Type) || value.Type <> left.Type) then
                        Error "MIR004 invalid arithmetic"
                    elif logical && (left.Type <> builtins.Bool || value.Type <> builtins.Bool) then
                        Error "MIR024 invalid logical operation"
                    elif
                        comparison
                        && (value.Type <> builtins.Bool
                            || (not (isInteger left.Type)
                                && not (FloatOperation.isFloat builtins left.Type)
                                && left.Type <> builtins.Bool
                                && left.Type <> builtins.Rune))
                    then
                        Error "MIR005 invalid comparison"
                    else
                        verify left |> Result.bind (fun () -> verify right)
                | MirProduct(typeId, _) when
                    Map.tryFind RangeIterType authenticatedTypes
                    |> Option.exists (fun template ->
                        Map.tryFind typeId typeApplications
                        |> Option.exists (fun application ->
                            application.TemplateTypeId = template && application.Arguments.Length = 1))
                    ->
                    Error $"MIR017 invalid product type #{TypeId.value typeId}"
                | MirProduct(typeId, values) when typeId = value.Type ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirOpaque _ } when not (opaqueConstructionAllowed typeId) ->
                        Error "MIR017 opaque product construction is module-owned"
                    | Some _ when sealedTypes.Contains typeId && not (sealedConstructionAllowed typeId) ->
                        Error "MIR190 sealed product construction is module-owned"
                    | Some definition when
                        (definition.Kind = MirStruct
                         || definition.Kind = MirViewStruct
                         || (match definition.Kind with
                             | MirTuple _ -> true
                             | _ -> false)
                         || (match definition.Kind with
                             | MirOpaque _ -> true
                             | _ -> false))
                        && definition.Fields.Length = values.Length
                        ->
                        List.zip definition.Fields values
                        |> List.map (fun (field, (fieldId, fieldValue)) ->
                            if field.FieldId <> fieldId || field.Type <> fieldValue.Type then
                                let rec describe typeId =
                                    match Map.tryFind typeId typeApplications with
                                    | Some application ->
                                        let arguments = application.Arguments |> List.map describe |> String.concat ","

                                        let templateName =
                                            Map.tryFind application.TemplateTypeId typeDefinitions
                                            |> Option.map _.Name
                                            |> Option.defaultValue "slot"

                                        $"App({templateName}#{TypeId.value application.TemplateTypeId}[{arguments}])"
                                    | None ->
                                        match Map.tryFind typeId typeDefinitions with
                                        | Some { Kind = MirCallable contract } ->
                                            let failure =
                                                contract.FailureType |> Option.map describe |> Option.defaultValue "-"

                                            let parameterDescriptions =
                                                contract.ParameterTypes |> List.map describe |> String.concat ","

                                            $"fn({parameterDescriptions})->{describe contract.ResultType}!{failure}"
                                        | Some definition -> $"{definition.Name}#{TypeId.value definition.TypeId}"
                                        | None -> $"#{TypeId.value typeId}"

                                let fieldDescription = describe field.Type
                                let valueDescription = describe fieldValue.Type
                                let ownerDescription = describe typeId

                                Error
                                    $"MIR016 invalid product field {field.Name} owner={ownerDescription} field=#{TypeId.value field.Type} {fieldDescription} value=#{TypeId.value fieldValue.Type} {valueDescription}"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error $"MIR017 invalid product type #{TypeId.value typeId}"
                | MirFixedArrayValue values ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when
                        array.Length = KnownExtent(uint64 values.Length)
                        && values |> List.forall (fun item -> item.Type = array.ElementTypeId)
                        ->
                        values
                        |> List.map verify
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR074 invalid fixed-array literal"
                | MirFixedArrayRepeat(item, length) ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when array.Length = length && item.Type = array.ElementTypeId && isCopy item.Type ->
                        verify item
                    | _ -> Error "MIR075 invalid fixed-array repeat literal"
                | MirField(receiver, field) ->
                    let receiverDefinition = Map.tryFind receiver.Type typeDefinitions

                    let operation =
                        match Map.tryFind value.Type typeDefinitions with
                        | Some { Kind = MirMutView _ } -> AccessChange
                        | _ -> AccessLook

                    let owner =
                        receiverDefinition
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | MirStruct
                            | MirViewStruct
                            | MirTuple _
                            | MirOpaque _ -> Some receiver.Type
                            | MirView payload
                            | MirMutView payload -> Some payload
                            | _ -> None)

                    match owner |> Option.bind (fun owner -> Map.tryFind owner typeDefinitions) with
                    | Some definition when
                        (definition.Sealed
                         || (match definition.Kind with
                             | MirOpaque _ -> true
                             | _ -> false))
                        && not (fieldOperationAllowed receiver field operation)
                        ->
                        Error "MIR018 invalid opaque field authority"
                    | Some definition when
                        definition.Kind = MirStruct
                        || definition.Kind = MirViewStruct
                        || (match definition.Kind with
                            | MirTuple _ -> true
                            | _ -> false)
                        || (match definition.Kind with
                            | MirOpaque _ -> true
                            | _ -> false)
                        ->
                        match definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field) with
                        | Some field ->
                            let projectedType kind =
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = kind field.Type)
                                |> Option.map _.TypeId

                            // A field that holds a view token is read as that token
                            // through any receiver; the backend lends a field only for a
                            // View/MutView of its declared type.
                            let heldToken =
                                match Map.tryFind field.Type typeDefinitions |> Option.map _.Kind with
                                | Some(MirView _ | MirMutView _ | MirMutableSpan _) -> true
                                | _ -> false

                            let expectedTypes =
                                [ if isCopy field.Type || heldToken then
                                      field.Type

                                  match receiverDefinition with
                                  | Some { Kind = MirView _ } -> yield! projectedType MirView |> Option.toList
                                  | Some { Kind = MirMutView _ } -> yield! projectedType MirMutView |> Option.toList
                                  | _ when not (isCopy field.Type) -> field.Type
                                  | _ -> () ]

                            let directBorrow =
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun result ->
                                    match result.Kind with
                                    | MirView payload -> payload = field.Type
                                    | MirMutView payload -> payload = field.Type && mutablePlace receiver
                                    | _ -> false)

                            let symbolicCallable =
                                match
                                    Map.tryFind value.Type typeDefinitions, Map.tryFind field.Type typeDefinitions
                                with
                                | Some { Kind = MirCallable actual }, Some { Kind = MirCallable expected } ->
                                    actual.UnsafeCallerObligation = expected.UnsafeCallerObligation
                                    && actual.Scoped = expected.Scoped
                                    && actual.Escaping = expected.Escaping
                                    // CE2: an unmarked value widens into a `must_drop` field,
                                    // never the reverse (the twin of CallableContract.satisfies).
                                    && (expected.MustDrop || not actual.MustDrop)
                                    && actual.NoAlloc = expected.NoAlloc
                                    && actual.NonBlocking = expected.NonBlocking
                                    && actual.Effects = expected.Effects
                                    && actual.Blocking = expected.Blocking
                                    && actual.NoPanic = expected.NoPanic
                                    && actual.NoTrap = expected.NoTrap
                                    && actual.Invocation = expected.Invocation
                                    && actual.ParameterModes = expected.ParameterModes
                                    && actual.ParameterTypes = expected.ParameterTypes
                                    && actual.ResultType = expected.ResultType
                                    && actual.FailureType = expected.FailureType
                                    && actual.Execution = expected.Execution
                                | _ -> false

                            // A projected callable field may carry the contract it was coerced
                            // to, as a local load does (HIR010).
                            if
                                List.contains value.Type expectedTypes
                                || directBorrow
                                || symbolicCallable
                                || expectedTypes |> List.exists (callableTypeSatisfies value.Type)
                            then
                                verify receiver
                            else
                                Error
                                    $"MIR018 invalid field projection (receiver={TypeId.value receiver.Type}, owner={definition.Name}#{TypeId.value definition.TypeId}, field={field.Name}#{FieldId.value field.FieldId}/{TypeId.value field.Type}, result={Map.tryFind value.Type typeDefinitions
                                                                                                                                                                                                                                                            |> Option.map (fun result -> result.Name, TypeId.value result.TypeId, result.Kind)}, expected={expectedTypes |> List.map TypeId.value})"
                        | _ -> Error $"MIR018 invalid field projection field#{FieldId.value field}"
                    | _ -> Error $"MIR018 invalid field projection receiver={TypeId.value receiver.Type}"
                | MirSumCase(typeId, caseId, payload) when typeId = value.Type ->
                    if sealedTypes.Contains typeId && not (sealedConstructionAllowed typeId) then
                        Error "MIR190 sealed sum construction is module-owned"
                    else
                        match Map.tryFind caseId cases with
                        | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                            List.zip case.Fields payload
                            |> List.map (fun (field, fieldValue) ->
                                if field.Type <> fieldValue.Type then
                                    Error "MIR020 invalid case payload"
                                else
                                    verify fieldValue)
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                        | _ -> Error "MIR021 invalid sum construction"
                | MirCaseTest(receiver, caseId) when value.Type = builtins.Bool ->
                    let receiverType =
                        match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                        | Some(MirView payload)
                        | Some(MirMutView payload) -> payload
                        | _ -> receiver.Type

                    match Map.tryFind caseId cases with
                    | Some(owner, _) when owner = receiverType -> verify receiver
                    | _ -> Error "MIR023 invalid case test"
                | MirCasePayload(receiver, caseId, fieldId, consuming) ->
                    let receiverType, expectedFieldType =
                        match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                        | Some(MirView payload) ->
                            payload,
                            fun fieldType ->
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirView fieldType)
                        | Some(MirMutView payload) ->
                            payload,
                            fun fieldType ->
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirMutView fieldType)
                        | _ -> receiver.Type, fun _ -> true

                    match Map.tryFind caseId cases, Map.tryFind fieldId fields with
                    | Some(owner, case), Some(fieldOwner, fieldType) when
                        owner = receiverType
                        && fieldOwner = owner
                        && expectedFieldType fieldType
                        && (case.Fields |> List.exists (fun field -> field.FieldId = fieldId))
                        ->
                        if caseFacts.Contains(receiver, caseId) then
                            if consuming then
                                let owner = aggregateOwner receiver.Type

                                if fieldOperationAllowed receiver fieldId AccessTake then
                                    verify receiver
                                elif sealedTypes.Contains owner then
                                    Error "MIR190 sealed payload extraction is module-owned"
                                else
                                    Error "MIR018 opaque payload extraction is module-owned"
                            else
                                verify receiver
                        else
                            Error "MIR026 case payload lacks dominating tag proof"
                    | _ -> Error "MIR022 invalid case payload projection"
                | MirAwait awaited when awaited.Type = value.Type -> verify awaited
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(successType, _, successTarget, _) when
                        dominates successTarget currentBlock
                        && (sameGenericConstructor successType value.Type
                            || callableTypeSatisfies value.Type successType)
                        ->
                        Ok()
                    | actual ->
                        let describe typeId =
                            match Map.tryFind typeId typeDefinitions with
                            | Some definition -> $"{definition.Name}/{definition.Kind}"
                            | None ->
                                match Map.tryFind typeId typeApplications with
                                | Some application ->
                                    $"app t={TypeId.value application.TemplateTypeId} args={application.Arguments |> List.map TypeId.value} concrete={application.Concrete}"
                                | None -> "?"

                        let expectedDesc =
                            match actual with
                            | Some(successType, _, _, _) -> describe successType
                            | None -> "none"

                        Error(
                            $"MIR034 invalid invoke success edge value from bb{BlockId.value predecessor} to bb{BlockId.value currentBlock} type #{TypeId.value value.Type} ({describe value.Type}); expected {actual} ({expectedDesc})"
                        )
                | MirInvokeFailure predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(_, failureType, _, failureTarget) when
                        dominates failureTarget currentBlock
                        && sameGenericConstructor failureType value.Type
                        ->
                        Ok()
                    | actual ->
                        let describe typeId =
                            match Map.tryFind typeId typeDefinitions with
                            | Some definition -> $"{definition.Name}/{definition.Kind}"
                            | None ->
                                match Map.tryFind typeId typeApplications with
                                | Some application ->
                                    $"app t={TypeId.value application.TemplateTypeId} args={application.Arguments |> List.map TypeId.value} concrete={application.Concrete}"
                                | None -> "?"

                        let expectedDesc =
                            match actual with
                            | Some(_, failureType, _, failureTarget) ->
                                $"type #{TypeId.value failureType} ({describe failureType}) target=bb{BlockId.value failureTarget}"
                            | None -> "none"

                        Error(
                            $"MIR035 invalid invoke failure edge value from bb{BlockId.value predecessor} to bb{BlockId.value currentBlock} type #{TypeId.value value.Type}; expected {expectedDesc}"
                        )
                | MirUnary((MirRangeIsEmpty | MirRangeTryLength | MirRangeIter | MirRangeIterNext | MirRangeIterRev as operation),
                           operand) ->
                    let applicationPayload identity typeId =
                        match Map.tryFind identity authenticatedTypes, Map.tryFind typeId typeApplications with
                        | Some template, Some application when
                            application.TemplateTypeId = template && application.Arguments.Length = 1
                            ->
                            Some application.Arguments.Head
                        | _ -> None

                    let rangePayload typeId =
                        applicationPayload RangeType typeId
                        |> Option.orElseWith (fun () -> applicationPayload RangeInclusiveType typeId)

                    match
                        operation,
                        rangePayload operand.Type,
                        applicationPayload RangeIterType operand.Type,
                        applicationPayload RangeIterType value.Type,
                        operand.Kind
                    with
                    | MirRangeIsEmpty, Some payload, _, _, _ when isInteger payload && value.Type = builtins.Bool ->
                        verify operand
                    | MirRangeTryLength, Some payload, _, _, _ when
                        isInteger payload
                        && (Map.tryFind value.Type typeDefinitions
                            |> Option.exists (validOption builtins.USize))
                        ->
                        verify operand
                    | MirRangeIter, Some payload, _, Some resultPayload, _ when
                        isInteger payload && payload = resultPayload
                        ->
                        verify operand
                    | MirRangeIterRev, Some payload, _, Some resultPayload, _ when
                        isInteger payload && payload = resultPayload
                        ->
                        verify operand
                    | MirRangeIterRev, None, Some payload, Some resultPayload, _ when
                        isInteger payload && payload = resultPayload && operand.Type = value.Type
                        ->
                        verify operand
                    | MirRangeIterNext, None, Some payload, _, MirLoadLocal local when
                        isInteger payload
                        && mutableLocals.Contains local
                        && (Map.tryFind value.Type typeDefinitions |> Option.exists (validOption payload))
                        ->
                        verify operand
                    | _ -> Error "MIR080 invalid range operation"
                | _ ->
                    Error(
                        if MirValue.payloadPresent value then
                            $"MIR006 malformed value %A{value.Kind}"
                        else
                            malformedValueMessage
                    )

        // A storage owner behind the MutView of a BA10 exclusive field alias is observed
        // in place, as one behind a shared View is: its read-only queries and span
        // constructions read through the view's address and no owner value leaves the
        // view (HirExpressionVerification.verifyObserved).
        and verifyObserved (observed: MirValue) =
            match observed.Kind with
            | MirUnary(MirViewRead, view) ->
                match Map.tryFind view.Type typeDefinitions with
                | Some { Kind = MirMutView payload } when payload = observed.Type -> verify view
                | _ -> verify observed
            | _ -> verify observed

        and verifyPassed mode (passed: MirValue) =
            passedValue mode passed |> Result.bind verify

        match passedMode with
        | Some mode -> passedValue mode value |> Result.bind verify
        | None -> verify value
