// What this file is:
// MirAuthority owns source effect, primitive and unsafe authority.
// What it does:
// Captures trusted lowering evidence and checks later candidates against it.
// Why and how:
// Trusted lowering seals effects, primitive identities and unsafe sites once. Later phases may update only their defined metadata; independent comparisons reject other authority changes.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


module internal MirAuthority =
    open MirFacts

    let private eventEffects relations =
        RelationDescriptor.relations relations
        |> List.filter (function
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _ -> true
            | _ -> false)

    let private importedOpaqueBodyIds (body: UncheckedMir) =
        Set.union
            body.ImportedFunctionTemplateIds
            (body.FunctionApplications
             |> List.choose (fun application ->
                 if body.ImportedFunctionTemplateIds.Contains application.TemplateFunctionId then
                     Some application.FunctionId
                 else
                     None)
             |> Set.ofList)

    let private nativeThreadTemplateAuthority (body: UncheckedMir) =
        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
            |> Map.ofList

        let declaredTypeTemplates =
            body.TypeTemplates |> List.map _.Definition.TypeId |> Set.ofList

        let typeTemplate typeId =
            if declaredTypeTemplates.Contains typeId then
                Some typeId
            else
                Map.tryFind typeId typeApplications

        let threadCarriers =
            [ yield!
                  body.Functions
                  |> List.map (fun function' ->
                      function'.ConcurrencyPrimitive, function'.OwnerTypeId, function'.ResultType)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template ->
                      template.Function.ConcurrencyPrimitive,
                      template.Function.OwnerTypeId,
                      template.Function.ResultType)
              yield!
                  body.ImportedFunctions
                  |> List.map (fun function' ->
                      function'.ConcurrencyPrimitive, function'.OwnerTypeId, function'.ResultType) ]

        let carrierTemplates primitive select =
            threadCarriers
            |> List.choose (fun (current, owner, result) ->
                if current = Some primitive then
                    select owner result |> Option.bind typeTemplate
                else
                    None)
            |> Set.ofList

        { SpawnTypeTemplates = carrierTemplates RetainedCallbackStart (fun _ result -> Some result)
          HandleTypeTemplates = carrierTemplates RetainedCallbackFinish (fun owner _ -> owner)
          OutcomeTypeTemplates = carrierTemplates RetainedCallbackFinish (fun _ result -> Some result) }

    // Lowering seals exact producer choices once. Instantiation/specialization may
    // remove unreachable conformances, but surviving slot targets and kinds stay fixed.
    let private conformanceBindings (body: UncheckedMir) =
        body.Conformances
        |> List.map (fun conformance -> conformance.ConformanceId, conformance.MethodBindings)
        |> Map.ofList

    let private conformanceApplicationRecipes (body: UncheckedMir) =
        let targets =
            body.Conformances
            |> List.collect _.MethodBindings
            |> List.map _.Target
            |> Set.ofList

        body.FunctionApplications
        |> List.filter (fun application -> targets.Contains application.FunctionId)
        |> List.map (fun application -> application.FunctionId, (application.TemplateFunctionId, application.Arguments))
        |> Map.ofList

    /// The authority of a SemanticGeneric body whose contracts the summary scheduler
    /// produced with `contractStates` (MirSummaryScheduler.produceWithWork).
    let captureEventEffectAuthority
        (builtins: BuiltinTypes)
        (contractStates: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        : EventEffectAuthority =
        let ffiAuthority (imported: MirImportedFunction) =
            imported.Ffi
            |> Option.map (fun ffi ->
                imported.FunctionId,
                { LinkName = imported.LinkName
                  Ffi = ffi
                  UnsafeCallerObligation = imported.UnsafeCallerObligation
                  OwnerTypeId = imported.OwnerTypeId
                  IsCleanup = imported.IsCleanup
                  HasReceiver = imported.HasReceiver
                  ParameterRoles = imported.ParameterRoles
                  ParameterModes = imported.ParameterModes
                  ParameterTypes = imported.ParameterTypes
                  ResultType = imported.ResultType
                  FailureType = imported.FailureType
                  Pure = imported.Pure
                  NoAlloc = imported.NoAlloc
                  NonBlocking = imported.NonBlocking
                  Effects = imported.Effects
                  Blocking = imported.Blocking
                  MayPanic = imported.MayPanic
                  MayTrap = imported.MayTrap
                  Execution = imported.Execution })

        let interfaceMethodIds =
            body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList

        let executableApplications =
            body.FunctionApplications
            |> List.filter (fun application ->
                application.Concrete
                && not (interfaceMethodIds.Contains application.TemplateFunctionId))

        let direct =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, eventEffects function'.Relations)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, eventEffects template.Function.Relations)
              yield!
                  body.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, eventEffects method'.Relations) ]
            |> Map.ofList

        let rows =
            executableApplications
            |> List.fold
                (fun authority application ->
                    Map.add
                        application.FunctionId
                        (Map.tryFind application.TemplateFunctionId direct |> Option.defaultValue [])
                        authority)
                direct

        let directPrimitives =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, function'.CompilerPrimitive)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, template.Function.CompilerPrimitive) ]
            |> Map.ofList

        let primitives =
            executableApplications
            |> List.fold
                (fun authority application ->
                    Map.add
                        application.FunctionId
                        (Map.tryFind application.TemplateFunctionId directPrimitives
                         |> Option.defaultValue None)
                        authority)
                directPrimitives

        let directConcurrencyPrimitives =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, function'.ConcurrencyPrimitive)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, template.Function.ConcurrencyPrimitive)
              yield!
                  body.ImportedFunctions
                  |> List.map (fun function' -> function'.FunctionId, function'.ConcurrencyPrimitive) ]
            |> Map.ofList

        let concurrencyPrimitives =
            body.FunctionApplications
            |> List.fold
                (fun authority application -> Map.add application.FunctionId application.ConcurrencyPrimitive authority)
                directConcurrencyPrimitives

        let rec concurrencySignatures (value: MirValue) =
            let nested values =
                values |> List.collect concurrencySignatures

            match value.Kind with
            | MirBinary(storage, MirRetainedCallbackStart target, operand) ->
                (target, ([ Take; Look ], [ operand.Type; storage.Type ], value.Type, None))
                :: nested [ storage; operand ]
            | MirUnary(MirRetainedCallbackFinish target, operand) ->
                (target, ([ Take ], [ operand.Type ], value.Type, None))
                :: concurrencySignatures operand
            | MirBinary(left, (MirScopeSpawn target | MirStructuredChildStart target), right) ->
                (target, ([ Change; Take ], [ left.Type; right.Type ], value.Type, None))
                :: nested [ left; right ]
            | MirStructuredCallbackScope(_, arguments) ->
                // Scope's third operand is a selected method address, while its
                // public parameter is the policy witness. Its declaration below
                // owns the signature; expression types cannot reconstruct it.
                nested arguments
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirAtomicOperation(_, _, values)
            | MirFloatOperation(_, values)
            | MirIntegerNamed(_, values)
            | MirFixedArrayValue values
            | MirSumCase(_, _, values) -> nested values
            | MirCallableCall(callable, values) -> nested (callable :: values)
            | MirClosedThunk(_, captures, _, _, _)
            | MirProduct(_, captures) -> captures |> List.map snd |> nested
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _, _)
            | MirAwait nested
            | MirFixedArrayRepeat(nested, _) -> concurrencySignatures nested
            | MirBinary(left, _, right) -> nested [ left; right ]
            | _ -> []

        let instructionSignatures =
            function
            | MirSnapshotLocal(_, value)
            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
            | MirStoreField(_, _, value)
            | MirEvaluate value -> concurrencySignatures value
            | _ -> []

        let terminatorSignatures =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _))
            | Some(MirTryResult(value, _, _, _, _)) -> concurrencySignatures value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> List.collect concurrencySignatures values
            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                List.collect concurrencySignatures (callable :: values)
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _))
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> List.collect concurrencySignatures [ left; right ]
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                |> List.collect concurrencySignatures
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                List.collect concurrencySignatures [ receiver; index; value ]
            | Some(MirCheckedRefCount(_, value, _, _, _)) -> concurrencySignatures value
            | _ -> []

        let concurrencySignatureRows =
            let typeApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let typeApplicationsByKey =
                body.TypeApplications
                |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application.TypeId)
                |> Map.ofList

            let callableTypesById =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirCallable contract -> Some(definition.TypeId, contract)
                    | _ -> None)
                |> Map.ofList

            let callableTypesByShape =
                callableTypesById
                |> Map.toList
                |> List.map (fun (typeId, contract) -> contract, typeId)
                |> Map.ofList

            // Callable identities are keyed by the completed EL1 reading (CALLABLE-IDENTITY-
            // EL1-001), so a substituted contract is completed before its lookup.
            let callableClassifier =
                let typeParameters = MirFacts.typeParameters body

                let views =
                    body.Types @ (body.TypeTemplates |> List.map _.Definition)
                    |> List.map (fun definition -> definition.TypeId, MirParameterPassing.borrowView definition)
                    |> Map.ofList

                let fixedArrays =
                    body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

                let templates =
                    body.TypeTemplates
                    |> List.map (fun template -> template.Definition.TypeId, template)
                    |> Map.ofList

                SemanticBorrowTypes.virtualCatalog
                    builtins
                    typeParameters.Contains
                    (fun typeId -> Map.tryFind typeId views)
                    (fun typeId ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array -> array.ElementTypeId, ConstantExtent.isZero array.Length))
                    (fun typeId ->
                        Map.tryFind typeId typeApplications
                        |> Option.map (fun application -> application.TemplateTypeId, application.Arguments))
                    (fun typeId ->
                        Map.tryFind typeId templates
                        |> Option.map (fun template ->
                            template.Parameters |> List.map _.TypeId,
                            MirParameterPassing.borrowView template.Definition))
                |> BorrowClassifier.createVirtual

            let rec substituteType substitution visiting typeId =
                match Map.tryFind typeId substitution with
                | Some replacement -> replacement
                | None when Set.contains typeId visiting -> typeId
                | None ->
                    match Map.tryFind typeId callableTypesById, Map.tryFind typeId typeApplications with
                    | Some contract, _ ->
                        let visiting = Set.add typeId visiting

                        let substituted =
                            { contract with
                                ParameterTypes =
                                    contract.ParameterTypes |> List.map (substituteType substitution visiting)
                                ResultType = substituteType substitution visiting contract.ResultType
                                FailureType =
                                    let failureType =
                                        contract.FailureType |> Option.map (substituteType substitution visiting)

                                    match failureType, Map.tryFind NeverType body.AuthenticatedTypes with
                                    | Some source, Some neverId when source = neverId -> None
                                    | _ -> failureType }

                        Map.tryFind (CallableContract.identity callableClassifier substituted) callableTypesByShape
                        |> Option.defaultValue typeId
                    | None, Some application ->
                        let visiting = Set.add typeId visiting
                        let template = substituteType substitution visiting application.TemplateTypeId

                        let arguments =
                            application.Arguments |> List.map (substituteType substitution visiting)

                        Map.tryFind (template, arguments) typeApplicationsByKey
                        |> Option.defaultValue typeId
                    | None, None -> typeId

            let templates =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template)
                |> Map.ofList

            let applicationRows =
                body.FunctionApplications
                |> List.choose (fun application ->
                    if application.ConcurrencyPrimitive.IsNone then
                        None
                    else
                        Map.tryFind application.TemplateFunctionId templates
                        |> Option.bind (fun template ->
                            if template.Parameters.Length <> application.Arguments.Length then
                                None
                            else
                                let substitution =
                                    List.zip template.Parameters application.Arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList

                                Some(
                                    application.FunctionId,
                                    (template.Function.Parameters |> List.map _.Mode,
                                     template.Function.Parameters
                                     |> List.map (fun parameter ->
                                         substituteType substitution Set.empty parameter.Type),
                                     substituteType substitution Set.empty template.Function.ResultType,
                                     template.Function.FailureType
                                     |> Option.map (substituteType substitution Set.empty))
                                )))

            [ yield!
                  (body.Functions @ (body.FunctionTemplates |> List.map _.Function))
                  |> List.collect (fun function' ->
                      function'.Blocks
                      |> List.collect (fun block ->
                          (block.Instructions |> List.collect instructionSignatures)
                          @ terminatorSignatures block.Terminator))
              yield!
                  (body.Functions @ (body.FunctionTemplates |> List.map _.Function))
                  |> List.choose (fun function' ->
                      if function'.ConcurrencyPrimitive = Some StructuredCallbackScope then
                          Some(
                              function'.FunctionId,
                              (function'.Parameters |> List.map _.Mode,
                               function'.Parameters |> List.map _.Type,
                               function'.ResultType,
                               function'.FailureType)
                          )
                      else
                          None)
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      if function'.ConcurrencyPrimitive = Some StructuredCallbackScope then
                          Some(
                              function'.FunctionId,
                              (function'.ParameterModes,
                               function'.ParameterTypes,
                               function'.ResultType,
                               function'.FailureType)
                          )
                      else
                          None)
              yield! applicationRows ]
            |> Map.ofList

        let directRuntimeLinks =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, function'.RuntimeLinkRole)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, template.Function.RuntimeLinkRole)
              yield!
                  body.ImportedFunctions
                  |> List.map (fun function' -> function'.FunctionId, function'.RuntimeLinkRole) ]
            |> Map.ofList

        let runtimeLinks =
            executableApplications
            |> List.fold
                (fun authority application ->
                    Map.add
                        application.FunctionId
                        (Map.tryFind application.TemplateFunctionId directRuntimeLinks
                         |> Option.defaultValue None)
                        authority)
                directRuntimeLinks

        let primitiveGenericArities =
            let templateArities =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template.Parameters.Length)

            let applicationArities =
                executableApplications
                |> List.map (fun application -> application.FunctionId, application.Arguments.Length)

            templateArities @ applicationArities |> Map.ofList

        let runtimeHostRoles =
            [ yield!
                  body.Functions
                  |> List.choose (fun function' ->
                      function'.RuntimeHostRoles
                      |> Option.map (fun roles -> function'.FunctionId, roles))
              yield!
                  body.FunctionTemplates
                  |> List.choose (fun template ->
                      template.Function.RuntimeHostRoles
                      |> Option.map (fun roles -> template.Function.FunctionId, roles)) ]
            |> Map.ofList

        let directMetadata =
            [ yield!
                  body.Functions
                  |> List.map (fun function' ->
                      function'.FunctionId, (function'.AccessSummary, function'.TakeFailureDispositions))
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template ->
                      template.Function.FunctionId,
                      (template.Function.AccessSummary, template.Function.TakeFailureDispositions))
              yield!
                  body.ImportedFunctions
                  |> List.map (fun function' ->
                      function'.FunctionId, (function'.AccessSummary, function'.TakeFailureDispositions))
              yield!
                  body.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' ->
                      method'.FunctionId, (method'.AccessSummary, method'.TakeFailureDispositions)) ]
            |> Map.ofList

        let parameterRoles =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, function'.Parameters |> List.map _.Role)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template ->
                      template.Function.FunctionId, template.Function.Parameters |> List.map _.Role) ]
            |> Map.ofList

        let directUnsafeTargets =
            body.UnsafeCalls
            |> List.groupBy fst
            |> List.map (fun (functionId, sites) ->
                functionId, sites |> List.map (snd >> _.Target) |> List.countBy id |> Map.ofList)
            |> Map.ofList

        let unsafeTargets =
            executableApplications
            |> List.fold
                (fun targets application ->
                    match Map.tryFind application.TemplateFunctionId directUnsafeTargets with
                    | Some values -> Map.add application.FunctionId values targets
                    | None -> targets)
                directUnsafeTargets

        let directUnsafeFunctions =
            [ yield!
                  body.Functions
                  |> List.choose (fun function' ->
                      if function'.UnsafeCallerObligation then
                          Some function'.FunctionId
                      else
                          None)
              yield!
                  body.FunctionTemplates
                  |> List.choose (fun template ->
                      if template.Function.UnsafeCallerObligation then
                          Some template.Function.FunctionId
                      else
                          None)
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      if function'.UnsafeCallerObligation then
                          Some function'.FunctionId
                      else
                          None) ]
            |> Set.ofList

        let unsafeFunctions =
            executableApplications
            |> List.fold
                (fun (functions: Set<FunctionId>) (application: MirFunctionApplication) ->
                    if functions.Contains application.TemplateFunctionId then
                        functions.Add application.FunctionId
                    else
                        functions)
                directUnsafeFunctions

        let definitions =
            [ yield! body.Types; yield! body.TypeTemplates |> List.map _.Definition ]
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let definitionFor typeId =
            Map.tryFind typeId definitions
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId applications
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateTypeId definitions
                    |> Option.map (fun definition ->
                        { definition with
                            TypeId = application.TypeId })))

        let currentFunctions =
            (body.FunctionTemplates |> List.map _.Function) @ body.Functions

        let isOpaqueOwner typeId =
            definitionFor typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOpaque _ -> true
                | _ -> false)

        let opaqueOwnerRows =
            [ yield!
                  currentFunctions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None))
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None)) ]
            |> Map.ofList

        let semanticDefinitions =
            [ yield! definitions |> Map.toList |> List.map snd
              yield!
                  applications
                  |> Map.toList
                  |> List.choose (fun (_, application) -> definitionFor application.TypeId) ]
            |> List.distinctBy _.TypeId

        let opaqueOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                match definition.Kind, definition.ModuleOwned with
                | MirOpaque _, true -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let sealedTypes =
            semanticDefinitions
            |> List.choose (fun definition -> if definition.Sealed then Some definition.TypeId else None)
            |> Set.ofList

        let sealedOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                if definition.Sealed && definition.ModuleOwned then
                    Some definition.TypeId
                else
                    None)
            |> Set.ofList

        { I32 = builtins.I32
          USize = builtins.USize
          U8 = builtins.U8
          U16 = builtins.U16
          Span = builtins.Span
          Rows = rows
          ContractStates = contractStates
          Primitives = primitives
          ConcurrencyPrimitives = concurrencyPrimitives
          ConcurrencySignatures = concurrencySignatureRows
          RuntimeLinks = runtimeLinks
          RuntimeHostRoles = runtimeHostRoles
          OptionRoles = body.OptionRoles
          AuthenticatedTypes = body.AuthenticatedTypes
          AuthenticatedProtocols = body.AuthenticatedProtocols
          FfiImports = body.ImportedFunctions |> List.choose ffiAuthority |> Map.ofList
          FunctionMetadata = directMetadata
          ParameterRoles = parameterRoles
          InterfaceDefaults =
            body.Interfaces
            |> List.collect _.Methods
            |> List.map (fun method' -> method'.FunctionId, method'.DefaultImplementation)
            |> Map.ofList
          ConformanceApplications = conformanceApplicationRecipes body
          ConformanceBindings = conformanceBindings body
          FunctionIds = body.Functions |> List.map _.FunctionId |> Set.ofList
          TemplateIds = body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList
          ImportedFunctionTemplateIds = body.ImportedFunctionTemplateIds
          ImportedOpaqueBodyIds = importedOpaqueBodyIds body
          OpaqueAccessRows = body.OpaqueAccessRows
          ApplicationIds = executableApplications |> List.map _.FunctionId |> Set.ofList
          ApplicationLocals = body.FunctionApplications |> List.map MirApplicationLocals.ofApplication
          CanonicalDisjointFunctionIds = body.CanonicalDisjointFunctionIds
          PrimitiveGenericArities = primitiveGenericArities
          InterfaceIds = body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList
          CExports = body.CExports |> Map.ofList
          EntryFailureReports = body.EntryFailureReports
          NativeThreadTemplates = nativeThreadTemplateAuthority body
          AssociatedAuthority =
            body.Interfaces
            |> List.map (fun interface' ->
                interface'.InterfaceId,
                { Relations = interface'.AssociatedRelations
                  Applications =
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, method'.RelationApplications) })
            |> Map.ofList
          CleanupAuthority = Map.empty
          UnsafeFunctions = unsafeFunctions
          UnsafeCallableTypes =
            body.Types
            |> List.choose (fun type' ->
                match type'.Kind with
                | MirCallable contract when contract.UnsafeCallerObligation -> Some type'.TypeId
                | _ -> None)
            |> Set.ofList
          UnsafeTargets = unsafeTargets
          SourceBlocks = body.SourceBlocks
          SourceLocals = body.SourceLocals
          SourcePatternLocals = body.SourcePatternLocals
          SourcePoints = body.SourcePoints
          FunctionOrigins = body.FunctionOrigins
          LocalOrigins = body.LocalOrigins
          ImportedFunctionIds = body.ImportedFunctions |> List.map _.FunctionId |> Set.ofList
          FieldProjectionFunctionIds = body.OpaqueAccessRows |> Map.map (fun _ access -> access.Fields)
          OpaqueOwnerRows = opaqueOwnerRows
          OpaqueOwnedTypes = opaqueOwnedTypes
          SealedTypes = sealedTypes
          SealedOwnedTypes = sealedOwnedTypes }

    let internal refreshUnsafeEvidence (body: UncheckedMir) =
        let inValue (root: MirValue) =
            let pending = Stack<MirValue>()
            let evidence = ResizeArray<UnsafeReconstructionEvidence>()
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirUnary((MirViewFromRaw item | MirMutViewFromRaw item), _)
                | MirBinary(_, (MirSpanFromRaw item | MirMutableSpanFromRaw item), _) -> evidence.Add item
                | _ -> ()

                MirValue.children value |> List.iter pending.Push

            evidence |> Seq.toList

        let evidence =
            (body.FunctionTemplates |> List.map _.Function) @ body.Functions
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    [ yield!
                          block.Instructions
                          |> List.indexed
                          |> List.collect (fun (index, instruction) ->
                              MirInstruction.values instruction
                              |> List.collect inValue
                              |> List.map (fun item -> function'.FunctionId, block.Id, index, item))
                      yield!
                          MirTerminator.blockValues block.Terminator
                          |> List.collect inValue
                          |> List.map (fun item -> function'.FunctionId, block.Id, block.Instructions.Length, item) ]))

        match body.SourceMapProof with
        | SourceMapProof(blocks, locals, points, _, unsafeCalls, functions, localOrigins) ->
            { body with
                UnsafeEvidence = evidence
                SourceMapProof = SourceMapProof(blocks, locals, points, evidence, unsafeCalls, functions, localOrigins) }

    let internal verifyEventEffectAuthority (authority: EventEffectAuthority) (body: UncheckedMir) =
        let ffiAuthority (imported: MirImportedFunction) =
            imported.Ffi
            |> Option.map (fun ffi ->
                imported.FunctionId,
                { LinkName = imported.LinkName
                  Ffi = ffi
                  UnsafeCallerObligation = imported.UnsafeCallerObligation
                  OwnerTypeId = imported.OwnerTypeId
                  IsCleanup = imported.IsCleanup
                  HasReceiver = imported.HasReceiver
                  ParameterRoles = imported.ParameterRoles
                  ParameterModes = imported.ParameterModes
                  ParameterTypes = imported.ParameterTypes
                  ResultType = imported.ResultType
                  FailureType = imported.FailureType
                  Pure = imported.Pure
                  NoAlloc = imported.NoAlloc
                  NonBlocking = imported.NonBlocking
                  Effects = imported.Effects
                  Blocking = imported.Blocking
                  MayPanic = imported.MayPanic
                  MayTrap = imported.MayTrap
                  Execution = imported.Execution })

        let valid functionId relations =
            authority.Rows
            |> Map.tryFind functionId
            |> Option.exists ((=) (eventEffects relations))

        let validPrimitive (function': MirFunction) =
            Map.tryFind function'.FunctionId authority.Primitives = Some function'.CompilerPrimitive

        let validConcurrencyPrimitive (function': MirFunction) =
            Map.tryFind function'.FunctionId authority.ConcurrencyPrimitives = Some function'.ConcurrencyPrimitive

        let validRuntimeLink (function': MirFunction) =
            Map.tryFind function'.FunctionId authority.RuntimeLinks = Some function'.RuntimeLinkRole

        let validRuntimeHostRoles (function': MirFunction) =
            Map.tryFind function'.FunctionId authority.RuntimeHostRoles = function'.RuntimeHostRoles

        let validMetadata (function': MirFunction) =
            match Map.tryFind function'.FunctionId authority.FunctionMetadata with
            | Some metadata -> metadata = (function'.AccessSummary, function'.TakeFailureDispositions)
            | None -> false

        // A parameter's role (an allocator destination or an ordinary value) is sealed as
        // lowering copied it from verified HIR; a relabelled role is forged input.
        let validParameterRoles (function': MirFunction) =
            Map.tryFind function'.FunctionId authority.ParameterRoles = Some(function'.Parameters |> List.map _.Role)

        let cExports = body.CExports |> Map.ofList

        let validPrimitiveShape isTemplate (function': MirFunction) =
            match function'.CompilerPrimitive with
            | Some primitive ->
                let validate =
                    match primitive with
                    | SuspendExecution -> CompilerPrimitiveContract.validSuspendExecution authority.I32
                    | ProcessArgumentCount
                    | ProcessArgument ->
                        CompilerPrimitiveContract.validProcessArguments primitive authority.USize (fun typeId ->
                            (body.Types
                             |> List.exists (fun definition ->
                                 definition.TypeId = typeId
                                 && match definition.Kind with
                                    | MirSpan element -> element = authority.U8 || element = authority.U16
                                    | _ -> false))
                            || (body.TypeApplications
                                |> List.exists (fun application ->
                                    application.TypeId = typeId
                                    && application.TemplateTypeId = authority.Span
                                    && application.Concrete
                                    && (application.Arguments = [ authority.U8 ]
                                        || application.Arguments = [ authority.U16 ]))))

                validate
                    { GenericArity = if isTemplate then 1 else 0
                      OwnerType = function'.OwnerTypeId
                      IsCleanup = function'.IsCleanup
                      HasReceiver = function'.HasReceiver
                      UnsafeCallerObligation = function'.UnsafeCallerObligation
                      CExported = cExports.ContainsKey function'.FunctionId
                      ParameterRoles = function'.Parameters |> List.map _.Role
                      ParameterModes = function'.Parameters |> List.map _.Mode
                      ParameterTypes = function'.Parameters |> List.map _.Type
                      ResultType = function'.ResultType
                      FailureType = function'.FailureType
                      Pure = function'.Pure
                      NoAlloc = function'.NoAlloc
                      NonBlocking = function'.NonBlocking
                      Effects = function'.Effects
                      Blocking = function'.Blocking
                      ActualExecution = function'.Execution
                      PublishedExecution = function'.PublishedExecution
                      HasBody = not function'.Blocks.IsEmpty }
            | None -> true

        let functionIds = body.Functions |> List.map _.FunctionId |> Set.ofList

        let templateIds =
            body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList

        let interfaceIds =
            body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList

        let expectedFunctionIds =
            if body.Phase = SemanticGeneric then
                authority.FunctionIds
            else
                Set.union authority.FunctionIds authority.ApplicationIds

        let ffiImports = body.ImportedFunctions |> List.choose ffiAuthority |> Map.ofList

        let validFfiImports =
            if body.Phase = SemanticGeneric then
                ffiImports = authority.FfiImports
            else
                ffiImports
                |> Map.forall (fun functionId imported -> Map.tryFind functionId authority.FfiImports = Some imported)

        let validIdentityDomain =
            body.AuthenticatedTypes = authority.AuthenticatedTypes
            && body.AuthenticatedProtocols = authority.AuthenticatedProtocols
            && body.ImportedFunctionTemplateIds = authority.ImportedFunctionTemplateIds
            && body.OpaqueAccessRows = authority.OpaqueAccessRows
            && validFfiImports
            && (if body.Phase = SemanticGeneric then
                    functionIds = expectedFunctionIds
                else
                    Set.isSubset functionIds expectedFunctionIds)
            && templateIds = (if body.Phase = SemanticGeneric then
                                  authority.TemplateIds
                              else
                                  Set.empty)
            && (if body.Phase = SemanticGeneric then
                    interfaceIds = authority.InterfaceIds
                else
                    Set.isSubset interfaceIds authority.InterfaceIds)

        let validFunctions =
            body.Functions
            |> List.forall (fun function' ->
                valid function'.FunctionId function'.Relations
                && validPrimitive function'
                && validConcurrencyPrimitive function'
                && validRuntimeLink function'
                && validRuntimeHostRoles function'
                && validMetadata function'
                && validParameterRoles function'
                && validPrimitiveShape false function')

        let validTemplates =
            body.FunctionTemplates
            |> List.forall (fun template ->
                valid template.Function.FunctionId template.Function.Relations
                && validPrimitive template.Function
                && validConcurrencyPrimitive template.Function
                && validRuntimeLink template.Function
                && validRuntimeHostRoles template.Function
                && validMetadata template.Function
                && validParameterRoles template.Function
                && validPrimitiveShape true template.Function)

        let validImportedFunctions =
            body.ImportedFunctions
            |> List.forall (fun function' ->
                let validFfiProvenance =
                    match function'.Ffi |> Option.bind _.ResultProvenance with
                    | None -> true
                    | Some proof ->
                        match function'.Ffi with
                        | Some ffi ->
                            ffi.RawFfiAuthenticated
                            && ffi.TreatyIdentity |> Option.exists (System.String.IsNullOrWhiteSpace >> not)
                            && proof.BackingParameter >= 0
                            && proof.BackingParameter < function'.ParameterTypes.Length
                            && proof.LengthParameter >= 0
                            && proof.LengthParameter < function'.ParameterTypes.Length
                        | None -> false

                validFfiProvenance
                && Map.tryFind function'.FunctionId authority.FunctionMetadata = Some(
                    function'.AccessSummary,
                    function'.TakeFailureDispositions
                )
                && Map.tryFind function'.FunctionId authority.ConcurrencyPrimitives = Some
                    function'.ConcurrencyPrimitive
                && Map.tryFind function'.FunctionId authority.RuntimeLinks = Some function'.RuntimeLinkRole)

        let validCExports =
            cExports.Count = body.CExports.Length
            && cExports = authority.CExports
            && (body.CExports
                |> List.forall (fun (functionId, _) ->
                    body.Functions
                    |> List.tryFind (fun function' -> function'.FunctionId = functionId)
                    |> Option.exists (fun function' ->
                        function'.Execution = Direct
                        && function'.CompilerPrimitive.IsNone
                        && function'.ConcurrencyPrimitive.IsNone
                        && function'.RuntimeLinkRole.IsNone)))

        let validInterfaces =
            body.Interfaces
            |> List.collect _.Methods
            |> List.forall (fun method' ->
                // Instantiation erases generic bodies; retained slots must keep
                // the exact default identity sealed at semantic admission.
                Map.tryFind method'.FunctionId authority.InterfaceDefaults = Some method'.DefaultImplementation
                && valid method'.FunctionId method'.Relations
                && Map.tryFind method'.FunctionId authority.FunctionMetadata = Some(
                    method'.AccessSummary,
                    method'.TakeFailureDispositions
                ))

        let validAssociatedAuthority =
            body.Interfaces
            |> List.forall (fun interface' ->
                let current =
                    { Relations = interface'.AssociatedRelations
                      Applications =
                        interface'.Methods
                        |> List.map (fun method' -> method'.FunctionId, method'.RelationApplications) }

                Map.tryFind interface'.InterfaceId authority.AssociatedAuthority = Some current)

        let validCleanupAuthority =
            match body.Phase with
            | Primitive
            | CodegenReady -> MirAsync.cleanupAuthority body.Functions = authority.CleanupAuthority
            | _ -> authority.CleanupAuthority.IsEmpty

        // Exit spills exist only from reclaim insertion on (MirReclaimPlan.spillExit): a body
        // before Primitive that records one would let the borrow solve read a local as an exit
        // value the solve never checked.
        let validExitSpills =
            match body.Phase with
            | Primitive
            | CodegenReady -> true
            | _ -> body.Functions |> List.forall _.ExitSpills.IsEmpty

        let unsafeTargetsInValue (root: MirValue) =
            let pending = Stack<MirValue>()
            let targets = ResizeArray<HirUnsafeCallTarget>()
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirFunctionAddress target
                | MirCall(target, _) when authority.UnsafeFunctions.Contains target ->
                    targets.Add(HirUnsafeFunction target)
                | MirCallableCall(callable, _) when authority.UnsafeCallableTypes.Contains callable.Type ->
                    targets.Add(HirUnsafeCallable callable.Type)
                | _ -> ()

                MirValue.children value |> List.iter pending.Push

            targets |> Seq.toList

        let unsafeTargetsInInstruction =
            function
            | MirSnapshotLocal(_, value)
            | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
            | MirStoreField(_, _, value)
            | MirEvaluate value -> unsafeTargetsInValue value
            | _ -> []

        let unsafeTargetsInTerminator =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _))
            | Some(MirTryResult(value, _, _, _, _)) -> unsafeTargetsInValue value
            | Some(MirInvoke(target, values, _, _))
            | Some(MirInvokeNoPanic(target, values, _))
            | Some(MirInvokePanic(target, values, _, _))
            | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                [ if authority.UnsafeFunctions.Contains target then
                      yield HirUnsafeFunction target
                  yield! values |> List.collect unsafeTargetsInValue ]
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _, _)) -> List.collect unsafeTargetsInValue values
            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                [ if authority.UnsafeCallableTypes.Contains callable.Type then
                      yield HirUnsafeCallable callable.Type
                  yield! unsafeTargetsInValue callable
                  yield! values |> List.collect unsafeTargetsInValue ]
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _))
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ] |> List.collect unsafeTargetsInValue
            | Some(MirCheckedBinaryFailure(left, _, right, _, _, _, _, _, _, bounds, distinct)) ->
                [ left; right ] @ (bounds |> Option.toList) @ (distinct |> Option.toList)
                |> List.collect unsafeTargetsInValue
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                [ receiver; index; value ] |> List.collect unsafeTargetsInValue
            | Some(MirCheckedRefCount(_, value, _, _, _)) -> unsafeTargetsInValue value
            | _ -> []

        let currentFunctions =
            (body.FunctionTemplates |> List.map _.Function) @ body.Functions

        let actualUnsafeTargets =
            currentFunctions
            |> List.choose (fun function' ->
                let targets =
                    function'.Blocks
                    |> List.collect (fun block ->
                        (block.Instructions |> List.collect unsafeTargetsInInstruction)
                        @ unsafeTargetsInTerminator block.Terminator)

                if targets.IsEmpty then
                    None
                else
                    Some(function'.FunctionId, targets |> List.countBy id |> Map.ofList))
            |> Map.ofList

        let currentFunctionIds = currentFunctions |> List.map _.FunctionId |> Set.ofList

        let expectedUnsafeTargets =
            authority.UnsafeTargets
            |> Map.filter (fun functionId _ -> currentFunctionIds.Contains functionId)

        let validUnsafeAuthority = actualUnsafeTargets = expectedUnsafeTargets

        let currentBindings = conformanceBindings body

        let validConformanceBindings =
            currentBindings.Count = body.Conformances.Length
            && (if body.Phase = SemanticGeneric then
                    currentBindings = authority.ConformanceBindings
                else
                    currentBindings
                    |> Map.forall (fun conformance members ->
                        Map.tryFind conformance authority.ConformanceBindings = Some members))

        let definitions =
            [ yield! body.Types; yield! body.TypeTemplates |> List.map _.Definition ]
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let definitionFor typeId =
            Map.tryFind typeId definitions
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId applications
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateTypeId definitions
                    |> Option.map (fun definition ->
                        { definition with
                            TypeId = application.TypeId })))

        let currentFunctions =
            (body.FunctionTemplates |> List.map _.Function) @ body.Functions

        let isOpaqueOwner typeId =
            definitionFor typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOpaque _ -> true
                | _ -> false)

        let currentOpaqueOwnerRows =
            [ yield!
                  currentFunctions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None))
              yield!
                  body.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None)) ]
            |> Map.ofList

        let currentSemanticDefinitions =
            [ yield! definitions |> Map.toList |> List.map snd
              yield!
                  applications
                  |> Map.toList
                  |> List.choose (fun (_, application) -> definitionFor application.TypeId) ]
            |> List.distinctBy _.TypeId

        let currentOpaqueOwnedTypes =
            currentSemanticDefinitions
            |> List.choose (fun definition ->
                match definition.Kind, definition.ModuleOwned with
                | MirOpaque _, true -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let currentSealedTypes =
            currentSemanticDefinitions
            |> List.choose (fun definition -> if definition.Sealed then Some definition.TypeId else None)
            |> Set.ofList

        let currentSealedOwnedTypes =
            currentSemanticDefinitions
            |> List.choose (fun definition ->
                if definition.Sealed && definition.ModuleOwned then
                    Some definition.TypeId
                else
                    None)
            |> Set.ofList

        let validAggregateAuthority =
            currentOpaqueOwnerRows = authority.OpaqueOwnerRows
            && currentOpaqueOwnedTypes = authority.OpaqueOwnedTypes
            && currentSealedTypes = authority.SealedTypes
            && currentSealedOwnedTypes = authority.SealedOwnedTypes

        if
            validIdentityDomain
            && validFunctions
            && validTemplates
            && validImportedFunctions
            && validInterfaces
            && validCExports
            && validAssociatedAuthority
            && validCleanupAuthority
            && validExitSpills
            && validUnsafeAuthority
            && validConformanceBindings
            && validAggregateAuthority
            && (conformanceApplicationRecipes body
                |> Map.forall (fun functionId recipe ->
                    Map.tryFind functionId authority.ConformanceApplications = Some recipe))
            && body.OptionRoles = authority.OptionRoles
            && body.EntryFailureReports = authority.EntryFailureReports
            && (body.Phase <> SemanticGeneric
                || nativeThreadTemplateAuthority body = authority.NativeThreadTemplates)
            && body.SourceBlocks = authority.SourceBlocks
            && body.SourceLocals = authority.SourceLocals
            && body.SourcePatternLocals = authority.SourcePatternLocals
            && body.ApplicationLocals = authority.ApplicationLocals
            && body.SourcePoints = authority.SourcePoints
            && body.FunctionOrigins = authority.FunctionOrigins
            && body.LocalOrigins = authority.LocalOrigins
            && (let importedFunctionIds =
                    body.ImportedFunctions |> List.map _.FunctionId |> Set.ofList

                if body.Phase = SemanticGeneric then
                    importedFunctionIds = authority.ImportedFunctionIds
                else
                    importedFunctionIds.IsSubsetOf authority.ImportedFunctionIds)
            && (body.OpaqueAccessRows |> Map.map (fun _ access -> access.Fields)) = authority.FieldProjectionFunctionIds
            && body.CanonicalDisjointFunctionIds = authority.CanonicalDisjointFunctionIds
        then
            Ok body
        else
            Error "MIR063 boundary event effect authority mismatch"


    let afterInstantiation (authority: EventEffectAuthority) (instantiated: UncheckedMir) =
        let known = Set.union authority.FunctionIds authority.ApplicationIds

        let novel =
            instantiated.Functions
            |> List.filter (fun function' -> not (known.Contains function'.FunctionId))

        let add get table =
            novel
            |> List.fold (fun table function' -> Map.add function'.FunctionId (get function') table) table

        let definitions =
            [ yield! instantiated.Types
              yield! instantiated.TypeTemplates |> List.map _.Definition ]
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            instantiated.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let definitionFor typeId =
            Map.tryFind typeId definitions
            |> Option.orElseWith (fun () ->
                Map.tryFind typeId applications
                |> Option.bind (fun application ->
                    Map.tryFind application.TemplateTypeId definitions
                    |> Option.map (fun definition ->
                        { definition with
                            TypeId = application.TypeId })))

        let functions =
            (instantiated.FunctionTemplates |> List.map _.Function) @ instantiated.Functions

        let isOpaqueOwner typeId =
            definitionFor typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOpaque _ -> true
                | _ -> false)

        let opaqueOwnerRows =
            [ yield!
                  functions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None))
              yield!
                  instantiated.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.OwnerTypeId
                      |> Option.bind (fun owner ->
                          if isOpaqueOwner owner then
                              Some(function'.FunctionId, owner)
                          else
                              None)) ]
            |> Map.ofList

        let semanticDefinitions =
            [ yield! definitions |> Map.toList |> List.map snd
              yield!
                  applications
                  |> Map.toList
                  |> List.choose (fun (_, application) -> definitionFor application.TypeId) ]
            |> List.distinctBy _.TypeId

        let opaqueOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                match definition.Kind, definition.ModuleOwned with
                | MirOpaque _, true -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        let sealedTypes =
            semanticDefinitions
            |> List.choose (fun definition -> if definition.Sealed then Some definition.TypeId else None)
            |> Set.ofList

        let sealedOwnedTypes =
            semanticDefinitions
            |> List.choose (fun definition ->
                if definition.Sealed && definition.ModuleOwned then
                    Some definition.TypeId
                else
                    None)
            |> Set.ofList

        let opaqueAccessRows =
            instantiated.OpaqueAccessRows
            |> Map.fold (fun rows functionId access -> Map.add functionId access rows) authority.OpaqueAccessRows

        let fieldProjectionFunctionIds =
            opaqueAccessRows |> Map.map (fun _ access -> access.Fields)

        // Rows the transform added (interned conformance methods) bring their own mapping;
        // the sealed rows never change.
        let applicationLocals =
            let sealedIds = authority.ApplicationLocals |> List.map _.FunctionId |> Set.ofList

            authority.ApplicationLocals
            @ (instantiated.FunctionApplications
               |> List.filter (_.FunctionId >> sealedIds.Contains >> not)
               |> List.map MirApplicationLocals.ofApplication)

        { authority with
            ApplicationLocals = applicationLocals
            ApplicationIds =
                novel
                |> List.fold (fun ids function' -> Set.add function'.FunctionId ids) authority.ApplicationIds
            CanonicalDisjointFunctionIds = instantiated.CanonicalDisjointFunctionIds
            ImportedOpaqueBodyIds = Set.union authority.ImportedOpaqueBodyIds (importedOpaqueBodyIds instantiated)
            Rows = add (fun function' -> eventEffects function'.Relations) authority.Rows
            Primitives = add _.CompilerPrimitive authority.Primitives
            ConcurrencyPrimitives = add _.ConcurrencyPrimitive authority.ConcurrencyPrimitives
            RuntimeLinks = add _.RuntimeLinkRole authority.RuntimeLinks
            FunctionMetadata =
                instantiated.Functions
                |> List.fold
                    (fun metadata function' ->
                        Map.add
                            function'.FunctionId
                            (function'.AccessSummary, function'.TakeFailureDispositions)
                            metadata)
                    authority.FunctionMetadata
            ParameterRoles =
                instantiated.Functions
                |> List.fold
                    (fun roles function' ->
                        Map.add function'.FunctionId (function'.Parameters |> List.map _.Role) roles)
                    authority.ParameterRoles
            RuntimeHostRoles =
                instantiated.Functions
                |> List.fold
                    (fun roles function' ->
                        match function'.RuntimeHostRoles with
                        | Some role -> Map.add function'.FunctionId role roles
                        | None -> roles)
                    authority.RuntimeHostRoles
            OpaqueAccessRows = opaqueAccessRows
            FieldProjectionFunctionIds = fieldProjectionFunctionIds
            OpaqueOwnerRows = opaqueOwnerRows
            OpaqueOwnedTypes = opaqueOwnedTypes
            SealedTypes = sealedTypes
            SealedOwnedTypes = sealedOwnedTypes }

    let unsafeLocations (authority: EventEffectAuthority) (body: UncheckedMir) =
        let valueTargets (root: MirValue) =
            let pending = Stack<MirValue>()
            let targets = ResizeArray<HirUnsafeCallTarget>()
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirFunctionAddress target
                | MirCall(target, _) when authority.UnsafeFunctions.Contains target ->
                    targets.Add(HirUnsafeFunction target)
                | MirCallableCall(callable, _) when authority.UnsafeCallableTypes.Contains callable.Type ->
                    targets.Add(HirUnsafeCallable callable.Type)
                | _ -> ()

                MirValue.children value |> List.iter pending.Push

            targets |> Seq.toList

        let directTerminatorTarget =
            function
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) when authority.UnsafeFunctions.Contains target ->
                [ HirUnsafeFunction target ]
            | Some(MirCallableInvoke(callable, _, _, _, _)) when authority.UnsafeCallableTypes.Contains callable.Type ->
                [ HirUnsafeCallable callable.Type ]
            | _ -> []

        body.Functions @ (body.FunctionTemplates |> List.map _.Function)
        |> List.collect (fun function' ->
            function'.Blocks
            |> List.collect (fun block ->
                [ yield!
                      block.Instructions
                      |> List.indexed
                      |> List.collect (fun (index, instruction) ->
                          MirInstruction.values instruction
                          |> List.collect valueTargets
                          |> List.map (fun target -> function'.FunctionId, block.Id, index, target))
                  yield!
                      [ yield! MirTerminator.blockValues block.Terminator |> List.collect valueTargets
                        yield! directTerminatorTarget block.Terminator ]
                      |> List.map (fun target -> function'.FunctionId, block.Id, block.Instructions.Length, target) ])

        )
