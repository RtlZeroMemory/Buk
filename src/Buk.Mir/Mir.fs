namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type private BlockDraft =
    { Id: BlockId
      Instructions: ResizeArray<MirInstruction>
      mutable Terminator: MirTerminator option }

module internal MirCore =

    type ExactConformanceSelection =
        | NoExactConformance
        | AmbiguousExactConformance
        | ExactConformance of MirConformance * Map<TypeId, TypeId>

    let selectExactConformance
        (constructors: Map<TypeId, MirTypeConstructor>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (conformances: MirConformance list)
        (actual: TypeId)
        (interfaceId: InterfaceId)
        (interfaceArguments: TypeId list)
        =
        let matchConformance (conformance: MirConformance) =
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
                    | _ ->
                        match Map.tryFind expected typeDefinitions, Map.tryFind found typeDefinitions with
                        | Some { Kind = MirTuple left }, Some { Kind = MirTuple right } when left.Length = right.Length ->
                            List.zip left right
                            |> List.fold
                                (fun state (left, right) ->
                                    state |> Option.bind (fun current -> matchType visiting current left right))
                                (Some bindings)
                        | Some { Kind = MirCallable left }, Some { Kind = MirCallable right } when
                            left.UnsafeCallerObligation = right.UnsafeCallerObligation
                            && left.Scoped = right.Scoped
                            && left.Escaping = right.Escaping
                            && left.NoAlloc = right.NoAlloc
                            && left.NonBlocking = right.NonBlocking
                            && left.Effects = right.Effects
                            && left.Blocking = right.Blocking
                            && left.NoPanic = right.NoPanic
                            && left.NoTrap = right.NoTrap
                            && left.Invocation = right.Invocation
                            && left.ParameterModes = right.ParameterModes
                            && left.Execution = right.Execution
                            && left.ParameterTypes.Length = right.ParameterTypes.Length
                            ->
                            (Some bindings,
                             (left.ResultType, right.ResultType)
                             :: List.zip left.ParameterTypes right.ParameterTypes)
                            ||> List.fold (fun state (left, right) ->
                                state |> Option.bind (fun current -> matchType visiting current left right))
                            |> Option.bind (fun current ->
                                match left.FailureType, right.FailureType with
                                | None, None -> Some current
                                | Some left, Some right -> matchType visiting current left right
                                | _ -> None)
                        | _ ->
                            match Map.tryFind expected fixedArrays, Map.tryFind found fixedArrays with
                            | Some left, Some right when left.Length = right.Length ->
                                matchType visiting bindings left.ElementTypeId right.ElementTypeId
                            | _ -> None

            if
                conformance.InterfaceId <> interfaceId
                || conformance.InterfaceArguments.Length <> interfaceArguments.Length
            then
                None
            else
                (Some Map.empty,
                 (conformance.TargetTypeId, actual)
                 :: List.zip conformance.InterfaceArguments interfaceArguments)
                ||> List.fold (fun state (expected, found) ->
                    state
                    |> Option.bind (fun bindings -> matchType Set.empty bindings expected found))
                |> Option.filter (fun bindings ->
                    parameters |> Set.forall (fun parameter -> Map.containsKey parameter bindings))

        let matching =
            conformances
            |> List.choose (fun conformance ->
                matchConformance conformance
                |> Option.map (fun bindings -> conformance, bindings))

        let matchingById =
            matching
            |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
            |> Map.ofList

        match matching with
        | [] -> NoExactConformance
        | _ ->
            Specialization.selectMostSpecific
                (fun conformanceId ->
                    Map.tryFind conformanceId matchingById
                    |> Option.bind (fst >> _.ParentConformanceId))
                (matchingById |> Map.keys |> Seq.toList)
            |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)
            |> Option.map ExactConformance
            |> Option.defaultValue AmbiguousExactConformance

    let rec valueHasCheckedIndex (value: MirValue) =
        let many values =
            values |> List.exists valueHasCheckedIndex

        match value.Kind with
        | MirBinary(_, (MirSpanPrefix | MirFixedArrayIndex), _) -> true
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values, _)
        | MirSumCase(_, _, values) -> many values
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _) -> valueHasCheckedIndex nested
        | MirBinary(left, _, right) -> valueHasCheckedIndex left || valueHasCheckedIndex right
        | MirProduct(_, fields) -> fields |> List.exists (snd >> valueHasCheckedIndex)
        | MirFixedArrayValue values -> many values
        | MirFixedArrayRepeat(value, _) -> valueHasCheckedIndex value
        | _ -> false

    let private requiresCheckedTerminator =
        function
        | MirAdd
        | MirSubtract
        | MirMultiply
        | MirDivide
        | MirRemainder
        | MirSpanPrefix
        | MirFixedArrayIndex -> true
        | _ -> false

    let private checkedPredecessorValue (blocks: Map<BlockId, MirBlock>) (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess predecessor ->
            Map.tryFind predecessor blocks
            |> Option.bind (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(left, operation, right, resultType, _, _)) when
                    resultType = value.Type && requiresCheckedTerminator operation
                    ->
                    Some
                        { Kind = MirBinary(left, operation, right)
                          Type = resultType }
                | _ -> None)
        | _ -> None

    let blockHasCheckedIndex (block: MirBlock) =
        let instruction =
            function
            | MirStoreLocal(_, value)
            | MirStoreField(_, _, value)
            | MirEvaluate value -> valueHasCheckedIndex value
            | _ -> false

        let terminator =
            match block.Terminator with
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _)) -> valueHasCheckedIndex value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> List.exists valueHasCheckedIndex values
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _)) -> valueHasCheckedIndex left || valueHasCheckedIndex right
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                valueHasCheckedIndex receiver
                || valueHasCheckedIndex index
                || valueHasCheckedIndex value
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> valueHasCheckedIndex left || valueHasCheckedIndex right
            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> valueHasCheckedIndex operand
            | Some(MirTryResult(value, _, _, _, _)) -> valueHasCheckedIndex value
            | _ -> false

        terminator || List.exists instruction block.Instructions

    let private eventEffects relations =
        RelationDescriptor.relations relations
        |> List.filter (function
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _ -> true
            | _ -> false)

    let rec private crossingFactsForType
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        visiting
        typeId
        =
        if
            typeId = builtins.I32
            || typeId = builtins.I64
            || typeId = builtins.U8
            || typeId = builtins.U16
            || typeId = builtins.U32
            || typeId = builtins.USize
            || typeId = builtins.Bool
            || typeId = builtins.Unit
            || typeId = builtins.AllocError
            || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
        then
            Set.ofList [ SendRequired; ShareRequired ]
        elif Set.contains typeId visiting then
            Set.empty
        else
            let visiting = Set.add typeId visiting
            let nested = crossingFactsForType builtins typeDefinitions fixedArrays visiting

            match Map.tryFind typeId typeDefinitions, Map.tryFind typeId fixedArrays with
            | Some definition, _ ->
                let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                let structural =
                    match definition.Kind with
                    | MirBox payload
                    | MirList payload
                    | MirOwnedArray payload
                    | MirShared payload
                    | MirWeak payload
                    | MirSmallList(payload, _, _) -> nested payload
                    | MirAtomic payload ->
                        if nested payload |> Set.contains SendRequired then
                            Set.ofList [ SendRequired; ShareRequired; SyncRequired ]
                        else
                            Set.empty
                    | MirView payload
                    | MirSpan payload ->
                        if nested payload |> Set.contains ShareRequired then
                            Set.singleton ShareRequired
                        else
                            Set.empty
                    | MirMutView _
                    | MirMutableSpan _
                    | MirRawPointer _
                    | MirCFunctionPointer _ -> Set.empty
                    | MirStruct
                    | MirTuple _
                    | MirEnum
                    | MirFlagsEnum
                    | MirUnion
                    | MirOpaque _ when not fields.IsEmpty ->
                        let facts = fields |> List.map (fun field -> nested field.Type)

                        [ if facts |> List.forall (Set.contains SendRequired) then
                              SendRequired
                          if facts |> List.forall (Set.contains ShareRequired) then
                              ShareRequired
                          if facts |> List.exists (Set.contains NoSendRequired) then
                              NoSendRequired ]
                        |> Set.ofList
                    | MirOpaque representation -> nested representation
                    | _ -> Set.empty

                let structural =
                    if definition.NoSendRoot then
                        structural |> Set.remove SendRequired |> Set.add NoSendRequired
                    else
                        structural

                if definition.NoSuspendRoot then
                    Set.add NoSuspendRequired structural
                else
                    structural
            | None, Some array -> nested array.ElementTypeId
            | _ -> Set.empty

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

        { SpawnTypeTemplates = carrierTemplates NativeThreadSpawn (fun _ result -> Some result)
          HandleTypeTemplates = carrierTemplates NativeThreadJoin (fun owner _ -> owner)
          OutcomeTypeTemplates = carrierTemplates NativeThreadJoin (fun _ result -> Some result)
          ScopeTypeTemplates = carrierTemplates NativeThreadScopeSpawn (fun owner _ -> owner)
          ScopeSpawnTypeTemplates = carrierTemplates NativeThreadScopeSpawn (fun _ result -> Some result) }

    let private captureEventEffectAuthority (builtins: BuiltinTypes) (body: UncheckedMir) : EventEffectAuthority =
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
            | MirUnary(MirThreadSpawn target, operand) ->
                (target, ([ Take ], [ operand.Type ], value.Type, None))
                :: concurrencySignatures operand
            | MirUnary(MirThreadJoin target, operand) ->
                (target, ([ Take ], [ operand.Type ], value.Type, None))
                :: concurrencySignatures operand
            | MirBinary(left, (MirScopeSpawn target | MirThreadScopeSpawn target), right) ->
                (target, ([ Change; Take ], [ left.Type; right.Type ], value.Type, None))
                :: nested [ left; right ]
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _)
            | MirAtomicOperation(_, values)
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
            | MirCasePayload(nested, _, _)
            | MirAwait nested
            | MirFixedArrayRepeat(nested, _) -> concurrencySignatures nested
            | MirBinary(left, _, right) -> nested [ left; right ]
            | _ -> []

        let instructionSignatures =
            function
            | MirStoreLocal(_, value)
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
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> List.collect concurrencySignatures values
            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                List.collect concurrencySignatures (callable :: values)
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _))
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> List.collect concurrencySignatures [ left; right ]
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

            let rec substituteType substitution visiting typeId =
                match Map.tryFind typeId substitution with
                | Some replacement -> replacement
                | None when Set.contains typeId visiting -> typeId
                | None ->
                    match Map.tryFind typeId typeApplications with
                    | Some application ->
                        let visiting = Set.add typeId visiting
                        let template = substituteType substitution visiting application.TemplateTypeId

                        let arguments =
                            application.Arguments |> List.map (substituteType substitution visiting)

                        Map.tryFind (template, arguments) typeApplicationsByKey
                        |> Option.defaultValue typeId
                    | None -> typeId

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

        { I32 = builtins.I32
          Rows = rows
          Primitives = primitives
          ConcurrencyPrimitives = concurrencyPrimitives
          ConcurrencySignatures = concurrencySignatureRows
          RuntimeLinks = runtimeLinks
          FunctionIds = body.Functions |> List.map _.FunctionId |> Set.ofList
          TemplateIds = body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList
          ApplicationIds = executableApplications |> List.map _.FunctionId |> Set.ofList
          PrimitiveGenericArities = primitiveGenericArities
          InterfaceIds = body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList
          CExports = body.CExports |> Map.ofList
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
          SourceBlocks = body.SourceBlocks
          SourceLocals = body.SourceLocals
          SourcePoints = body.SourcePoints
          FunctionOrigins = body.FunctionOrigins
          LocalOrigins = body.LocalOrigins }

    let internal verifyEventEffectAuthority (authority: EventEffectAuthority) (body: UncheckedMir) =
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

        let cExports = body.CExports |> Map.ofList

        let validPrimitiveShape isTemplate (function': MirFunction) =
            match function'.CompilerPrimitive with
            | Some SuspendExecution ->
                CompilerPrimitiveContract.validSuspendExecution
                    authority.I32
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
            | Some DriveExecution ->
                (isTemplate || authority.ApplicationIds.Contains function'.FunctionId)
                && CompilerPrimitiveContract.validDriveExecution
                    { GenericArity =
                        Map.tryFind function'.FunctionId authority.PrimitiveGenericArities
                        |> Option.defaultValue 0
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

        let validIdentityDomain =
            (if body.Phase = SemanticGeneric then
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
                && validPrimitiveShape false function')

        let validTemplates =
            body.FunctionTemplates
            |> List.forall (fun template ->
                valid template.Function.FunctionId template.Function.Relations
                && validPrimitive template.Function
                && validConcurrencyPrimitive template.Function
                && validRuntimeLink template.Function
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
            |> List.forall (fun method' -> valid method'.FunctionId method'.Relations)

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

        if
            validIdentityDomain
            && validFunctions
            && validTemplates
            && validImportedFunctions
            && validInterfaces
            && validCExports
            && validAssociatedAuthority
            && validCleanupAuthority
            && (body.Phase <> SemanticGeneric
                || nativeThreadTemplateAuthority body = authority.NativeThreadTemplates)
            && body.SourceBlocks = authority.SourceBlocks
            && body.SourceLocals = authority.SourceLocals
            && body.SourcePoints = authority.SourcePoints
            && body.FunctionOrigins = authority.FunctionOrigins
            && body.LocalOrigins = authority.LocalOrigins
        then
            Ok body
        else
            Error "MIR063 boundary event effect authority mismatch"

    let infer
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (mutableLocals: Set<LocalId>)
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let rec carriesView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.Allocator
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                false
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    definition.Kind = MirViewStruct
                    || (match definition.Kind with
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = MirOpaque representation } -> carriesView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> carriesView (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && carriesView (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let rec place projections (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirOpaque _ } -> place [] receiver
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary((MirPointerReinterpret | MirViewFromRaw | MirMutViewFromRaw | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       nested) -> place projections nested
            | MirBinary(nested, (MirSpanFromRaw | MirMutableSpanFromRaw), _) -> place projections nested
            | _ -> None

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let cases =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let rec boundaryType typeId path =
            match path, Map.tryFind typeId typeDefinitions with
            | [], _ -> Some typeId
            | name :: rest, Some definition ->
                match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                | Some field -> boundaryType field.Type rest
                | None ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                    |> Option.bind (fun case ->
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                            boundaryType case.Fields.Head.Type fieldRest
                        | _ -> boundaryType case.Fields.Head.Type rest)
            | _ -> None

        let opaqueResultTarget target =
            target.Root = ResultRoot
            && (boundaryType function'.ResultType target.Path
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirOpaque _ -> true
                    | _ -> false))

        let projectionNames projections =
            projections
            |> List.fold
                (fun names projection ->
                    names
                    |> Option.bind (fun values ->
                        match projection with
                        | FieldProjection field ->
                            Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                        | CaseFieldProjection(caseId, field) ->
                            Map.tryFind caseId cases
                            |> Option.bind (fun case ->
                                if case.Fields.Length = 1 then
                                    Some(values @ [ case.Name ])
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> values @ [ case.Name; fieldName ]))
                        | IndexProjection _
                        | RangeProjection _ -> None))
                (Some [])

        let mutable origins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                let root =
                    if function'.HasReceiver && index = 0 then
                        ReceiverRoot
                    else
                        ParameterRoot(index - if function'.HasReceiver then 1 else 0)

                parameter.LocalId, ({ Root = root; Path = [] }, parameter.Mode))
            |> Map.ofList

        let rec origin value =
            match place [] value with
            | Some source ->
                Map.tryFind source.Root origins
                |> Option.bind (fun (boundary, mode) ->
                    projectionNames source.Projections
                    |> Option.map (fun path ->
                        let mode =
                            match value.Kind, Map.tryFind value.Type typeDefinitions with
                            | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirSpanUtf8View | MirFixedArrayAsSpan | MirListAsSpan | MirSmallListAsSpan),
                                       _),
                              _
                            | _, Some { Kind = MirView _ }
                            | _, Some { Kind = MirSpan _ } -> Look
                            | _ -> mode

                        { boundary with
                            Path = boundary.Path @ path },
                        mode))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> origin checkedValue
                | None ->
                    match value.Kind with
                    | MirBinary(source, (MirSpanPrefix | MirSpanFromRaw | MirMutableSpanFromRaw | MirFixedArrayIndex), _) ->
                        origin source
                    | _ ->
                        match Map.tryFind value.Type typeDefinitions with
                        | Some definition when definition.Kind = MirViewStruct ->
                            resolveCall value |> Option.bind callOrigin
                        | _ -> None

        and callOrigin (hasReceiver, _, relations, arguments) =
            let source =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | SharedBorrow({ Root = ResultRoot; Path = [] }, [ source ]) -> Some source
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, source) -> Some source
                    | BackedBy({ Root = ResultRoot; Path = [] }, [ source ]) -> Some source
                    | _ -> None)

            match source with
            | [ boundary ] ->
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind origin
                |> Option.map (fun (place, mode) ->
                    { place with
                        Path = place.Path @ boundary.Path },
                    mode)
            | _ -> None

        let mutable ownedLocals = Set.empty

        let rec owned (value: MirValue) =
            match value.Kind with
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant -> true
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       _) -> true
            | MirLoadLocal local -> Set.contains local ownedLocals
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCasePayload(nested, _, _) -> owned nested
            | MirBinary(left, _, right) -> owned left && owned right
            | MirProduct(_, fields) -> fields |> List.forall (snd >> owned)
            | MirFixedArrayValue values -> values |> List.forall owned
            | MirFixedArrayRepeat(value, _) -> owned value
            | MirSumCase(_, _, values) -> values |> List.forall owned
            | _ -> false

        let instructions = function'.Blocks |> List.collect _.Instructions
        let terminators = function'.Blocks |> List.choose _.Terminator

        let storeCounts =
            instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableCompilerBorrow (value: MirValue) =
            match value.Kind with
            | MirUnary((MirPointerReinterpret | MirViewFromRaw | MirMutViewFromRaw | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       _) -> true
            | MirBinary(_, (MirSpanFromRaw | MirMutableSpanFromRaw), _) -> true
            | _ -> false

        let mutable changed = true

        while changed do
            changed <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when
                    (not (mutableLocals.Contains local) || stableCompilerBorrow value)
                    && Map.tryFind local storeCounts = Some 1
                    && not (Map.containsKey local origins)
                    && not (Set.contains local ownedLocals)
                    ->
                    match origin value with
                    | Some source ->
                        origins <- Map.add local source origins
                        changed <- true
                    | None when not (carriesView Set.empty value.Type) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None when owned value ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None -> ()
                | _ -> ()

        let mutable joinedOrigins = origins |> Map.map (fun _ source -> [ source ])
        let mutable joinedChanged = true
        let mutable inferenceDiverged = false

        let rec joinedOrigin value =
            match place [] value with
            | Some source ->
                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    projectionNames source.Projections
                    |> Option.map (fun path ->
                        values
                        |> List.map (fun (boundary, mode) ->
                            let mode =
                                match Map.tryFind value.Type typeDefinitions with
                                | Some { Kind = MirView _ }
                                | Some { Kind = MirSpan _ } -> Look
                                | _ -> mode

                            { boundary with
                                Path = boundary.Path @ path },
                            mode)))
            | None ->
                match checkedPredecessorValue blocks value with
                | Some checkedValue -> joinedOrigin checkedValue
                | None ->
                    match value.Kind with
                    | MirBinary(source, (MirSpanPrefix | MirSpanFromRaw | MirMutableSpanFromRaw | MirFixedArrayIndex), _) ->
                        joinedOrigin source
                    | _ -> resolveCall value |> Option.bind joinedCallOrigins

        and joinedCallOrigins (hasReceiver, _, relations, arguments) =
            let boundaryOrigins boundary =
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind joinedOrigin
                |> Option.map (fun values ->
                    values
                    |> List.map (fun (source, mode) ->
                        { source with
                            Path = source.Path @ boundary.Path },
                        mode))

            let exact =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | Owned { Root = ResultRoot; Path = [] } -> Some(Choice1Of3())
                    | SharedBorrow({ Root = ResultRoot; Path = [] }, sources) -> Some(Choice2Of3 sources)
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, source) -> Some(Choice3Of3 source)
                    | _ -> None)

            if exact.IsEmpty then
                None
            else
                exact
                |> List.fold
                    (fun state relation ->
                        state
                        |> Option.bind (fun accumulated ->
                            match relation with
                            | Choice1Of3 _ -> Some accumulated
                            | Choice2Of3 sources ->
                                sources
                                |> List.map boundaryOrigins
                                |> List.fold (Option.map2 (@)) (Some accumulated)
                            | Choice3Of3 source -> boundaryOrigins source |> Option.map ((@) accumulated)))
                    (Some [])
                |> Option.map (List.distinct >> List.sort)

        let mutable joinedPasses = 0

        while joinedChanged && joinedPasses <= instructions.Length do
            joinedPasses <- joinedPasses + 1
            joinedChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match joinedOrigin value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local joinedOrigins |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local joinedOrigins <> Some combined then
                            joinedOrigins <- Map.add local combined joinedOrigins
                            joinedChanged <- true
                    | None -> ()
                | _ -> ()

        if joinedChanged then
            inferenceDiverged <- true

        let mutable localFacts =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * PassingMode)) list>

        let mutable unresolvedFactLocals = Set.empty<LocalId>

        let mutable sourceFactsByLocal =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * PassingMode)) list>

        let mutable unresolvedSourceLocals = Set.empty<LocalId>

        let projectFacts
            (target: BoundaryPlace)
            (path: string list)
            (values: (BoundaryPlace * (BoundaryPlace * PassingMode)) list)
            =
            values
            |> List.choose (fun (nestedTarget, (source, mode)) ->
                let shared = min nestedTarget.Path.Length path.Length

                if List.take shared nestedTarget.Path <> List.take shared path then
                    None
                elif nestedTarget.Path.Length <= path.Length then
                    Some(
                        target,
                        ({ source with
                            Path = source.Path @ (path |> List.skip nestedTarget.Path.Length) },
                         mode)
                    )
                else
                    Some(
                        { target with
                            Path = target.Path @ (nestedTarget.Path |> List.skip path.Length) },
                        (source, mode)
                    ))
            |> List.distinct
            |> List.sort

        let rec facts target (value: MirValue) =
            match place [] value with
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source ->
                match Map.tryFind source.Root localFacts with
                | Some values ->
                    projectionNames source.Projections
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> factsCore target value
            | None -> factsCore target value

        and factsCore target (value: MirValue) =
            match resolveCall value with
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources when carriesView Set.empty value.Type ->
                    Some(sources |> List.map (fun source -> target, source))
                | Some _ -> Some []
                | None when not (carriesView Set.empty value.Type) || owned value -> Some []
                | None -> factsComposite target value

        and factsComposite target (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested) -> facts target nested
            | MirOpaquePack(_, nested) ->
                facts { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                let target =
                                    if opaqueResultTarget target then
                                        target
                                    else
                                        { target with
                                            Path = target.Path @ [ name ] }

                                facts target nested |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (facts target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> facts target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, value) ->
                            state
                            |> Option.bind (fun accumulated ->
                                facts
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    value
                                |> Option.map (fun nested -> accumulated @ nested)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    facts { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            | MirCasePayload(nested, caseId, field) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        facts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | MirBinary(source, (MirSpanPrefix | MirSpanFromRaw | MirMutableSpanFromRaw), _) ->
                joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ [ "Some" ] },
                        origin))
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ [ "Some" ] },
                        origin))
            | _ -> None

        and callFacts target (hasReceiver, _, relations, arguments) =
            let boundaryOrigins boundary =
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind (fun argument ->
                    sourceFacts { Root = ResultRoot; Path = [] } argument
                    |> Option.map (fun values ->
                        projectFacts { Root = ResultRoot; Path = [] } boundary.Path values
                        |> List.map snd))

            let resultRelations =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | Owned({ Root = ResultRoot } as result) -> Some(Choice1Of3 result)
                    | SharedBorrow(({ Root = ResultRoot } as result), sources) -> Some(Choice2Of3(result, sources))
                    | ExclusiveBorrow(({ Root = ResultRoot } as result), source) -> Some(Choice3Of3(result, source))
                    | _ -> None)

            if resultRelations.IsEmpty then
                None
            else
                resultRelations
                |> List.fold
                    (fun state relation ->
                        state
                        |> Option.bind (fun accumulated ->
                            let targetFor result =
                                { target with
                                    Path = target.Path @ result.Path }

                            match relation with
                            | Choice1Of3 _ -> Some accumulated
                            | Choice2Of3(result, sources) ->
                                sources
                                |> List.map boundaryOrigins
                                |> List.fold
                                    (fun values source ->
                                        Option.map2
                                            (fun current mapped ->
                                                (mapped |> List.map (fun value -> targetFor result, value))
                                                @ current)
                                            values
                                            source)
                                    (Some accumulated)
                            | Choice3Of3(result, source) ->
                                boundaryOrigins source
                                |> Option.map (fun values ->
                                    (values |> List.map (fun value -> targetFor result, value)) @ accumulated)))
                    (Some [])

        and sourceFacts target (value: MirValue) =
            match place [] value with
            | Some source when Set.contains source.Root unresolvedSourceLocals -> None
            | Some source ->
                match Map.tryFind source.Root sourceFactsByLocal with
                | Some values ->
                    projectionNames source.Projections
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> sourceFactsCore target value
            | None -> sourceFactsCore target value

        and sourceFactsCore target (value: MirValue) =
            match resolveCall value with
            | Some call -> callFacts target call
            | None ->
                match joinedOrigin value with
                | Some sources -> Some(sources |> List.map (fun source -> target, source))
                | None when not (carriesView Set.empty value.Type) || owned value -> Some []
                | None -> sourceFactsComposite target value

        and sourceFactsComposite target (value: MirValue) =
            match value.Kind with
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirErasedPack(_, _, nested) -> sourceFacts target nested
            | MirOpaquePack(_, nested) ->
                sourceFacts { Root = ResultRoot; Path = [] } nested
                |> Option.map (List.map (fun (_, source) -> target, source))
            | MirProduct(_, fields) ->
                fields
                |> List.fold
                    (fun state (field, nested) ->
                        state
                        |> Option.bind (fun accumulated ->
                            Map.tryFind field fieldNames
                            |> Option.bind (fun name ->
                                let target =
                                    if opaqueResultTarget target then
                                        target
                                    else
                                        { target with
                                            Path = target.Path @ [ name ] }

                                sourceFacts target nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                    (Some [])
            | MirFixedArrayValue values ->
                values
                |> List.fold (fun state nested -> Option.map2 (@) state (sourceFacts target nested)) (Some [])
            | MirFixedArrayRepeat(nested, _) -> sourceFacts target nested
            | MirSumCase(_, caseId, values) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    List.zip case.Fields values
                    |> List.fold
                        (fun state (field, nested) ->
                            state
                            |> Option.bind (fun accumulated ->
                                sourceFacts
                                    { target with
                                        Path =
                                            target.Path
                                            @ (if case.Fields.Length = 1 then
                                                   [ case.Name ]
                                               else
                                                   [ case.Name; field.Name ]) }
                                    nested
                                |> Option.map (fun nestedFacts -> accumulated @ nestedFacts)))
                        (Some []))
            | MirField(nested, field) ->
                Map.tryFind field fieldNames
                |> Option.bind (fun name ->
                    sourceFacts { Root = ResultRoot; Path = [] } nested
                    |> Option.map (projectFacts target [ name ]))
            | MirCasePayload(nested, caseId, field) ->
                Map.tryFind caseId cases
                |> Option.bind (fun case ->
                    let path =
                        if case.Fields.Length = 1 then
                            Some [ case.Name ]
                        else
                            Map.tryFind field fieldNames
                            |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                    path
                    |> Option.bind (fun path ->
                        sourceFacts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (projectFacts target path)))
            | MirBinary(source, (MirSpanPrefix | MirSpanFromRaw | MirMutableSpanFromRaw), _) ->
                joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
            | MirBinary(source, operation, _) when
                operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirListGetChecked
                ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ [ "Some" ] },
                        origin))
            | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                joinedOrigin source
                |> Option.map (fun origins ->
                    origins
                    |> List.map (fun origin ->
                        { target with
                            Path = target.Path @ [ "Some" ] },
                        origin))
            | _ -> None

        let mutable sourceFactsChanged = true
        let mutable sourceFactPasses = 0

        while sourceFactsChanged && sourceFactPasses <= instructions.Length do
            sourceFactPasses <- sourceFactPasses + 1
            sourceFactsChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match sourceFacts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local sourceFactsByLocal |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local sourceFactsByLocal <> Some combined then
                            sourceFactsByLocal <- Map.add local combined sourceFactsByLocal
                            sourceFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if sourceFactsChanged then
            inferenceDiverged <- true

        let mutable sourcePoisonChanged = true

        while sourcePoisonChanged do
            let unresolved =
                instructions
                |> List.choose (function
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && (sourceFacts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedSourceLocals

            sourcePoisonChanged <- unresolved <> unresolvedSourceLocals
            unresolvedSourceLocals <- unresolved

        let mutable localFactsChanged = true
        let mutable localFactPasses = 0

        while localFactsChanged && localFactPasses <= instructions.Length do
            localFactPasses <- localFactPasses + 1
            localFactsChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match facts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local localFacts |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local localFacts <> Some combined then
                            localFacts <- Map.add local combined localFacts
                            localFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if localFactsChanged then
            inferenceDiverged <- true

        let mutable factPoisonChanged = true

        while factPoisonChanged do
            let unresolved =
                instructions
                |> List.choose (function
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && carriesView Set.empty value.Type
                        && (facts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedFactLocals

            factPoisonChanged <- unresolved <> unresolvedFactLocals
            unresolvedFactLocals <- unresolved

        let storeCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let rec changesArgument (value: MirValue) =
            match value.Kind with
            | MirPass(_, Change, _, _, _) -> true
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested) -> changesArgument nested
            | _ -> changesValue value

        and changesValue (value: MirValue) =
            let any values = values |> List.exists changesValue
            let anyArguments values = values |> List.exists changesArgument

            match value.Kind with
            | MirPass(_, Change, _, _, _) -> true
            | MirCall(_, values)
            | MirInterfaceCall(_, _, _, values, _) -> anyArguments values
            | MirAtomicOperation(_, values) -> anyArguments values
            | MirFixedArrayValue values
            | MirSumCase(_, _, values) -> any values
            | MirCallableCall(callable, values) -> changesValue callable || anyArguments values
            | MirClosedThunk(_, fields, _, _, _)
            | MirProduct(_, fields) -> fields |> List.exists (snd >> changesValue)
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCaseTest(nested, _)
            | MirCasePayload(nested, _, _)
            | MirAwait nested
            | MirFixedArrayRepeat(nested, _) -> changesValue nested
            | MirBinary(left, _, right) -> changesValue left || changesValue right
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirLoadLocal _
            | MirFunctionAddress _
            | MirInvokeSuccess _
            | MirInvokeFailure _ -> false

        let changesTerminator =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirTryResult(value, _, _, _, _))
            | Some(MirBranch(value, _, _)) -> changesValue value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.exists changesArgument
            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                changesValue callable || (values |> List.exists changesArgument)
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _))
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> changesArgument left || changesArgument right
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                changesArgument receiver || changesArgument index || changesArgument value
            | Some(MirCheckedRefCount(_, value, _, _, _)) -> changesArgument value
            | Some MirPanic
            | Some MirTrap
            | Some(MirGoto _)
            | Some MirUnreachable
            | None -> false

        let changes =
            function'.Blocks
            |> List.exists (fun block ->
                (block.Instructions
                 |> List.exists (function
                     | MirStoreLocal(local, value) ->
                         (mutableLocals.Contains local
                          && Map.tryFind local storeCounts |> Option.defaultValue 0 > 1)
                         || changesValue value
                     | MirStoreField _ -> true
                     | MirEvaluate value -> changesValue value
                     | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                         captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                     | MirDeclareLocal _
                     | MirRegisterCleanup _
                     | MirRunCleanups _
                     | MirRetireLocal _
                     | MirStorageReclaim _
                     | MirCancellationSnapshot _
                     | MirSuspendPoint _ -> false))
                || changesTerminator block.Terminator)

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if
            inferenceDiverged
            || not (carriesView Set.empty function'.ResultType)
            || returned.IsEmpty
        then
            None
        else
            let result = { Root = ResultRoot; Path = [] }
            let resolved = returned |> List.map (facts result)

            if
                resolved |> List.forall Option.isNone
                || (not allowPartial && resolved |> List.exists Option.isNone)
            then
                None
            else
                let inferredFacts = resolved |> List.choose id |> List.collect id |> List.distinct

                let rec boundaryType typeId path =
                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> Some typeId
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> boundaryType field.Type rest
                        | None ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            |> Option.bind (fun case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    boundaryType case.Fields.Head.Type fieldRest
                                | _ -> boundaryType case.Fields.Head.Type rest)
                    | _ -> None

                let rec addressBacked visiting typeId =
                    typeId = builtins.StringView
                    || (not (Set.contains typeId visiting)
                        && (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirSpan _
                                | MirMutableSpan _ -> true
                                | MirOpaque _ -> true
                                | _ -> false)))

                let targetIsAddressBacked target =
                    target.Root = ResultRoot
                    && (boundaryType function'.ResultType target.Path
                        |> Option.exists (addressBacked Set.empty))

                let inferred =
                    if inferredFacts.IsEmpty then
                        Some [ Owned result ]
                    else
                        inferredFacts
                        |> List.groupBy fst
                        |> List.fold
                            (fun relations (target, sources) ->
                                relations
                                |> Option.bind (fun accumulated ->
                                    let sources = sources |> List.map snd |> List.distinct

                                    if sources |> List.forall (snd >> (=) Look) then
                                        let places = sources |> List.map fst
                                        let borrow = SharedBorrow(target, places) :: accumulated

                                        Some(
                                            if targetIsAddressBacked target then
                                                BackedBy(target, places) :: borrow
                                            else
                                                borrow
                                        )
                                    elif
                                        sources.Length = 1
                                        && snd sources.Head = Change
                                        && (not changes
                                            || (function'.ConcurrencyPrimitive
                                                |> Option.exists Concurrency.permitsChangedExclusiveReturn))
                                    then
                                        let source = fst sources.Head
                                        let borrow = ExclusiveBorrow(target, source) :: accumulated

                                        Some(
                                            if targetIsAddressBacked target then
                                                BackedBy(target, [ source ]) :: borrow
                                            else
                                                borrow
                                        )
                                    elif sources |> List.forall (snd >> (=) Take) then
                                        Some(Owned target :: accumulated)
                                    else
                                        None))
                            (Some [])

                inferred

    let internal verifyBoundaryLoans
        (builtins: BuiltinTypes)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (functions: Map<FunctionId, MirFunction>)
        (importedFunctions: Map<FunctionId, MirImportedFunction>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (conformances: MirConformance list)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let storeCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableStorage local =
            not (mutableLocals.Contains local) || Map.tryFind local storeCounts = Some 1

        let immutableInitializers =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, value) when
                    not (mutableLocals.Contains local) && Map.tryFind local storeCounts = Some 1
                    ->
                    Some(local, value)
                | _ -> None)
            |> Map.ofList

        let needsCarrierGuard local =
            mutableLocals.Contains local
            && (Map.tryFind local localTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirUnion))

        let tracksMutableCarrier local =
            not (mutableLocals.Contains local)
            || (Map.tryFind local localTypes
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition -> definition.Kind = MirViewStruct || definition.Kind = MirUnion))

        let pointIds = Dictionary<BlockId * int, PointId>()
        let mutable nextPoint = 0

        for block in function'.Blocks do
            for index = 0 to block.Instructions.Length do
                pointIds[(block.Id, index)] <- PointId.create nextPoint
                nextPoint <- nextPoint + 1

        let point block index = pointIds[(block, index)]
        let firstPoint block = point block 0

        let successors =
            function
            | Some(MirInvoke(_, _, success, failure))
            | Some(MirBoxCreate(_, _, _, success, failure))
            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
            | Some(MirListReserve(_, _, success, failure))
            | Some(MirSystemListReserve(_, _, success, failure))
            | Some(MirSmallListAdd(_, _, success, failure))
            | Some(MirSmallListSet(_, _, _, success, failure))
            | Some(MirCheckedBinary(_, _, _, _, success, failure))
            | Some(MirCheckedRefCount(_, _, _, success, failure))
            | Some(MirTryResult(_, _, success, _, failure))
            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
            | Some(MirInvokeNoPanic(_, _, success))
            | Some(MirGoto success) -> [ success ]
            | Some(MirInvokePanic(_, _, success, panic)) -> [ success; panic ]
            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
            | Some(MirInterfaceInvoke(_, _, _, _, success, failure, interfaceArguments)) -> [ success; failure ]
            | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, interfaceArguments)) -> [ success ]
            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, interfaceArguments)) -> [ success; panic ]
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic, interfaceArguments)) ->
                [ success; failure; panic ]
            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                success :: (failure |> Option.toList) @ (panic |> Option.toList)
            | _ -> []

        let edges =
            [ for block in function'.Blocks do
                  for index = 0 to block.Instructions.Length - 1 do
                      yield point block.Id index, point block.Id (index + 1)

                  for target in successors block.Terminator do
                      match pointIds.TryGetValue((target, 0)) with
                      | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                      | _ -> () ]

        let rec place projections (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary((MirPointerReinterpret | MirViewFromRaw | MirMutViewFromRaw | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       nested) -> place projections nested
            | MirBinary(nested, (MirSpanFromRaw | MirMutableSpanFromRaw), _) -> place projections nested
            | _ -> None

        let rec appendPath typeId names place' =
            match names with
            | [] -> Some place'
            | name :: rest ->
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = MirView payload }
                | Some { Kind = MirMutView payload } -> appendPath payload names place'
                | Some { Kind = (MirStruct | MirViewStruct | MirTuple _ | MirOpaque _)
                         Fields = fields } ->
                    fields
                    |> List.tryFind (fun field -> field.Name = name)
                    |> Option.bind (fun field ->
                        appendPath
                            field.Type
                            rest
                            { place' with
                                Projections = place'.Projections @ [ FieldProjection field.FieldId ] })
                | Some definition when definition.Kind = MirUnion || definition.Kind = MirEnum ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name)
                    |> Option.bind (fun case ->
                        if case.Fields.Length = 1 then
                            let field = case.Fields.Head

                            let rest =
                                match rest with
                                | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                                | _ -> rest

                            appendPath
                                field.Type
                                rest
                                { place' with
                                    Projections =
                                        place'.Projections @ [ CaseFieldProjection(case.CaseId, field.FieldId) ] }
                        else
                            match rest with
                            | [] -> Some place'
                            | fieldName :: fieldRest ->
                                case.Fields
                                |> List.tryFind (fun field -> field.Name = fieldName)
                                |> Option.bind (fun field ->
                                    appendPath
                                        field.Type
                                        fieldRest
                                        { place' with
                                            Projections =
                                                place'.Projections
                                                @ [ CaseFieldProjection(case.CaseId, field.FieldId) ] }))
                | _ -> None

        let effectiveInterfaceRelations subject interfaceId interfaceArguments slot =
            match Map.tryFind slot interfaceMethods with
            | Some(owner, _, method') when owner = interfaceId ->
                let relations =
                    (match
                        selectExactConformance
                            constructors
                            typeApplications
                            typeDefinitions
                            fixedArrays
                            conformances
                            subject
                            interfaceId
                            interfaceArguments
                     with
                     | ExactConformance(conformance, _) ->
                         RelationDescriptor.instantiateAssociated
                             conformance.AssociatedRelations
                             method'.RelationApplications
                             method'.Relations
                         |> Result.toOption
                     | NoExactConformance
                     | AmbiguousExactConformance -> None)
                    |> Option.orElseWith (fun () ->
                        if method'.RelationApplications.IsEmpty then
                            Some method'.Relations
                        else
                            None)

                relations
                |> Option.map (fun relations ->
                    method'.HasReceiver,
                    method'.ResultType,
                    relations,
                    (method'.AccessSummary
                     |> AccessSummary.accesses
                     |> function
                         | [] -> None
                         | _ -> Some method'.AccessSummary))
            | _ -> None

        let callable target arguments =
            match Map.tryFind target functions with
            | Some callee ->
                Some(
                    callee.HasReceiver,
                    callee.ResultType,
                    callee.Relations,
                    (callee.AccessSummary
                     |> AccessSummary.accesses
                     |> function
                         | [] -> None
                         | _ -> Some callee.AccessSummary),
                    arguments
                )
            | None ->
                Map.tryFind target importedFunctions
                |> Option.map (fun callee ->
                    callee.HasReceiver,
                    callee.ResultType,
                    callee.Relations,
                    (if
                         callee.Ffi.IsNone
                         && callee.ConcurrencyPrimitive.IsNone
                         && callee.RuntimeLinkRole.IsNone
                     then
                         Some callee.AccessSummary
                     else
                         callee.AccessSummary
                         |> AccessSummary.accesses
                         |> function
                             | [] -> None
                             | _ -> Some callee.AccessSummary),
                    arguments)

        let terminatorCall =
            function
            | Some(MirInvoke(target, arguments, _, _))
            | Some(MirInvokeNoPanic(target, arguments, _))
            | Some(MirInvokePanic(target, arguments, _, _))
            | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> callable target arguments
            | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, _, _, interfaceArguments))
            | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, _, interfaceArguments))
            | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, _, _, interfaceArguments))
            | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, target, arguments, _, _, _, interfaceArguments)) ->
                effectiveInterfaceRelations subject interfaceId interfaceArguments target
                |> Option.map (fun (hasReceiver, resultType, relations, accessSummary) ->
                    hasReceiver, resultType, relations, accessSummary, arguments)
            | _ -> None

        let rec valueBoundaryAt visiting (value: MirValue) path =
            let passed =
                match value.Kind with
                | MirPass(_, _, _, _, nested) -> nested
                | _ -> value

            let passed = checkedPredecessorValue blocks passed |> Option.defaultValue passed

            let direct () =
                match place [] passed |> Option.bind (appendPath passed.Type path) with
                | Some place -> Some place
                | None ->
                    match passed.Kind, path with
                    | MirProduct(typeId, fields), name :: rest ->
                        Map.tryFind typeId typeDefinitions
                        |> Option.bind (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun field -> field.Name = name)
                            |> Option.bind (fun field ->
                                fields
                                |> List.tryFind (fst >> (=) field.FieldId)
                                |> Option.bind (snd >> fun nested -> valueBoundaryAt visiting nested rest)))
                    | MirSumCase(typeId, caseId, values), caseName :: rest ->
                        Map.tryFind typeId typeDefinitions
                        |> Option.bind (fun definition ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.CaseId = caseId && case.Name = caseName))
                        |> Option.bind (fun case ->
                            if case.Fields.Length = 1 then
                                let field = case.Fields.Head

                                let rest =
                                    match rest with
                                    | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                                    | _ -> rest

                                values
                                |> List.tryHead
                                |> Option.bind (fun nested -> valueBoundaryAt visiting nested rest)
                            else
                                match rest with
                                | fieldName :: fieldRest ->
                                    List.zip case.Fields values
                                    |> List.tryPick (fun (field, nested) ->
                                        if field.Name = fieldName then
                                            Some(valueBoundaryAt visiting nested fieldRest)
                                        else
                                            None)
                                    |> Option.flatten
                                | [] -> None)
                    | _ ->
                        let call =
                            match passed.Kind with
                            | MirCall(target, arguments) ->
                                callable target arguments
                                |> Option.map (fun (hasReceiver, _, relations, _, arguments) ->
                                    hasReceiver, relations, arguments)
                            | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                                effectiveInterfaceRelations subject interfaceId interfaceArguments target
                                |> Option.map (fun (hasReceiver, _, relations, _) -> hasReceiver, relations, arguments)
                            | MirInvokeSuccess predecessor ->
                                Map.tryFind predecessor blocks
                                |> Option.bind (fun block -> terminatorCall block.Terminator)
                                |> Option.map (fun (hasReceiver, _, relations, _, arguments) ->
                                    hasReceiver, relations, arguments)
                            | _ -> None

                        call
                        |> Option.bind (fun (hasReceiver, relations, arguments) ->
                            RelationDescriptor.relations relations
                            |> List.choose (function
                                | SharedBorrow(({ Root = ResultRoot } as result), [ source ])
                                | ExclusiveBorrow(({ Root = ResultRoot } as result), source) when
                                    result.Path.Length <= path.Length
                                    && List.take result.Path.Length path = result.Path
                                    ->
                                    Some(source, path |> List.skip result.Path.Length)
                                | _ -> None)
                            |> function
                                | [ (source, suffix) ] ->
                                    let index =
                                        match source.Root with
                                        | ReceiverRoot when hasReceiver -> Some 0
                                        | ParameterRoot index when index >= 0 ->
                                            Some(index + if hasReceiver then 1 else 0)
                                        | _ -> None

                                    index
                                    |> Option.bind (fun index -> List.tryItem index arguments)
                                    |> Option.bind (fun argument ->
                                        valueBoundaryAt visiting argument (source.Path @ suffix))
                                | _ -> None)

            match passed.Kind, path with
            | MirLoadLocal local, _ :: _ when not (Set.contains local visiting) ->
                match Map.tryFind passed.Type typeDefinitions, Map.tryFind local immutableInitializers with
                | Some { Kind = MirViewStruct }, Some initializer ->
                    valueBoundaryAt (Set.add local visiting) initializer path
                    |> Option.orElseWith direct
                | _ -> direct ()
            | _ -> direct ()

        let valueBoundary = valueBoundaryAt Set.empty

        let boundaryPlace hasReceiver arguments boundary =
            let index =
                match boundary.Root with
                | ReceiverRoot when hasReceiver -> Some 0
                | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                | _ -> None

            index
            |> Option.bind (fun index -> List.tryItem index arguments)
            |> Option.bind (fun argument -> valueBoundary argument boundary.Path)

        let directCall (value: MirValue) =
            match value.Kind with
            | MirCall(target, arguments) -> callable target arguments
            | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                effectiveInterfaceRelations subject interfaceId interfaceArguments target
                |> Option.map (fun (hasReceiver, resultType, relations, accessSummary) ->
                    hasReceiver, resultType, relations, accessSummary, arguments)
            | _ -> None

        let invokedCall predecessor =
            Map.tryFind predecessor blocks
            |> Option.bind (fun block -> terminatorCall block.Terminator)

        let resolvedCall (value: MirValue) =
            match value.Kind with
            | MirInvokeSuccess predecessor -> invokedCall predecessor
            | _ -> directCall value

        let borrowsResult (_, _, relations, _, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> true
                | _ -> false)

        let ownsResult (_, _, relations, _, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | Owned { Root = ResultRoot; Path = [] } -> true
                | _ -> false)

        let eventPlace =
            function
            | NextChange place
            | Reset place
            | Rewind place
            | Release place -> place

        let invalidationLoanKind =
            function
            | NextChange _ -> InvalidationLoan
            | Reset _ -> ResetInvalidationLoan
            | Rewind _ -> RewindInvalidationLoan
            | Release _ -> ReleaseInvalidationLoan

        let retentionLoanKind =
            function
            | NextChange _ -> NextChangeRetentionLoan
            | Reset _ -> ResetRetentionLoan
            | Rewind _ -> RewindRetentionLoan
            | Release _ -> ReleaseRetentionLoan

        let eventAccessKind =
            function
            | NextChange _ -> WriteAccess
            | Reset _ -> ResetAccess
            | Rewind _ -> RewindAccess
            | Release _ -> ReleaseAccess

        let unsupportedBoundary (_, _, relations, _, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> false
                | InvalidatedBy(target, event) when target = eventPlace event -> false
                | SharedBorrow _
                | ExclusiveBorrow _
                | BackedBy _
                | InvalidatedBy _
                | RetainedUntil _
                | GenerationBound _ -> true
                | _ -> false)

        let rec values (value: MirValue) : MirValue list =
            value
            :: (match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _)
                | MirSumCase(_, _, arguments) -> arguments |> List.collect values
                | MirClosedThunk(_, captures, _, _, _) -> captures |> List.collect (snd >> values)
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> values nested
                | MirBinary(left, _, right) -> values left @ values right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> values)
                | MirFixedArrayValue items -> items |> List.collect values
                | MirFixedArrayRepeat(item, _) -> values item
                | _ -> [])

        let instructionValues =
            function
            | MirStoreLocal(_, value)
            | MirStoreField(_, _, value)
            | MirEvaluate value -> [ value ]
            | _ -> []

        let terminatorValues =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _))
            | Some(MirTryResult(value, _, _, _, _)) -> [ value ]
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values
            | Some(MirListReserve(receiver, additional, _, _))
            | Some(MirSystemListReserve(receiver, additional, _, _))
            | Some(MirSmallListAdd(receiver, additional, _, _)) -> [ receiver; additional ]
            | Some(MirSmallListSet(receiver, index, value, _, _)) -> [ receiver; index; value ]
            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ]
            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> [ operand ]
            | _ -> []

        let entries =
            [ for block in function'.Blocks do
                  for index, instruction in block.Instructions |> List.indexed do
                      yield
                          point block.Id index,
                          Some(point block.Id (index + 1)),
                          Some instruction,
                          instructionValues instruction

                  yield point block.Id block.Instructions.Length, None, None, terminatorValues block.Terminator ]

        let issues = ResizeArray<LoanIssue * ResizeArray<Place>>()
        let disjointLoans = ResizeArray<LoanId * LoanId>()
        let sharedStrongClaims = ResizeArray<SharedStrongClaim>()
        let sharedLoanBackings = ResizeArray<LoanId * BackingId>()
        let carrierGuardIds = HashSet<LoanId>()
        let unprovenIndexSources = ResizeArray<Place>()
        let loanKills = ResizeArray<LoanId * PointId>()
        let mutable nextLoan = 0
        let mutable problem = None

        let sharedClaimByLocal = Dictionary<LocalId, SharedClaimId * BackingId * PointId>()
        let mutable nextSharedClaim = 0
        let mutable nextSharedBacking = 0

        let addSharedClaim local backing createdAt =
            let claim = SharedClaimId.create nextSharedClaim
            nextSharedClaim <- nextSharedClaim + 1
            sharedClaimByLocal[local] <- claim, backing, createdAt

        let newSharedBacking () =
            let backing = BackingId.create nextSharedBacking
            nextSharedBacking <- nextSharedBacking + 1
            backing

        let isSharedType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirShared _ -> true
                | _ -> false)

        let entryPoint = point function'.Blocks.Head.Id 0

        for parameter in function'.Parameters do
            if isSharedType parameter.Type then
                addSharedClaim parameter.LocalId (newSharedBacking ()) entryPoint

        let retainedSource (value: MirValue) =
            match value.Kind with
            | MirUnary(MirSharedRetain, operand) -> place [] operand
            | MirInvokeSuccess predecessor ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) -> place [] operand
                    | _ -> None)
            | _ -> None

        for _, afterPoint, instruction, _ in entries do
            match instruction, afterPoint with
            | Some(MirStoreLocal(local, value)), Some createdAt when isSharedType value.Type ->
                match retainedSource value with
                | Some source when sharedClaimByLocal.ContainsKey source.Root ->
                    let _, backing, _ = sharedClaimByLocal[source.Root]
                    addSharedClaim local backing createdAt
                | _ -> addSharedClaim local (newSharedBacking ()) createdAt
            | _ -> ()

        let sharedReleasePoints = Dictionary<LocalId, PointId>()

        for pointId, _, _, roots in entries do
            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun released -> sharedReleasePoints[released.Root] <- pointId)
                | _ -> ()

        for KeyValue(local, (claim, backing, createdAt)) in sharedClaimByLocal do
            sharedStrongClaims.Add
                { Claim = claim
                  Backing = backing
                  Place = { Root = local; Projections = [] }
                  CreatedAt = createdAt
                  DischargedAt =
                    match sharedReleasePoints.TryGetValue local with
                    | true, point -> Some point
                    | _ -> None }

        let isCompilerKnownBorrow (value: MirValue) =
            match value.Kind with
            | MirUnary((MirPointerReinterpret | MirViewFromRaw | MirMutViewFromRaw | MirBoxGet | MirBoxGetMut | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanAsPointer | MirMutableSpanAsPointer | MirSpanUtf8View | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirSpanNext | MirMutableSpanNext),
                       _) -> true
            | MirBinary(_, operation, _) ->
                operation = MirSpanPrefix
                || operation = MirSpanFromRaw
                || operation = MirMutableSpanFromRaw
                || operation = MirPointerOffset
                || operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirFixedArrayIndex
                || operation = MirListGetChecked
            | _ -> false

        let rec nestedBorrowedCalls (value: MirValue) =
            match resolvedCall value with
            | Some call when borrowsResult call -> [ value ]
            | Some(_, _, _, _, arguments) -> arguments |> List.collect nestedBorrowedCalls
            | _ ->
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> nestedBorrowedCalls nested
                | MirProduct(_, fields) -> fields |> List.collect (snd >> nestedBorrowedCalls)
                | MirSumCase(_, _, values)
                | MirFixedArrayValue values -> values |> List.collect nestedBorrowedCalls
                | MirFixedArrayRepeat(value, _) -> nestedBorrowedCalls value
                | _ -> []

        let rec nestedPath borrowed (value: MirValue) =
            if value = borrowed then
                Some []
            else
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> nestedPath borrowed nested
                | MirProduct(_, fields) ->
                    fields
                    |> List.tryPick (fun (field, nested) ->
                        nestedPath borrowed nested
                        |> Option.map (fun path -> FieldProjection field :: path))
                | MirSumCase(typeId, caseId, values) ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                    |> Option.bind (fun case ->
                        List.zip case.Fields values
                        |> List.tryPick (fun (field, nested) ->
                            nestedPath borrowed nested
                            |> Option.map (fun path -> CaseFieldProjection(caseId, field.FieldId) :: path)))
                | MirFixedArrayValue values ->
                    values
                    |> List.indexed
                    |> List.tryPick (fun (index, nested) ->
                        nestedPath borrowed nested
                        |> Option.map (fun path -> IndexProjection index :: path))
                | _ -> None

        let startsWith (prefix: PlaceProjection list) (value: PlaceProjection list) =
            prefix.Length <= value.Length && List.take prefix.Length value = prefix

        let carries (carrier: Place) (stored: Place) =
            carrier.Root = stored.Root && startsWith stored.Projections carrier.Projections

        for pointId, afterPoint, instruction, _ in entries do
            match instruction with
            | Some(MirStoreLocal(local, value)) ->
                let loanValue = checkedPredecessorValue blocks value |> Option.defaultValue value

                match loanValue.Kind with
                | MirBinary(operand, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) ->
                    match index.Kind, place [] operand with
                    | MirUnsignedConstant _, _
                    | _, None -> ()
                    | _, Some source -> unprovenIndexSources.Add source
                | _ -> ()

                let compilerKnownLoan =
                    match loanValue.Kind with
                    | MirUnary((MirBoxGet | MirBoxGetMut as operation), operand) ->
                        Some(
                            operand,
                            [ if operation = MirBoxGet then
                                  SharedLoan
                              else
                                  ExclusiveLoan
                                  BackingLoan ],
                            []
                        )
                    | MirUnary(MirSharedGet, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirMutableSpanAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirSpanAsPointer, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirMutableSpanAsPointer, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirViewFromRaw, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirMutViewFromRaw, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirStringAsBytes, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirSpanUtf8View, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirFixedArrayAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirFixedArrayAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirSmallListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirSmallListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary((MirSpanIter | MirMutableSpanIter), operand) ->
                        Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirMutableSpanMut, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirSpanNext, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [ "Some" ])
                    | MirUnary(MirMutableSpanNext, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [ "Some" ])
                    | MirBinary(operand, MirSpanPrefix, _) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirBinary(operand, MirSpanFromRaw, _) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirBinary(operand, MirMutableSpanFromRaw, _) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirBinary(operand, MirPointerOffset, _) ->
                        let kind =
                            place [] operand
                            |> Option.exists (fun pointer ->
                                issues
                                |> Seq.exists (fun (issue, carriers) ->
                                    issue.Kind = ExclusiveLoan
                                    && carriers
                                       |> Seq.exists (fun carrier ->
                                           carries carrier pointer || carries pointer carrier)))
                            |> function
                                | true -> ExclusiveLoan
                                | false -> SharedLoan

                        Some(operand, [ kind; BackingLoan ], [])
                    | MirBinary(operand, operation, _) when
                        operation = MirSpanGetChecked
                        || operation = MirMutableSpanGetChecked
                        || operation = MirMutableSpanGetMutChecked
                        || operation = MirFixedArrayGetChecked
                        || operation = MirFixedArrayGetMutChecked
                        || operation = MirListGetChecked
                        ->
                        Some(
                            operand,
                            [ if
                                  operation = MirMutableSpanGetMutChecked
                                  || operation = MirFixedArrayGetMutChecked
                              then
                                  ExclusiveLoan
                              else
                                  SharedLoan
                              BackingLoan ],
                            [ "Some" ]
                        )
                    | MirBinary(operand, MirFixedArrayIndex, _) when
                        Map.tryFind loanValue.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirView _ -> true
                            | _ -> false)
                        ->
                        Some(operand, [ SharedLoan; BackingLoan ], [])
                    | _ -> None

                match compilerKnownLoan, afterPoint with
                | Some(operand, kinds, targetPath), Some issuePoint ->
                    let sourcePlace =
                        place [] operand
                        |> Option.map (fun source ->
                            match loanValue.Kind with
                            | MirBinary(_,
                                        (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                        { Kind = MirUnsignedConstant index }) when
                                index <= uint64 System.Int32.MaxValue
                                ->
                                { source with
                                    Projections = source.Projections @ [ IndexProjection(int index) ] }
                            | _ -> source)

                    match sourcePlace, appendPath loanValue.Type targetPath { Root = local; Projections = [] } with
                    | Some source, Some carrier ->
                        for kind in kinds do
                            let loan = LoanId.create nextLoan
                            nextLoan <- nextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = issuePoint },
                                ResizeArray [ carrier ]
                            )

                            match loanValue.Kind with
                            | MirUnary(MirSharedGet, _) when sharedClaimByLocal.ContainsKey source.Root ->
                                let _, backing, _ = sharedClaimByLocal[source.Root]
                                sharedLoanBackings.Add(loan, backing)
                            | _ -> ()

                            loanKills.Add(loan, pointId)
                    | _ -> problem <- Some "MIR061 invalid compiler-known view source"
                | _ -> ()

                match resolvedCall value with
                | Some(hasReceiver, resultType, relations, _, arguments) ->
                    let returnedExclusiveLoans = Dictionary<BoundaryPlace, LoanId>()

                    let add kind target sourceBoundary =
                        match
                            boundaryPlace hasReceiver arguments sourceBoundary,
                            appendPath resultType target.Path { Root = local; Projections = [] }
                        with
                        | Some source, Some carrier when afterPoint.IsSome ->
                            let loan = LoanId.create nextLoan
                            nextLoan <- nextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = afterPoint.Value },
                                ResizeArray [ carrier ]
                            )

                            if kind = ExclusiveLoan then
                                returnedExclusiveLoans[target] <- loan

                            loanKills.Add(loan, pointId)

                            if needsCarrierGuard local then
                                let guard = LoanId.create nextLoan
                                nextLoan <- nextLoan + 1
                                carrierGuardIds.Add guard |> ignore

                                issues.Add(
                                    { Loan = guard
                                      Origin = OriginId.create (LoanId.value guard)
                                      Place = carrier
                                      Kind = SharedLoan
                                      Point = afterPoint.Value },
                                    ResizeArray [ carrier ]
                                )

                                loanKills.Add(guard, pointId)
                        | _ -> problem <- Some "MIR061 invalid imported boundary place"

                    let boundaryRelations = RelationDescriptor.relations relations

                    for relation in boundaryRelations do
                        match relation with
                        | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add SharedLoan target)
                        | ExclusiveBorrow(({ Root = ResultRoot } as target), source) -> add ExclusiveLoan target source
                        | BackedBy(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add BackingLoan target)
                        | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) ->
                            add InvalidationLoan target source
                        | InvalidatedBy(({ Root = ResultRoot } as target), event) ->
                            add (invalidationLoanKind event) target (eventPlace event)
                        | RetainedUntil(({ Root = ResultRoot } as target), event) ->
                            add (retentionLoanKind event) target (eventPlace event)
                        | GenerationBound(({ Root = ResultRoot } as target), source) ->
                            add GenerationBoundLoan target source
                        | _ -> ()

                    for relation in boundaryRelations do
                        match relation with
                        | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                            match returnedExclusiveLoans.TryGetValue left, returnedExclusiveLoans.TryGetValue right with
                            | (true, leftLoan), (true, rightLoan) -> disjointLoans.Add(leftLoan, rightLoan)
                            | _ -> problem <- Some "MIR061 Disjoint targets must name authenticated exclusive results"
                        | _ -> ()
                | _ -> ()

                for borrowed in nestedBorrowedCalls value |> List.filter ((<>) value) do
                    match resolvedCall borrowed, nestedPath borrowed value, afterPoint with
                    | Some(hasReceiver, resultType, relations, _, arguments), Some path, Some issuePoint ->
                        let returnedExclusiveLoans = Dictionary<BoundaryPlace, LoanId>()

                        let add kind target sourceBoundary =
                            match
                                boundaryPlace hasReceiver arguments sourceBoundary,
                                appendPath resultType target.Path { Root = local; Projections = path }
                            with
                            | Some source, Some carrier ->
                                let loan = LoanId.create nextLoan
                                nextLoan <- nextLoan + 1

                                issues.Add(
                                    { Loan = loan
                                      Origin = OriginId.create (LoanId.value loan)
                                      Place = source
                                      Kind = kind
                                      Point = issuePoint },
                                    ResizeArray [ carrier ]
                                )

                                if kind = ExclusiveLoan then
                                    returnedExclusiveLoans[target] <- loan

                                loanKills.Add(loan, pointId)

                                if needsCarrierGuard local then
                                    let guard = LoanId.create nextLoan
                                    nextLoan <- nextLoan + 1
                                    carrierGuardIds.Add guard |> ignore

                                    issues.Add(
                                        { Loan = guard
                                          Origin = OriginId.create (LoanId.value guard)
                                          Place = carrier
                                          Kind = SharedLoan
                                          Point = issuePoint },
                                        ResizeArray [ carrier ]
                                    )

                                    loanKills.Add(guard, pointId)
                            | _ -> problem <- Some "MIR061 invalid imported boundary place"

                        for relation in RelationDescriptor.relations relations do
                            match relation with
                            | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                                sources |> List.iter (add SharedLoan target)
                            | ExclusiveBorrow(({ Root = ResultRoot } as target), source) ->
                                add ExclusiveLoan target source
                            | BackedBy(({ Root = ResultRoot } as target), sources) ->
                                sources |> List.iter (add BackingLoan target)
                            | _ -> ()

                        for relation in RelationDescriptor.relations relations do
                            match relation with
                            | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                                match
                                    returnedExclusiveLoans.TryGetValue left, returnedExclusiveLoans.TryGetValue right
                                with
                                | (true, leftLoan), (true, rightLoan) -> disjointLoans.Add(leftLoan, rightLoan)
                                | _ ->
                                    problem <- Some "MIR061 Disjoint targets must name authenticated exclusive results"
                            | _ -> ()
                    | _ -> ()
            | _ -> ()

        let rec valuePlaces (value: MirValue) =
            match place [] value with
            | Some place -> [ place ]
            | None ->
                match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _)
                | MirSumCase(_, _, arguments) -> arguments |> List.collect valuePlaces
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> valuePlaces nested
                | MirBinary(left, _, right) -> valuePlaces left @ valuePlaces right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> valuePlaces)
                | MirFixedArrayValue values -> values |> List.collect valuePlaces
                | MirFixedArrayRepeat(value, _) -> valuePlaces value
                | _ -> []

        let rec canCarryView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    definition.Kind = MirViewStruct
                    || (match definition.Kind with
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = MirOpaque representation } -> canCarryView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> canCarryView (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]

                    array.Length <> 0UL
                    && canCarryView (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let mutable changed = true
        let carrierGuards = ResizeArray<Place * PointId>()

        while changed do
            changed <- false

            for _, afterPoint, instruction, _ in entries do
                match instruction with
                | Some(MirStoreLocal(target, ({ Kind = MirProduct(_, fields) } as value))) when
                    Map.tryFind value.Type typeDefinitions
                    |> Option.exists (fun definition -> definition.Kind = MirViewStruct)
                    ->
                    for field, nested in fields do
                        match place [] nested with
                        | Some source ->
                            for _, carriers in issues do
                                for carrier in carriers |> Seq.toList do
                                    if
                                        carrier.Root = source.Root && startsWith source.Projections carrier.Projections
                                    then
                                        let rebased =
                                            { Root = target
                                              Projections =
                                                FieldProjection field
                                                :: List.skip source.Projections.Length carrier.Projections }

                                        if not (carriers.Contains rebased) then
                                            carriers.Add rebased
                                            changed <- true
                        | None -> ()
                | Some(MirStoreLocal(target, value)) when
                    tracksMutableCarrier target && canCarryView Set.empty value.Type
                    ->
                    match place [] value with
                    | Some source ->
                        for _, carriers in issues do
                            for carrier in carriers |> Seq.toList do
                                if
                                    carrier.Root = source.Root
                                    && (startsWith source.Projections carrier.Projections
                                        || startsWith carrier.Projections source.Projections)
                                then
                                    let rebased =
                                        { Root = target
                                          Projections =
                                            if startsWith source.Projections carrier.Projections then
                                                List.skip source.Projections.Length carrier.Projections
                                            else
                                                [] }

                                    if not (carriers.Contains rebased) then
                                        carriers.Add rebased
                                        changed <- true

                                        if needsCarrierGuard target then
                                            afterPoint |> Option.iter (fun point -> carrierGuards.Add(rebased, point))
                    | None -> ()
                | _ -> ()

        for carrier, issuePoint in carrierGuards |> Seq.distinct do
            let guard = LoanId.create nextLoan
            nextLoan <- nextLoan + 1
            carrierGuardIds.Add guard |> ignore

            issues.Add(
                { Loan = guard
                  Origin = OriginId.create (LoanId.value guard)
                  Place = carrier
                  Kind = SharedLoan
                  Point = issuePoint },
                ResizeArray [ carrier ]
            )

        let imported =
            issues
            |> Seq.filter (fun (issue, _) -> not (carrierGuardIds.Contains issue.Loan))
            |> Seq.toList

        let guards =
            issues
            |> Seq.filter (fun (issue, _) -> carrierGuardIds.Contains issue.Loan)
            |> Seq.toList

        let preserves upstream downstream =
            upstream = downstream || (upstream = ExclusiveLoan && downstream = SharedLoan)

        let rec originalSources visiting (current: LoanIssue) currentCarriers source =
            let upstream =
                imported
                |> List.filter (fun (issue, carriers) ->
                    if
                        not (Set.contains issue.Loan visiting)
                        && (carriers
                            |> Seq.exists (fun carrier -> carries source carrier || carries carrier source))
                    then
                        true
                    else
                        false)

            if upstream.IsEmpty then
                [ source ]
            else
                let siblingKinds =
                    imported
                    |> List.choose (fun (issue, carriers) ->
                        if
                            issue.Point = current.Point
                            && issue.Place = current.Place
                            && (carriers |> Seq.toList) = currentCarriers
                        then
                            Some issue.Kind
                        else
                            None)

                if
                    upstream
                    |> List.exists (fun (issue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)
                then
                    problem <- Some "MIR061 forwarded relation cannot weaken its source loan"

                let matching =
                    upstream |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)

                if matching.IsEmpty then
                    problem <- Some "MIR061 forwarded relation cannot weaken its source loan"
                    [ source ]
                else
                    let inherited =
                        matching
                        |> List.collect (fun (issue, carriers) ->
                            originalSources (Set.add issue.Loan visiting) issue (carriers |> Seq.toList) issue.Place)

                    let exact =
                        matching
                        |> List.exists (fun (_, carriers) -> carriers |> Seq.exists ((=) source))

                    (if exact then
                         if current.Kind = ExclusiveLoan then
                             [ source ]
                         else
                             inherited
                     else
                         source :: inherited)
                    |> List.distinct

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources = originalSources (Set.singleton issue.Loan) issue carriers issue.Place

            for index, source in sources |> List.indexed do
                let issue =
                    if index = 0 then
                        { issue with Place = source }
                    else
                        let loan = LoanId.create nextLoan
                        nextLoan <- nextLoan + 1

                        { issue with
                            Loan = loan
                            Origin = OriginId.create (LoanId.value loan)
                            Place = source }

                issues.Add(issue, ResizeArray carriers)

        for issue, carriers in guards do
            issues.Add(issue, ResizeArray carriers)

        let carriesImportedLoan value =
            let rec detachedScalar (value: MirValue) =
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> detachedScalar nested
                | MirUnary(MirViewRead, _) -> true
                | MirBinary _ when not (canCarryView Set.empty value.Type) -> true
                | _ -> false

            if detachedScalar value then
                false
            else
                let stored = valuePlaces value

                issues
                |> Seq.exists (fun (_, carriers) ->
                    carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))

        let callDropsProvenance ((hasReceiver, resultType, relations, _, arguments: MirValue list) as call) =
            let borrowedArguments = arguments |> List.filter carriesImportedLoan

            not borrowedArguments.IsEmpty
            && (not (ownsResult call)
                && not (borrowsResult call)
                && (canCarryView Set.empty resultType
                    || (borrowedArguments |> List.exists (fun argument -> argument.Type = resultType))
                    || (arguments
                        |> List.exists (fun argument ->
                            canCarryView Set.empty argument.Type
                            && (match argument.Kind with
                                | MirPass(_, Change, _, _, _) -> borrowedArguments |> List.contains argument |> not
                                | MirPass(_, Take, _, _, _) -> false
                                | _ -> false)))))

        for _, _, _, roots in entries do
            let calls = roots |> List.collect values |> List.choose directCall

            if List.exists unsupportedBoundary calls then
                problem <- Some "MIR061 boundary relation requires dedicated import"
            else
                match calls |> List.tryFind callDropsProvenance with
                | Some call ->
                    problem <-
                        Some
                            $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
                | None -> ()

        for block in function'.Blocks do
            match terminatorCall block.Terminator with
            | Some call when unsupportedBoundary call ->
                problem <- Some "MIR061 boundary relation requires dedicated import"
            | Some call when callDropsProvenance call ->
                problem <-
                    Some
                        $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
            | _ -> ()

        for pointId, _, instruction, roots in entries do
            let rec materializedBorrowedCalls (value: MirValue) =
                match resolvedCall value with
                | Some call when borrowsResult call -> [ value ]
                | Some(_, _, _, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                | _ ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _) -> materializedBorrowedCalls nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> materializedBorrowedCalls)
                    | MirFixedArrayValue values -> values |> List.collect materializedBorrowedCalls
                    | MirFixedArrayRepeat(value, _) -> materializedBorrowedCalls value
                    | MirSumCase(_, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                    | MirBinary(left, _, right) -> materializedBorrowedCalls left @ materializedBorrowedCalls right
                    | _ -> []

            let borrowedCalls = roots |> List.collect materializedBorrowedCalls

            let rec scalarProjectionOf borrowed (value: MirValue) =
                if value = borrowed then
                    not (canCarryView Set.empty value.Type)
                else
                    match value.Kind with
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _) ->
                        not (canCarryView Set.empty value.Type)
                        && (nested = borrowed || scalarProjectionOf borrowed nested)
                    | _ -> false

            let rec directlyCarries (borrowed: MirValue) (value: MirValue) =
                value = borrowed
                || (match value.Kind with
                    | MirPass(_, Look, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> directlyCarries borrowed nested
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> directlyCarries borrowed)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values -> values |> List.exists (directlyCarries borrowed)
                    | MirFixedArrayRepeat(value, _) -> directlyCarries borrowed value
                    | _ -> false)

            let returnedDirectly borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (match block.Terminator with
                        | Some(MirReturn value) -> directlyCarries borrowed value
                        | _ -> false))

            let argumentsConsumeByLook (borrowed: MirValue) (arguments: MirValue list) =
                let borrowedPlaces = valuePlaces borrowed

                let conflicts =
                    arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, (Change | Take), _, _, nested) ->
                            valuePlaces nested
                            |> List.exists (fun changed ->
                                borrowedPlaces |> List.exists (Relations.placeOverlaps changed))
                        | _ -> false)

                not conflicts
                && (arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, Look, _, _, nested) -> directlyCarries borrowed nested
                        | _ -> false))

            let consumedByLook (borrowed: MirValue) (value: MirValue) =
                resolvedCall value
                |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)

            let consumedByTerminatorLook borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (terminatorCall block.Terminator
                        |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)))

            let scalarBorrowedSource borrowed =
                resolvedCall borrowed
                |> Option.exists (fun (_, _, _, _, arguments) ->
                    arguments
                    |> List.exists (fun argument ->
                        not (canCarryView Set.empty argument.Type)
                        && (valuePlaces argument
                            |> List.exists (fun source ->
                                issues
                                |> Seq.exists (fun (_, carriers) ->
                                    carriers
                                    |> Seq.exists (fun carrier ->
                                        carrier.Root = source.Root
                                        && startsWith carrier.Projections source.Projections))))))

            let exactMaterialization =
                match instruction, borrowedCalls with
                | Some(MirStoreLocal(local, value)), [ borrowed ] ->
                    consumedByLook borrowed value
                    || directlyCarries borrowed value
                    || scalarProjectionOf borrowed value
                | None, [ borrowed ] when returnedDirectly borrowed && not (scalarBorrowedSource borrowed) -> true
                | None, _ when borrowedCalls |> List.forall consumedByTerminatorLook -> true
                | _, [ borrowed ] when roots |> List.forall (scalarProjectionOf borrowed) -> true
                | _ when
                    borrowedCalls
                    |> List.forall (fun borrowed -> roots |> List.exists (consumedByLook borrowed))
                    ->
                    true
                | _ -> false

            if not borrowedCalls.IsEmpty && not exactMaterialization then
                problem <-
                    Some
                        $"MIR061 borrowed result requires direct immutable storage in function #{FunctionId.value function'.FunctionId} at point {PointId.value pointId}"

            match instruction with
            | Some(MirStoreField(_, _, value)) when canCarryView Set.empty value.Type ->
                let stored = valuePlaces value

                if
                    issues
                    |> Seq.exists (fun (_, carriers) ->
                        carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))
                then
                    problem <- Some "MIR061 borrowed result cannot escape into field storage"
            | _ -> ()

        let functionBoundaryPlace boundary =
            let index =
                match boundary.Root with
                | ReceiverRoot when function'.HasReceiver -> Some 0
                | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                | _ -> None

            index
            |> Option.bind (fun index -> List.tryItem index function'.Parameters)
            |> Option.bind (fun parameter ->
                appendPath
                    parameter.Type
                    boundary.Path
                    { Root = parameter.LocalId
                      Projections = [] })

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let caseDefinitions =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let projectionNames =
            fun projections ->
                projections
                |> List.fold
                    (fun path projection ->
                        path
                        |> Option.bind (fun values ->
                            match projection with
                            | FieldProjection field ->
                                Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                            | CaseFieldProjection(case, field) ->
                                Option.map2
                                    (fun caseName fieldName -> values @ [ caseName; fieldName ])
                                    (Map.tryFind case caseDefinitions |> Option.map _.Name)
                                    (Map.tryFind field fieldNames)
                            | IndexProjection _
                            | RangeProjection _ -> None))
                    (Some [])

        let mutable callerOrigins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                let root =
                    if function'.HasReceiver && index = 0 then
                        ReceiverRoot
                    else
                        ParameterRoot(index - if function'.HasReceiver then 1 else 0)

                parameter.LocalId, { Root = root; Path = [] })
            |> Map.ofList

        let callerBoundary (source: Place) =
            Map.tryFind source.Root callerOrigins
            |> Option.bind (fun boundary ->
                projectionNames source.Projections
                |> Option.map (fun path ->
                    { boundary with
                        Path = boundary.Path @ path }))

        let mutable callerOriginsChanged = true

        while callerOriginsChanged do
            callerOriginsChanged <- false

            for _, _, instruction, _ in entries do
                match instruction with
                | Some(MirStoreLocal(local, value)) when
                    not (mutableLocals.Contains local) && not (Map.containsKey local callerOrigins)
                    ->
                    match place [] value |> Option.bind callerBoundary with
                    | Some boundary ->
                        callerOrigins <- Map.add local boundary callerOrigins
                        callerOriginsChanged <- true
                    | None -> ()
                | _ -> ()

        let rebaseEvent event boundary =
            match event with
            | NextChange _ -> NextChange boundary
            | Reset _ -> Reset boundary
            | Rewind _ -> Rewind boundary
            | Release _ -> Release boundary

        let exportsEvent boundary event =
            let expected = rebaseEvent event boundary

            RelationDescriptor.relations function'.Relations
            |> List.contains (InvalidatedBy(boundary, expected))

        let authenticateCallEvents (hasReceiver, _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace hasReceiver arguments target
                    |> Option.bind callerBoundary
                    |> Option.iter (fun boundary ->
                        if not (exportsEvent boundary event) then
                            problem <- Some "MIR064 boundary event effect was not exported")
                | _ -> ())

        for pointId, _, instruction, roots in entries do
            roots
            |> List.collect values
            |> List.iter (fun value -> directCall value |> Option.iter authenticateCallEvents)

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.bind (fun block -> terminatorCall block.Terminator)
                |> Option.iter authenticateCallEvents

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if canCarryView Set.empty function'.ResultType && not returned.IsEmpty then
            match
                infer
                    builtins
                    typeDefinitions
                    fixedArrays
                    mutableLocals
                    (fun value ->
                        resolvedCall value
                        |> Option.map (fun (hasReceiver, resultType, relations, _, arguments) ->
                            hasReceiver, resultType, relations, arguments))
                    false
                    function'
            with
            | None ->
                problem <-
                    Some
                        $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inference failed"
            | Some inferred ->
                let declared = RelationDescriptor.relations function'.Relations

                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let preciseSource boundary =
                    let index =
                        match boundary.Root with
                        | ReceiverRoot when function'.HasReceiver -> Some 0
                        | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                        | _ -> None

                    index
                    |> Option.bind (fun index -> List.tryItem index function'.Parameters)
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirViewStruct
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)

                let authenticatesSource candidate source =
                    candidate = source || (not (preciseSource candidate) && covers candidate source)

                let authenticated =
                    inferred
                    |> List.forall (fun relation ->
                        match relation with
                        | Owned _ -> true
                        | _ ->
                            declared
                            |> List.exists (function
                                | SharedBorrow(target, declared) ->
                                    match relation with
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | ExclusiveBorrow(target, declared) ->
                                    match relation with
                                    | ExclusiveBorrow(inferredTarget, inferredSource) ->
                                        covers target inferredTarget && authenticatesSource declared inferredSource
                                    | _ -> false
                                | BackedBy(target, declared) ->
                                    match relation with
                                    | BackedBy(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | _ -> false))

                if not declared.IsEmpty && not authenticated then
                    let weakensSource =
                        inferred
                        |> List.exists (function
                            | SharedBorrow(_, sources)
                            | BackedBy(_, sources) ->
                                declared
                                |> List.exists (function
                                    | SharedBorrow(_, candidates)
                                    | BackedBy(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | ExclusiveBorrow(_, source) ->
                                declared
                                |> List.exists (function
                                    | ExclusiveBorrow(_, candidate) ->
                                        preciseSource candidate && candidate <> source && covers candidate source
                                    | _ -> false)
                            | _ -> false)

                    problem <-
                        Some(
                            if weakensSource then
                                "MIR061 forwarded relation cannot weaken its source loan"
                            else
                                $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inferred={inferred}; declared={declared}"
                        )

        let incompleteExclusiveSummary =
            let relations = RelationDescriptor.relations function'.Relations

            let exclusive =
                relations
                |> List.choose (function
                    | ExclusiveBorrow(target, source) -> Some(target, source)
                    | _ -> None)

            let boundaryOverlaps left right =
                left.Root = right.Root
                && (let shared = min left.Path.Length right.Path.Length
                    List.take shared left.Path = List.take shared right.Path)

            let declaredDisjoint left right =
                relations
                |> List.exists (function
                    | Disjoint(first, second) -> (first = left && second = right) || (first = right && second = left)
                    | _ -> false)

            exclusive
            |> List.indexed
            |> List.exists (fun (index, (leftTarget, leftSource)) ->
                exclusive
                |> List.skip (index + 1)
                |> List.exists (fun (rightTarget, rightSource) ->
                    boundaryOverlaps leftSource rightSource
                    && not (declaredDisjoint leftTarget rightTarget)))

        if problem.IsNone && incompleteExclusiveSummary then
            problem <- Some "MIR062 overlapping exclusive results lack Disjoint"

        let rec returnedPlaces path (value: MirValue) =
            match path, value.Kind with
            | [], _ -> valuePlaces value
            | _, MirLoadLocal local -> appendPath value.Type path { Root = local; Projections = [] } |> Option.toList
            | name :: rest, MirProduct(_, fields) ->
                fields
                |> List.tryPick (fun (field, nested) ->
                    if Map.tryFind field fieldNames = Some name then
                        Some(returnedPlaces rest nested)
                    else
                        None)
                |> Option.defaultValue []
            | caseName :: rest, MirSumCase(_, caseId, values) ->
                match Map.tryFind caseId caseDefinitions with
                | Some case when case.Name = caseName && case.Fields.Length = 1 ->
                    let rest =
                        match rest with
                        | fieldName :: fieldRest when fieldName = case.Fields.Head.Name -> fieldRest
                        | _ -> rest

                    values
                    |> List.tryHead
                    |> Option.map (returnedPlaces rest)
                    |> Option.defaultValue []
                | Some case when case.Name = caseName ->
                    match rest with
                    | fieldName :: fieldRest ->
                        List.zip case.Fields values
                        |> List.tryPick (fun (field, nested) ->
                            if field.Name = fieldName then
                                Some(returnedPlaces fieldRest nested)
                            else
                                None)
                        |> Option.defaultValue []
                    | [] -> valuePlaces value
                | _ -> []
            | _ ->
                place [] value
                |> Option.bind (appendPath value.Type path)
                |> Option.map List.singleton
                |> Option.defaultValue []

        let authenticatesReturnedLoan returnedValue carrier (issue: LoanIssue) =

            let sourceCovered boundary =
                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let precise =
                    let index =
                        match boundary.Root with
                        | ReceiverRoot when function'.HasReceiver -> Some 0
                        | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                        | _ -> None

                    index
                    |> Option.bind (fun index -> List.tryItem index function'.Parameters)
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirViewStruct
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)

                match callerBoundary issue.Place with
                | Some actual -> boundary = actual || (not precise && covers boundary actual)
                | None ->
                    functionBoundaryPlace boundary
                    |> Option.exists (fun declared ->
                        declared = issue.Place
                        || (not precise
                            && declared.Root = issue.Place.Root
                            && declared.Projections.Length <= issue.Place.Projections.Length
                            && List.take declared.Projections.Length issue.Place.Projections = declared.Projections))

            let targetCovered target =
                returnedPlaces target.Path returnedValue |> List.exists (carries carrier)
                || (target.Path.IsEmpty
                    && (resolvedCall returnedValue |> Option.exists borrowsResult)
                    && (valuePlaces returnedValue |> List.exists (carries carrier)))

            RelationDescriptor.relations function'.Relations
            |> List.exists (function
                | SharedBorrow(({ Root = ResultRoot } as target), sources) when
                    issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan
                    ->
                    targetCovered target && List.exists sourceCovered sources
                | BackedBy(({ Root = ResultRoot } as target), sources) when issue.Kind = BackingLoan ->
                    targetCovered target && List.exists sourceCovered sources
                | ExclusiveBorrow(({ Root = ResultRoot } as target), source) when issue.Kind = ExclusiveLoan ->
                    targetCovered target && sourceCovered source
                | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) when issue.Kind = InvalidationLoan ->
                    targetCovered target && sourceCovered source
                | InvalidatedBy(({ Root = ResultRoot } as target), event) when issue.Kind = invalidationLoanKind event ->
                    targetCovered target && sourceCovered (eventPlace event)
                | RetainedUntil(({ Root = ResultRoot } as target), event) when issue.Kind = retentionLoanKind event ->
                    targetCovered target && sourceCovered (eventPlace event)
                | GenerationBound(({ Root = ResultRoot } as target), source) when issue.Kind = GenerationBoundLoan ->
                    targetCovered target && sourceCovered source
                | _ -> false)

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirReturn value) ->
                let returned = valuePlaces value

                let exclusiveLoans target =
                    let targetPlaces = returnedPlaces target.Path value

                    [ for issue, carriers in issues do
                          if issue.Kind = ExclusiveLoan then
                              for carrier in carriers do
                                  if
                                      targetPlaces |> List.exists (carries carrier)
                                      && authenticatesReturnedLoan value carrier issue
                                  then
                                      yield issue.Loan, issue.Place ]
                    |> List.distinct

                let disjointAuthenticated left right =
                    exclusiveLoans left
                    |> List.exists (fun (leftLoan, leftPlace) ->
                        exclusiveLoans right
                        |> List.exists (fun (rightLoan, rightPlace) ->
                            leftLoan <> rightLoan
                            && (not (Relations.placeOverlaps leftPlace rightPlace)
                                || (disjointLoans
                                    |> Seq.exists (fun (first, second) ->
                                        (first = leftLoan && second = rightLoan)
                                        || (first = rightLoan && second = leftLoan))))))

                let forgedDisjoint =
                    RelationDescriptor.relations function'.Relations
                    |> List.exists (function
                        | Disjoint(({ Root = ResultRoot } as left), ({ Root = ResultRoot } as right)) ->
                            not (disjointAuthenticated left right)
                        | _ -> false)

                let unauthenticated =
                    issues
                    |> Seq.tryPick (fun (issue, carriers) ->
                        carriers
                        |> Seq.tryFind (fun carrier ->
                            returned |> List.exists (carries carrier)
                            && not (authenticatesReturnedLoan value carrier issue))
                        |> Option.map (fun carrier -> issue, carrier))

                match forgedDisjoint, unauthenticated with
                | true, _ -> problem <- Some "MIR061 declared Disjoint is not produced by distinct exclusive loans"
                | false, Some(issue, carrier) ->
                    problem <-
                        Some
                            $"MIR061 borrowed result cannot escape without an authenticated relation in function#{FunctionId.value function'.FunctionId}: {issue.Kind} {issue.Place} via {carrier}; declared={RelationDescriptor.relations function'.Relations}"
                | false, None -> ()
            | Some(MirFail value) when carriesImportedLoan value ->
                problem <- Some "MIR061 borrowed failure cannot escape without an authenticated relation"
            | _ -> ()

        let loanUses =
            [ for issue, carriers in issues do
                  for pointId, _, _, roots in entries do
                      let used = roots |> List.collect valuePlaces

                      if
                          carriers
                          |> Seq.exists (fun carrier -> used |> List.exists (Relations.placeOverlaps carrier))
                      then
                          yield issue.Loan, pointId ]

        let accesses = ResizeArray<Access>()
        let crossingDemands = ResizeArray<CrossingDemand>()
        let suspensionDemands = ResizeArray<SuspensionDemand>()

        let rec noSuspendType visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions, Map.tryFind typeId fixedArrays with
                | Some { NoSuspendRoot = true }, _ -> true
                | _, Some array -> noSuspendType (Set.add typeId visiting) array.ElementTypeId
                | _ -> false

        let retainedBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirView _
                | MirMutView _
                | MirSpan _
                | MirMutableSpan _ -> true
                | _ -> false)

        let addArgumentAccesses pointId call (arguments: MirValue list) =
            let stableReceiver =
                call
                |> Option.exists (fun (hasReceiver, _, relations, _, _) ->
                    if not hasReceiver then
                        false
                    else
                        let relations = RelationDescriptor.relations relations

                        (relations
                         |> List.exists (function
                             | SharedBorrow({ Root = ResultRoot }, sources) ->
                                 sources
                                 |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                             | _ -> false))
                        && (relations
                            |> List.exists (function
                                | BackedBy({ Root = ResultRoot }, sources) ->
                                    sources
                                    |> List.exists (fun source ->
                                        source.Root = ReceiverRoot && not source.Path.IsEmpty)
                                | _ -> false))
                        && (relations
                            |> List.exists (function
                                | InvalidatedBy({ Root = ResultRoot }, NextChange { Root = ReceiverRoot }) -> true
                                | _ -> false)
                            |> not))

            match
                call
                |> Option.bind (fun (hasReceiver, _, _, summary, _) ->
                    summary |> Option.map (fun value -> hasReceiver, value))
            with
            | Some(hasReceiver, summary) ->
                for access in AccessSummary.accesses summary do
                    match boundaryPlace hasReceiver arguments access.Target with
                    | Some place ->
                        let kind =
                            match access.AccessKind with
                            | AccessLook
                            | AccessRetain -> ReadAccess
                            | AccessChange -> WriteAccess
                            | AccessTake -> MoveAccess
                            | AccessInvalidate -> InvalidateAccess

                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = kind }
                    | None -> ()
            | None ->
                for argument in arguments do
                    match argument.Kind with
                    | MirPass(0, Change, _, _, _) when stableReceiver -> ()
                    | MirPass(_, Change, _, _, passed) ->
                        place [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = WriteAccess })
                    | MirPass(_, Take, _, _, passed) ->
                        place [] passed
                        |> Option.iter (fun place ->
                            accesses.Add
                                { Point = pointId
                                  Place = place
                                  Kind = MoveAccess })
                    | _ -> ()

        let addBoundaryEventAccesses pointId (hasReceiver, _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace hasReceiver arguments target
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = eventAccessKind event })
                | _ -> ())

        let addBoundaryCrossingDemands pointId (hasReceiver, _, relations, _, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | CrossingRequirement(target, fact) ->
                    boundaryPlace hasReceiver arguments target
                    |> Option.iter (fun place ->
                        crossingDemands.Add
                            { Point = pointId
                              Place = place
                              Fact = fact })
                | _ -> ())

        let addThreadCaptureDemands pointId factForMode (captures: (FieldId * MirValue) list) =
            captures
            |> List.iter (fun (_, (capture: MirValue)) ->
                match capture.Kind with
                | MirPass(_, mode, _, _, passed) ->
                    factForMode mode
                    |> Option.iter (fun fact ->
                        place [] passed
                        |> Option.iter (fun place ->
                            crossingDemands.Add
                                { Point = pointId
                                  Place = place
                                  Fact = fact }))
                | _ -> ())

        for pointId, _, instruction, roots in entries do
            match instruction with
            | Some(MirSuspendPoint(_, _, liveLocals, pendingLiveLocals, _, _)) ->
                (liveLocals @ pendingLiveLocals)
                |> List.distinct
                |> List.iter (fun local ->
                    Map.tryFind local localTypes
                    |> Option.iter (fun typeId ->
                        let place = { Root = local; Projections = [] }

                        if noSuspendType Set.empty typeId then
                            suspensionDemands.Add
                                { Point = pointId
                                  Place = place
                                  Requirement = NoSuspendRequirement }

                        if retainedBackingType typeId then
                            suspensionDemands.Add
                                { Point = pointId
                                  Place = place
                                  Requirement = RetainedSharedBackingRequirement }

                        let contextFacts =
                            crossingFactsForType builtins typeDefinitions fixedArrays Set.empty typeId

                        if contextFacts.Contains NoSendRequired then
                            suspensionDemands.Add
                                { Point = pointId
                                  Place = place
                                  Requirement = ContextRequirement NoSendRequired }))
            | _ -> ()

            let readPlaces =
                roots
                |> List.collect (fun value ->
                    match value.Kind with
                    | MirBinary(operand,
                                (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex),
                                { Kind = MirUnsignedConstant index }) when index <= uint64 System.Int32.MaxValue ->
                        place [] operand
                        |> Option.map (fun source ->
                            [ { source with
                                  Projections = source.Projections @ [ IndexProjection(int index) ] } ])
                        |> Option.defaultValue []
                    | _ ->
                        match directCall value with
                        | Some(_, _, _, Some _, _) -> []
                        | _ -> valuePlaces value)

            for place in readPlaces do
                accesses.Add
                    { Point = pointId
                      Place = place
                      Kind = ReadAccess }

            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = MoveAccess })
                | MirUnary(MirBoxGetMut, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirMutableSpanGetMutChecked, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListAsMutableSpan, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirMutableSpanNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirListAddReserved, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListRemove, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListDrain, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirSmallListClear, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirThreadSpawn _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    addThreadCaptureDemands pointId (fun _ -> Some SendRequired) captures
                | MirBinary(_, MirThreadScopeSpawn _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                    addThreadCaptureDemands
                        pointId
                        (function
                        | Take -> Some SendRequired
                        | Look -> Some ShareRequired
                        | Change -> None)
                        captures
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _) ->
                    let call = directCall value
                    addArgumentAccesses pointId call arguments

                    call
                    |> Option.iter (fun call ->
                        addBoundaryEventAccesses pointId call
                        addBoundaryCrossingDemands pointId call)
                | _ -> ()

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.iter (fun block ->
                    let call = terminatorCall block.Terminator

                    call
                    |> Option.iter (fun call ->
                        addBoundaryEventAccesses pointId call
                        addBoundaryCrossingDemands pointId call)

                    match block.Terminator with
                    | Some(MirInvoke(_, arguments, _, _))
                    | Some(MirInvokeNoPanic(_, arguments, _))
                    | Some(MirInvokePanic(_, arguments, _, _))
                    | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _)) ->
                        addArgumentAccesses pointId call arguments
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, interfaceArguments)) ->
                        addArgumentAccesses pointId call arguments
                    | Some(MirSmallListAdd(receiver, _, _, _)) ->
                        place [] receiver
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = source
                                  Kind = WriteAccess })
                    | Some(MirSmallListSet(receiver, _, _, _, _)) ->
                        place [] receiver
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = source
                                  Kind = WriteAccess })
                    | _ -> ())

            match instruction with
            | Some(MirStoreField(local, path, _)) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = local
                          Projections = path |> List.map (snd >> FieldProjection) }
                      Kind = WriteAccess }
            | Some(MirStoreLocal(local, _)) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = WriteAccess }
            | _ -> ()

        let conflicts = ResizeArray<BorrowConflict>()

        let rec typeAtPlace typeId projections =
            match projections with
            | [] -> Some typeId
            | FieldProjection field :: rest ->
                Map.tryFind typeId typeDefinitions
                |> Option.bind (fun definition ->
                    definition.Fields
                    |> List.tryFind (_.FieldId >> (=) field)
                    |> Option.bind (fun field -> typeAtPlace field.Type rest))
            | CaseFieldProjection(caseId, fieldId) :: rest ->
                Map.tryFind typeId typeDefinitions
                |> Option.bind (fun definition ->
                    definition.Cases
                    |> List.tryFind (_.CaseId >> (=) caseId)
                    |> Option.bind (fun case ->
                        case.Fields
                        |> List.tryFind (_.FieldId >> (=) fieldId)
                        |> Option.bind (fun field -> typeAtPlace field.Type rest)))
            | (IndexProjection _ | RangeProjection _) :: rest ->
                Map.tryFind typeId fixedArrays
                |> Option.bind (fun array -> typeAtPlace array.ElementTypeId rest)

        let crossingFacts = crossingFactsForType builtins typeDefinitions fixedArrays

        let crossingEvidence =
            crossingDemands
            |> Seq.choose (fun demand ->
                Map.tryFind demand.Place.Root localTypes
                |> Option.bind (fun root -> typeAtPlace root demand.Place.Projections)
                |> Option.map (fun typeId ->
                    crossingFacts Set.empty typeId
                    |> Set.toList
                    |> List.map (fun fact -> { Place = demand.Place; Fact = fact })))
            |> Seq.collect id
            |> Seq.distinct
            |> Seq.toList

        if
            problem.IsNone
            && (issues.Count > 0 || crossingDemands.Count > 0 || suspensionDemands.Count > 0)
        then
            let solution =
                Relations.solve
                    { Points = pointIds.Values |> Seq.toList
                      Edges = edges
                      Loans = issues |> Seq.map fst |> Seq.toList
                      LoanUses = loanUses
                      LoanKills = loanKills |> Seq.toList
                      ChangeReservations = []
                      Accesses = accesses |> Seq.toList
                      DisjointPlaces = []
                      DisjointLoans = disjointLoans |> Seq.distinct |> Seq.toList
                      SharedStrongClaims = sharedStrongClaims |> Seq.toList
                      SharedLoanBackings = sharedLoanBackings |> Seq.distinct |> Seq.toList
                      LoanCarriers =
                        issues
                        |> Seq.collect (fun (issue, carriers) ->
                            carriers |> Seq.map (fun carrier -> issue.Loan, carrier))
                        |> Seq.distinct
                        |> Seq.toList
                      CrossingEvidence = crossingEvidence
                      CrossingDemands = crossingDemands |> Seq.toList
                      SuspensionResumePolicy = SameExecutionContextSameNativeThread
                      SuspensionDemands = suspensionDemands |> Seq.toList
                      Backings = []
                      PlaceBackings = []
                      Invalidations = []
                      RegionChildren = []
                      Marks = []
                      BackingsAfterMarks = []
                      Rewinds = [] }

            if not solution.Errors.IsEmpty then
                let missingIndexProof =
                    unprovenIndexSources |> Seq.countBy id |> Seq.exists (snd >> (<) 1)

                problem <-
                    Some(
                        if
                            solution.Errors
                            |> List.exists (function
                                | NoSuspendAcrossSuspension _
                                | MissingRetainedSuspensionBacking _ -> true
                                | _ -> false)
                        then
                            let demand =
                                solution.Errors
                                |> List.pick (function
                                    | NoSuspendAcrossSuspension(_, place)
                                    | MissingRetainedSuspensionBacking(_, place) -> Some place
                                    | _ -> None)

                            $"MIR052 local #{LocalId.value demand.Root} cannot cross suspension without an await-valid backing"
                        elif
                            solution.Errors
                            |> List.exists (function
                                | UnsatisfiedCrossingDemand _
                                | ContradictoryCrossingEvidence _
                                | InvalidCrossingPoint _ -> true
                                | _ -> false)
                        then
                            "MIR080 crossing requirement is not proven"
                        elif missingIndexProof then
                            "MIR061 cannot prove dynamic fixed-array indices are disjoint; missing: distinct bounded indices"
                        else
                            "MIR061 conflicting imported boundary relation"
                    )

                let location point =
                    pointIds |> Seq.find (fun pair -> pair.Value = point) |> (fun pair -> pair.Key)

                let addConflict error point loan lastUse =
                    issues
                    |> Seq.tryFind (fun (issue, _) -> issue.Loan = loan)
                    |> Option.iter (fun (issue, carriers) ->
                        let item = carriers |> Seq.tryHead |> Option.defaultValue issue.Place

                        let backings =
                            issues
                            |> Seq.choose (fun (candidate, candidateCarriers) ->
                                if
                                    candidate.Kind = BackingLoan
                                    && candidate.Point = issue.Point
                                    && candidateCarriers.Contains item
                                then
                                    let place = candidate.Place

                                    Some(
                                        place,
                                        (function'.Parameters
                                         |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root))
                                    )
                                else
                                    None)
                            |> Seq.distinct
                            |> Seq.toList

                        conflicts.Add
                            { FunctionId = function'.FunctionId
                              Error = error
                              Source = issue.Place
                              SourceParameterIndex =
                                function'.Parameters
                                |> List.tryFindIndex (fun parameter -> parameter.LocalId = issue.Place.Root)
                              Backings = backings
                              Item = item
                              LoanKind = issue.Kind
                              IssuedAt = issue.Point
                              IssuedLocation = location issue.Point
                              WitnessUse = lastUse
                              WitnessUseLocation = lastUse |> Option.map location
                              ConflictAt = point
                              ConflictLocation = location point })

                for error, loan, lastUse in solution.ConflictWitnesses do
                    match error with
                    | ConflictingLoans(point, left, right) ->
                        if loan = left || loan = right then
                            addConflict error point loan lastUse
                    | ConflictingAccess(point, candidate, _)
                    | InvalidatedLiveBacking(point, candidate, _) when candidate = loan ->
                        addConflict error point loan lastUse
                    | _ -> ()

        problem, (conflicts |> Seq.toList)

    let private selectInterfaceMethod
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        target
        =
        match Map.tryFind target interfaceMethods with
        | Some selected -> Some(selected, [])
        | None ->
            Map.tryFind target functionApplications
            |> Option.bind (fun application ->
                Map.tryFind application.TemplateFunctionId interfaceMethods
                |> Option.bind (fun ((_, _, method') as selected) ->
                    if method'.Parameters.Length = application.Arguments.Length then
                        Some(selected, application.Arguments)
                    else
                        None))

    let private interfaceCallSubstitution
        (substituteType: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (interface': MirInterface)
        (method': MirInterfaceMethod)
        methodArguments
        interfaceArguments
        subject
        argumentTypes
        =
        if
            method'.Parameters.Length <> List.length methodArguments
            || interface'.Parameters.Length <> List.length interfaceArguments
            || method'.ParameterTypes.Length <> List.length argumentTypes
        then
            None
        else
            let substitution =
                (List.zip method'.Parameters methodArguments
                 |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                @ (List.zip interface'.Parameters interfaceArguments
                   |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                |> Map.ofList
                |> Map.add interface'.SelfTypeId subject

            let expectedTypes = method'.ParameterTypes |> List.map (substituteType substitution)

            if expectedTypes = argumentTypes then
                Some substitution
            else
                None

    let private verifyValue
        (builtins: BuiltinTypes)
        (validTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (typeApplications: Map<TypeId, MirTypeApplication>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fields: Map<FieldId, TypeId * TypeId>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (callableSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>)
        (concurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (functionRoles: Map<FunctionId, ParameterRole list>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (functionApplications: Map<FunctionId, MirFunctionApplication>)
        (opaqueTypes: Map<TypeId, TypeId>)
        (opaqueInterfaces: Map<TypeId, InterfaceId>)
        (substituteType: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (cleanupSafe: FunctionId -> bool)
        (intrinsicCleanupSafe: TypeId -> MirUnaryOperator -> bool)
        (drainSafe: FunctionId -> bool)
        (callableTargetSafe: CallableContract -> FunctionId -> bool)
        (mustDrop: TypeId -> bool)
        (ownsStorage: TypeId -> bool)
        (requireClosureCleanup: bool)
        (locals: Map<LocalId, TypeId>)
        (mutableLocals: Set<LocalId>)
        (assigned: Set<LocalId>)
        (caseFacts: Set<MirValue * CaseId>)
        (invokeValues: Map<BlockId, TypeId * TypeId * BlockId * BlockId>)
        (dominates: BlockId -> BlockId -> bool)
        (currentBlock: BlockId)
        (value: MirValue)
        =
        let isInteger typeId =
            typeId = builtins.I32
            || typeId = builtins.I64
            || typeId = builtins.U8
            || typeId = builtins.U16
            || typeId = builtins.U32
            || typeId = builtins.USize

        let sendable typeId =
            crossingFactsForType builtins typeDefinitions fixedArrays Set.empty typeId
            |> Set.contains SendRequired

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
                | Some array, _ -> array.Length = 0UL || isCopy (Set.add typeId visiting) array.ElementTypeId
                | None, Some definition ->
                    match definition.Kind with
                    | MirBox _
                    | MirList _
                    | MirErasedInterface _ -> false
                    | MirSmallList _ -> false
                    | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | _ ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)
                | _ -> false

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

        let rec verify (value: MirValue) =
            let rec place (candidate: MirValue) =
                match candidate.Kind with
                | MirLoadLocal _ -> true
                | MirField(receiver, _) -> place receiver
                | _ -> false

            let rec mutablePlace (candidate: MirValue) =
                match candidate.Kind with
                | MirLoadLocal local -> mutableLocals.Contains local
                | MirField(receiver, _) -> mutablePlace receiver
                | _ -> false

            let mutablePlaceOrScopedCallable candidate =
                mutablePlace candidate
                || (match candidate.Kind, Map.tryFind candidate.Type typeDefinitions with
                    | (MirClosedThunk _ | MirFunctionAddress _), Some { Kind = MirCallable contract } -> contract.Scoped
                    | _ -> false)

            let callableInvocationSatisfies required actual =
                match required, actual with
                | Look, Look
                | Change, (Look | Change)
                | Take, _ -> true
                | _ -> false

            let callableTypeSatisfies requiredType actualType =
                match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
                | Some { Kind = MirCallable required }, Some { Kind = MirCallable actual } ->
                    required.UnsafeCallerObligation = actual.UnsafeCallerObligation
                    && (required.Scoped || not actual.Scoped)
                    && (not required.Escaping || actual.Escaping)
                    && (not required.NoAlloc || actual.NoAlloc)
                    && (not required.NonBlocking || actual.NonBlocking)
                    && (not required.NoPanic || actual.NoPanic)
                    && (not required.NoTrap || actual.NoTrap)
                    && callableInvocationSatisfies required.Invocation actual.Invocation
                    && required.ParameterModes = actual.ParameterModes
                    && required.ParameterTypes = actual.ParameterTypes
                    && required.ResultType = actual.ResultType
                    && required.FailureType = actual.FailureType
                    && (required.Execution = Selectable || required.Execution = actual.Execution)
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
                match candidate.Kind with
                | MirField({ Kind = MirLoadLocal _; Type = owner }, field) ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun owned -> owned.FieldId = field)
                        |> Option.exists (fun owned ->
                            definition.Fields
                            |> List.filter (fun candidate -> candidate.FieldId <> field)
                            |> List.forall (fun candidate -> isCopy Set.empty candidate.Type)))
                | MirCasePayload({ Kind = MirLoadLocal _; Type = owner }, caseId, field) ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId)
                        |> Option.exists (fun case ->
                            (case.Fields |> List.exists (fun candidate -> candidate.FieldId = field))
                            && (case.Fields
                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))))
                | _ -> false

            if not (validTypes.Contains value.Type) then
                Error "MIR001 invalid value type"
            else
                match value.Kind with
                | MirInt32Constant _ when value.Type = builtins.I32 -> Ok()
                | MirInt64Constant _ when value.Type = builtins.I64 -> Ok()
                | MirUnsignedConstant number when
                    (value.Type = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || (value.Type = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                    || (value.Type = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                    || value.Type = builtins.USize
                    ->
                    Ok()
                | MirStringConstant _ when value.Type = builtins.StringView -> Ok()
                | MirBooleanConstant _ when value.Type = builtins.Bool -> Ok()
                | MirUnitConstant when value.Type = builtins.Unit -> Ok()
                | MirLoadLocal local when
                    assigned.Contains local
                    && (Map.tryFind local locals
                        |> Option.exists (fun actualType ->
                            actualType = value.Type || callableTypeSatisfies value.Type actualType))
                    ->
                    Ok()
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
                                    && callableInvocationSatisfies contract.Invocation mode
                                    && (mode = Take || not retires)
                                    && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                    ->
                                    verify passed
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

                        let expectedDischarged =
                            captures
                            |> List.rev
                            |> List.choose (fun (field, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, _) when
                                    mustDrop capture.Type
                                    || (Map.tryFind capture.Type typeDefinitions
                                        |> Option.exists (fun definition ->
                                            match definition.Kind with
                                            | MirCallable contract -> contract.Invocation = Take
                                            | _ -> false))
                                    ->
                                    Some field
                                | _ -> None)

                        let expectedReclaims =
                            captures
                            |> List.rev
                            |> List.choose (fun (field, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, _) when ownsStorage capture.Type ->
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
                    | true, _, _ when singleFieldOwner transferred -> verify transferred
                    | true, None, MirCasePayload(receiver, _, _) when
                        Map.tryFind receiver.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirView _
                            | MirMutView _ -> true
                            | _ -> false)
                        ->
                        verify transferred
                    | false, None, _ -> verify transferred
                    | _ -> Error "MIR056 invalid storage transfer"
                | MirCall(target, arguments) ->
                    match Map.tryFind target signatures, Map.tryFind target functionRoles with
                    | Some(parameterModes, parameterTypes, resultType, None), Some parameterRoles when
                        resultType = value.Type
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        && parameterRoles.Length = arguments.Length
                        ->
                        arguments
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
                                verify passed
                            | _ -> Error "MIR002 call argument passing mode mismatch")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | Some(parameterModes, parameterTypes, resultType, failureType), _ ->
                        Error
                            $"MIR003 invalid call signature #{FunctionId.value target}: expected %A{parameterModes}/%A{parameterTypes} -> {TypeId.value resultType} fails %A{failureType}, found %A{arguments |> List.map (fun argument -> argument.Type)} -> {TypeId.value value.Type}"
                    | None, _ -> Error $"MIR003 invalid call target #{FunctionId.value target}"
                | MirCallableCall(callable, arguments) ->
                    match Map.tryFind callable.Type typeDefinitions with
                    | Some { Kind = MirCallable contract } when
                        value.Type = contract.ResultType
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
                             verify passed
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
                                    verify passed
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
                    | Some((owner, interface', method'), methodArguments) when
                        owner = interfaceId && method'.FailureType.IsNone
                        ->
                        match
                            interfaceCallSubstitution
                                substituteType
                                interface'
                                method'
                                methodArguments
                                interfaceArguments
                                subject
                                (arguments |> List.map _.Type)
                        with
                        | None -> Error "MIR031 invalid interface call signature"
                        | Some substitution ->
                            let parameterTypes =
                                method'.ParameterTypes |> List.map (substituteType substitution)

                            let resultType = substituteType substitution method'.ResultType

                            if
                                resultType <> value.Type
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
                                        verify passed
                                    | _ -> Error "MIR031 invalid interface call passing mode")
                                |> List.tryFind Result.isError
                                |> Option.defaultValue (Ok())
                    | _ -> Error "MIR031 invalid interface call signature"
                | MirInterfaceCall(subject, interfaceId, target, _, interfaceArguments) ->
                    Error "MIR031 invalid interface call signature"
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
                | MirUnary(MirNegate, operand) when value.Type = builtins.I32 && operand.Type = builtins.I32 ->
                    verify operand
                | MirUnary(MirNot, operand) when value.Type = builtins.Bool && operand.Type = builtins.Bool ->
                    verify operand
                | MirUnary(MirUSizeFromU8, operand) when value.Type = builtins.USize && operand.Type = builtins.U8 ->
                    verify operand
                | MirUnary(MirUSizeFromU32, operand) when value.Type = builtins.USize && operand.Type = builtins.U32 ->
                    verify operand
                | MirUnary(MirU32TruncateUSize, operand) when value.Type = builtins.U32 && operand.Type = builtins.USize ->
                    verify operand
                | MirUnary(MirU16FromU8, operand) when value.Type = builtins.U16 && operand.Type = builtins.U8 ->
                    verify operand
                | MirUnary(MirI32TruncateU32, operand) when value.Type = builtins.I32 && operand.Type = builtins.U32 ->
                    verify operand
                | MirUnary(MirCSizeFromUSize, operand) when value.Type = builtins.CSize && operand.Type = builtins.USize ->
                    verify operand
                | MirUnary(MirUSizeTruncateI64, operand) when value.Type = builtins.USize && operand.Type = builtins.I64 ->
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
                | MirUnary(MirViewRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirView payload } when value.Type = payload -> verify operand
                    | _ -> Error "MIR070 invalid Copy read through View"
                | MirUnary(MirPointerRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirRawPointer((ReadPointer | MutablePointer), payload) } when
                        value.Type = payload && isCopy Set.empty payload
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
                | MirUnary((MirViewFromRaw | MirMutViewFromRaw as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | MirViewFromRaw, MirRawPointer(ReadPointer, payload), MirView viewed
                         | MirMutViewFromRaw, MirRawPointer(MutablePointer, payload), MirMutView viewed ->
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
                    | Some { Kind = MirBox payload }, Some { Kind = MirView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR070 invalid Box.Get address construction"
                | MirUnary(MirBoxGetMut, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirBox payload }, Some { Kind = MirMutView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR070 invalid Box.GetMut address construction"
                | MirUnary(MirSharedGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirShared payload }, Some { Kind = MirView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR081 invalid Shared.Get address construction"
                | MirUnary((MirSharedRetain | MirSharedDowngrade as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirShared payload }, Some result when
                        (operation = MirSharedRetain && result.Kind = MirShared payload)
                        || (operation = MirSharedDowngrade && result.Kind = MirWeak payload)
                        ->
                        verify operand
                    | _ -> Error "MIR081 invalid Shared ownership operation"
                | MirUnary((MirSharedRelease | MirWeakRelease as operation), operand) when value.Type = builtins.Unit ->
                    match operation, Map.tryFind operand.Type typeDefinitions with
                    | MirSharedRelease, Some { Kind = MirShared _ }
                    | MirWeakRelease, Some { Kind = MirWeak _ } -> verify operand
                    | _ -> Error "MIR081 invalid shared owner release"
                | MirUnary(MirWeakUpgrade, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirWeak payload }, Some result when
                        result.Cases
                        |> List.exists (fun case ->
                            case.Name = "Some"
                            && case.Fields
                               |> List.exists (fun field ->
                                   Map.tryFind field.Type typeDefinitions
                                   |> Option.exists (fun definition -> definition.Kind = MirShared payload)))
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
                    verify operand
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

                    let validOption payload (result: MirTypeDefinition) =
                        match
                            result.Cases |> List.tryFind (fun case -> case.Name = "None"),
                            result.Cases |> List.tryFind (fun case -> case.Name = "Some")
                        with
                        | Some none, Some some ->
                            none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                        | _ -> false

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
                        verify operand
                    | Some { Kind = MirOwnedArray _ } when
                        operation <> MirListCapacity
                        && ((operation = MirListIsEmpty && value.Type = builtins.Bool)
                            || (operation = MirListCount && value.Type = builtins.USize))
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List query"
                | MirUnary((MirListAsSpan | MirListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List span construction"
                | MirUnary(MirListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some { Kind = MirList result } when payload = result ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, Some { Kind = MirOwnedArray result } when payload = result ->
                        verify operand
                    | _ -> Error "MIR072 invalid List.IntoIter"
                | MirUnary(MirListNext, operand) ->
                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                    | Some { Kind = MirList payload }, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List iterator Next"
                | MirUnary(MirOwnedArrayFromList, operand) ->
                    match
                        Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions, operand.Kind
                    with
                    | Some { Kind = MirList payload },
                      Some { Kind = MirOwnedArray result },
                      MirPass(0, Take, true, _, passed) when payload = result && passed.Type = operand.Type ->
                        verify passed
                    | _ -> Error "MIR072 invalid OwnedArray.FromList"
                | MirUnary(MirSmallListCreate, operand) ->
                    match Map.tryFind value.Type typeDefinitions, operand.Kind with
                    | Some { Kind = MirSmallList(payload, _, _) }, MirFunctionAddress target when
                        operand.Type = builtins.USize
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = [ Take ]
                                && types = [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && cleanupSafe target))
                        ->
                        verify operand
                    | Some { Kind = MirSmallList _ }, MirUnsignedConstant 0UL when operand.Type = builtins.USize ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Create"
                | MirUnary(MirSmallListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirSmallList _ }, MirLoadLocal _
                    | Some { Kind = MirOpaque _
                             Name = "<SmallList.IntoIter>" },
                      MirLoadLocal _ when value.Type = builtins.Unit -> verify operand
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
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.USize -> verify operand
                    | _ -> Error $"MIR073 invalid SmallList query {operation}"
                | MirUnary(MirSmallListClear, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.Unit && mutablePlace operand ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Clear"
                | MirUnary(MirSmallListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ },
                      Some { Kind = MirOpaque representation
                             Name = "<SmallList.IntoIter>" } when representation = operand.Type -> verify operand
                    | _ -> Error "MIR073 invalid SmallList.IntoIter"
                | MirUnary((MirSmallListAsSpan | MirSmallListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList(payload, _, _) }, Some result when
                        (operation = MirSmallListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirSmallListAsMutableSpan
                            && result.Kind = MirMutableSpan payload
                            && mutablePlace operand)
                        ->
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
                            |> List.map (fun capture ->
                                match capture.Kind with
                                | MirPass(_, _, false, None, nested) -> verify nested
                                | _ -> Error "MIR073 invalid SmallList.Drain capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR073 invalid SmallList.Drain"
                | MirBinary(left, MirSmallListRemove, right) ->
                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    let payload =
                        match Map.tryFind left.Type typeDefinitions with
                        | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                        | Some { Kind = MirOpaque representation
                                 Name = "<SmallList.IntoIter>" } ->
                            match Map.tryFind representation typeDefinitions with
                            | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                            | _ -> None
                        | _ -> None

                    match payload with
                    | Some payload when right.Type = builtins.USize && mutablePlace left && validOption payload ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR073 invalid SmallList.Remove"
                | MirBinary(left, MirStringGetByteChecked, right) ->
                    let validOption =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty
                                && some.Fields.Length = 1
                                && some.Fields.Head.Type = builtins.U8
                            | _ -> false)

                    if left.Type = builtins.StringView && right.Type = builtins.USize && validOption then
                        verify left |> Result.bind (fun () -> verify right)
                    else
                        Error "MIR073 invalid StringView checked byte access"
                | MirBinary(left, (MirSpanFromRaw | MirMutableSpanFromRaw as operation), right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        right.Type = builtins.USize
                        && (match operation, source.Kind, result.Kind with
                            | MirSpanFromRaw, MirRawPointer(ReadPointer, payload), MirSpan viewed
                            | MirMutableSpanFromRaw, MirRawPointer(MutablePointer, payload), MirMutableSpan viewed ->
                                payload = viewed
                            | _ -> false)
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR083 invalid raw span reconstruction"
                | MirBinary(left, MirSpanPrefix, right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSpan payload }, Some { Kind = MirSpan result } when
                        payload = result && right.Type = builtins.USize
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span.Prefix"
                | MirBinary(left, MirFixedArrayIndex, right) ->
                    match Map.tryFind left.Type fixedArrays with
                    | Some array when right.Type = builtins.USize && place left ->
                        let validResult =
                            if isCopy Set.empty array.ElementTypeId then
                                value.Type = array.ElementTypeId
                            else
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirView array.ElementTypeId)

                        if validResult then
                            verify left |> Result.bind (fun () -> verify right)
                        else
                            Error "MIR073 invalid fixed-array index result"
                    | _ -> Error "MIR073 invalid fixed-array index"
                | MirUnary(MirThreadSpawn primitiveTarget, operand) ->
                    let validSpawn =
                        hasConcurrencySignature
                            primitiveTarget
                            NativeThreadSpawn
                            [ Take ]
                            [ operand.Type ]
                            value.Type
                            None

                    match operand.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal _ }) when validSpawn -> verify operand
                    | MirClosedThunk(target, captures, resultType, failureType, _) when
                        validSpawn
                        && sendable resultType
                        && (failureType |> Option.forall sendable)
                        && (Map.tryFind operand.Type typeDefinitions
                            |> Option.exists (fun environment ->
                                environment.Fields
                                |> List.map (fun field -> field.FieldId, field.Type)
                                |> (=) (captures |> List.map (fun (field, capture) -> field, capture.Type))))
                        && (captures
                            |> List.forall (fun (_, capture) ->
                                match capture.Kind with
                                | MirPass(_, Take, true, _, _) -> true
                                | _ -> false))
                        && (Map.tryFind target callableSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = List.replicate captures.Length Take
                                && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                                && result = resultType
                                && failure = failureType))
                        ->
                        captures
                        |> List.mapi (fun index (_, capture) ->
                            match capture.Kind with
                            | MirPass(parameterIndex, Take, true, _, passed) when parameterIndex = index ->
                                verify passed
                            | _ -> Error "MIR078 invalid Thread.Spawn capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR078 invalid Thread.Spawn"
                | MirUnary(MirThreadJoin primitiveTarget, operand) ->
                    if
                        hasConcurrencySignature
                            primitiveTarget
                            NativeThreadJoin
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
                    | Some array,
                      Some { Kind = MirOpaque representation
                             Name = "<SmallList.IntoIter>" } ->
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

                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    let validReceiver =
                        match operation with
                        | MirFixedArrayGetChecked -> place left
                        | MirFixedArrayGetMutChecked -> mutablePlace left
                        | _ -> true

                    match expectedPayload with
                    | Some payload when right.Type = builtins.USize && validOption payload && validReceiver ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span checked access"
                | MirBinary(left, MirListAddReserved, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = MirList payload }, MirPass(0, Take, _, _, passed) when
                        right.Type = payload && passed.Type = payload && value.Type = builtins.Unit
                        ->
                        verify left |> Result.bind (fun () -> verify passed)
                    | _ -> Error "MIR072 invalid List.AddReserved"
                | MirBinary(left, (MirScopeSpawn _ | MirThreadScopeSpawn _ as operation), right) ->
                    let runtimePrimitiveTarget =
                        match operation with
                        | MirScopeSpawn target -> Some target
                        | _ -> None

                    let threadPrimitiveTarget =
                        match operation with
                        | MirThreadScopeSpawn target -> Some target
                        | _ -> None

                    let validRuntimeScope =
                        match runtimePrimitiveTarget with
                        | Some primitiveTarget ->
                            hasConcurrencySignature
                                primitiveTarget
                                RuntimeScopeSpawn
                                [ Change; Take ]
                                [ left.Type; right.Type ]
                                value.Type
                                None
                        | _ -> false

                    let validThreadScope =
                        match threadPrimitiveTarget with
                        | Some primitiveTarget ->
                            hasConcurrencySignature
                                primitiveTarget
                                NativeThreadScopeSpawn
                                [ Change; Take ]
                                [ left.Type; right.Type ]
                                value.Type
                                None
                        | _ -> false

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
                    | Some _, Some _, MirTransfer(true, _, { Kind = MirLoadLocal _ }) when
                        validThreadScope && mutablePlace left
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | Some scope, Some spawn, MirClosedThunk(target, captures, resultType, failureType, _) when
                        sendable resultType
                        && (failureType |> Option.forall sendable)
                        && mutablePlace left
                        && (Map.tryFind right.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract -> contract.Execution = Direct
                                | _ -> false))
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
                        && (if validThreadScope then
                                true
                            elif validRuntimeScope then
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
                                    verify passed
                                | _ -> Error "MIR078 invalid Scope.Spawn capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR078 invalid Scope.Spawn"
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
                | MirAtomicOperation(operation, operands) ->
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

                    let orderName expectedType (order: MirValue) =
                        let order =
                            match order.Kind with
                            | MirPass(_, _, _, _, passed) -> passed
                            | _ -> order

                        match Map.tryFind order.Type typeDefinitions, order.Kind with
                        | Some definition, MirSumCase(typeId, caseId, []) when
                            typeId = order.Type && definition.Name = expectedType
                            ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.CaseId = caseId)
                            |> Option.map _.Name
                        | _ -> None

                    let validComparison success failure =
                        match success, failure with
                        | "Relaxed", "Relaxed"
                        | "Acquire", ("Relaxed" | "Acquire")
                        | "Release", "Relaxed"
                        | "AcqRel", ("Relaxed" | "Acquire")
                        | "SeqCst", ("Relaxed" | "Acquire" | "SeqCst") -> true
                        | _ -> false

                    let validShape =
                        match operation, operands with
                        | AtomicIsAlwaysLockFree, [] -> value.Type = builtins.Bool
                        | AtomicCreate, [ initial ] ->
                            Map.tryFind value.Type typeDefinitions
                            |> Option.exists (fun definition -> definition.Kind = MirAtomic initial.Type)
                        | AtomicLoad, [ receiver; order ] ->
                            atomicPayload receiver = Some value.Type
                            && orderName "LoadOrder" order |> Option.isSome
                        | AtomicStore, [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && value.Type = builtins.Unit
                            && orderName "StoreOrder" order |> Option.isSome
                        | (AtomicExchange | AtomicFetchAdd), [ receiver; desired; order ] ->
                            atomicPayload receiver = Some desired.Type
                            && value.Type = desired.Type
                            && orderName "RmwOrder" order |> Option.isSome
                            && (operation <> AtomicFetchAdd || desired.Type <> builtins.Bool)
                        | (AtomicCompareExchange | AtomicCompareExchangeWeak),
                          [ receiver; expected; desired; success; failure ] ->
                            atomicPayload receiver = Some expected.Type
                            && desired.Type = expected.Type
                            && (Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    definition.Name = (if operation = AtomicCompareExchange then
                                                           "CompareExchange"
                                                       else
                                                           "WeakCompareExchange")))
                            && (match orderName "RmwOrder" success, orderName "CompareFailureOrder" failure with
                                | Some success, Some failure -> validComparison success failure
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
                | MirBinary(left, operation, right) when left.Type = right.Type ->
                    let arithmetic =
                        match operation with
                        | MirAdd
                        | MirSubtract
                        | MirMultiply
                        | MirDivide
                        | MirRemainder -> true
                        | _ -> false

                    let logical = operation = MirAnd
                    let comparison = not arithmetic && not logical

                    if arithmetic && (not (isInteger left.Type) || value.Type <> left.Type) then
                        Error "MIR004 invalid arithmetic"
                    elif logical && (left.Type <> builtins.Bool || value.Type <> builtins.Bool) then
                        Error "MIR024 invalid logical operation"
                    elif
                        comparison
                        && (value.Type <> builtins.Bool
                            || (not (isInteger left.Type) && left.Type <> builtins.Bool))
                    then
                        Error "MIR005 invalid comparison"
                    else
                        verify left |> Result.bind (fun () -> verify right)
                | MirProduct(typeId, values) when typeId = value.Type ->
                    match Map.tryFind typeId typeDefinitions with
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
                                Error "MIR016 invalid product field"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR017 invalid product type"
                | MirFixedArrayValue values ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when
                        array.Length = uint64 values.Length
                        && values |> List.forall (fun item -> item.Type = array.ElementTypeId)
                        ->
                        values
                        |> List.map verify
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR074 invalid fixed-array literal"
                | MirFixedArrayRepeat(item, length) ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when
                        array.Length = length
                        && item.Type = array.ElementTypeId
                        && isCopy Set.empty item.Type
                        ->
                        verify item
                    | _ -> Error "MIR075 invalid fixed-array repeat literal"
                | MirField(receiver, field) ->
                    let receiverDefinition = Map.tryFind receiver.Type typeDefinitions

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

                            let expectedTypes =
                                [ if isCopy Set.empty field.Type then
                                      field.Type

                                  match receiverDefinition with
                                  | Some { Kind = MirView _ } -> yield! projectedType MirView |> Option.toList
                                  | Some { Kind = MirMutView _ } -> yield! projectedType MirMutView |> Option.toList
                                  | _ when not (isCopy Set.empty field.Type) -> field.Type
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

                            if List.contains value.Type expectedTypes || directBorrow || symbolicCallable then
                                verify receiver
                            else
                                Error
                                    $"MIR018 invalid field projection (receiver={TypeId.value receiver.Type}, owner={definition.Name}#{TypeId.value definition.TypeId}, field={field.Name}#{FieldId.value field.FieldId}/{TypeId.value field.Type}, result={Map.tryFind value.Type typeDefinitions
                                                                                                                                                                                                                                                            |> Option.map (fun result -> result.Name, TypeId.value result.TypeId, result.Kind)}, expected={expectedTypes |> List.map TypeId.value})"
                        | _ -> Error $"MIR018 invalid field projection field#{FieldId.value field}"
                    | _ -> Error $"MIR018 invalid field projection receiver={TypeId.value receiver.Type}"
                | MirSumCase(typeId, caseId, payload) when typeId = value.Type ->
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
                | MirCasePayload(receiver, caseId, fieldId) ->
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
                        | _ -> receiver.Type, ((=) value.Type)

                    match Map.tryFind caseId cases, Map.tryFind fieldId fields with
                    | Some(owner, case), Some(fieldOwner, fieldType) when
                        owner = receiverType
                        && fieldOwner = owner
                        && expectedFieldType fieldType
                        && (case.Fields |> List.exists (fun field -> field.FieldId = fieldId))
                        ->
                        if caseFacts.Contains(receiver, caseId) then
                            verify receiver
                        else
                            Error "MIR026 case payload lacks dominating tag proof"
                    | _ -> Error "MIR022 invalid case payload projection"
                | MirAwait awaited when awaited.Type = value.Type -> verify awaited
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(successType, _, successTarget, _) when
                        dominates successTarget currentBlock && successType = value.Type
                        ->
                        Ok()
                    | actual ->
                        Error(
                            $"MIR034 invalid invoke success edge value from bb{BlockId.value predecessor} to bb{BlockId.value currentBlock} type #{TypeId.value value.Type}; expected {actual}"
                        )
                | MirInvokeFailure predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(_, failureType, _, failureTarget) when
                        dominates failureTarget currentBlock && failureType = value.Type
                        ->
                        Ok()
                    | _ -> Error "MIR035 invalid invoke failure edge value"
                | _ -> Error $"MIR006 malformed value %A{value.Kind}"

        verify value

    let private substituteStructuralType
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * uint64, TypeId>)
        (callables: Map<TypeId, CallableContract>)
        (callablesByKey: Map<CallableContract, TypeId>)
        (tuples: Map<TypeId, TypeId list>)
        (tuplesByKey: Map<TypeId list, TypeId>)
        substitution
        root
        =
        let resolved = Dictionary<TypeId, TypeId>()
        let active = HashSet<TypeId>()
        let pending = Stack<TypeId * bool>()
        pending.Push(root, false)

        let value typeId =
            match resolved.TryGetValue typeId with
            | true, replacement -> replacement
            | false, _ -> typeId

        while pending.Count > 0 do
            let typeId, expanded = pending.Pop()

            match Map.tryFind typeId substitution with
            | Some replacement -> resolved[typeId] <- replacement
            | None when resolved.ContainsKey typeId -> ()
            | None when expanded ->
                active.Remove typeId |> ignore

                match Map.tryFind typeId tuples, Map.tryFind typeId callables with
                | Some elements, _ ->
                    let replacement = elements |> List.map value

                    resolved[typeId] <-
                        if replacement = elements then
                            typeId
                        else
                            Map.tryFind replacement tuplesByKey |> Option.defaultValue typeId
                | _, Some original ->
                    let replacement =
                        { original with
                            ParameterTypes = original.ParameterTypes |> List.map value
                            ResultType = value original.ResultType
                            FailureType = original.FailureType |> Option.map value }

                    resolved[typeId] <-
                        if replacement = original then
                            typeId
                        else
                            Map.tryFind replacement callablesByKey |> Option.defaultValue typeId
                | _ ->
                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | None, None -> resolved[typeId] <- typeId
                    | None, Some array ->
                        let element = value array.ElementTypeId

                        resolved[typeId] <-
                            if element = array.ElementTypeId then
                                typeId
                            else
                                Map.tryFind (element, array.Length) fixedArraysByKey
                                |> Option.defaultValue typeId
                    | Some application, _ ->
                        let arguments = application.Arguments |> List.map value
                        let template = value application.TemplateTypeId

                        let template, arguments =
                            match Map.tryFind template constructors with
                            | Some constructor when
                                constructor.Arguments |> List.filter Option.isNone |> List.length = arguments.Length
                                ->
                                let supplied = System.Collections.Generic.Queue<TypeId>(arguments)

                                constructor.TemplateTypeId,
                                (constructor.Arguments
                                 |> List.map (function
                                     | Some fixedType -> value fixedType
                                     | None -> supplied.Dequeue()))
                            | _ -> template, arguments

                        resolved[typeId] <-
                            if template = application.TemplateTypeId && arguments = application.Arguments then
                                typeId
                            else
                                applicationsByKey
                                |> Map.tryFind (template, arguments)
                                |> Option.map _.TypeId
                                |> Option.defaultValue typeId
            | None when active.Add typeId ->
                pending.Push(typeId, true)

                match Map.tryFind typeId tuples, Map.tryFind typeId callables with
                | Some elements, _ ->
                    elements
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | _, Some contract ->
                    (contract.ParameterTypes
                     @ [ contract.ResultType ]
                     @ (contract.FailureType |> Option.toList))
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | _ ->
                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | Some application, _ ->
                        pending.Push(application.TemplateTypeId, false)

                        application.Arguments
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, Some array -> pending.Push(array.ElementTypeId, false)
                    | _ -> ()
            | None -> resolved[typeId] <- typeId

        value root

    let internal materializeApplications
        (builtins: BuiltinTypes)
        concreteOnly
        (body: UncheckedMir)
        : MirTypeDefinition list =
        let templates: Map<TypeId, MirTypeTemplate> =
            body.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            body.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let constructors =
            body.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let callables =
            body.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callablesByKey =
            callables
            |> Map.toList
            |> List.map (fun (typeId, contract) -> contract, typeId)
            |> Map.ofList

        let tuples =
            body.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let tuplesByKey =
            tuples
            |> Map.toList
            |> List.map (fun (typeId, elements) -> elements, typeId)
            |> Map.ofList

        let substitute =
            substituteStructuralType
                applications
                applicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey

        body.TypeApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            let builtin =
                if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                    Some("Box", MirBox application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                    Some("View", MirView application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutView
                    && application.Arguments.Length = 1
                then
                    Some("MutView", MirMutView application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                    Some("Span", MirSpan application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutableSpan
                    && application.Arguments.Length = 1
                then
                    Some("MutableSpan", MirMutableSpan application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                    Some("List", MirList application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.SmallListIterator
                    && application.Arguments.Length = 1
                then
                    Some("<SmallList.IntoIter>", MirOpaque application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.OwnedArray
                    && application.Arguments.Length = 1
                then
                    Some("OwnedArray", MirOwnedArray application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Shared && application.Arguments.Length = 1 then
                    Some("Shared", MirShared application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Weak && application.Arguments.Length = 1 then
                    Some("Weak", MirWeak application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Atomic && application.Arguments.Length = 1 then
                    Some("Atomic", MirAtomic application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Ptr && application.Arguments.Length = 1 then
                    Some("Ptr", MirRawPointer(ReadPointer, application.Arguments.Head), false)
                elif application.TemplateTypeId = builtins.MutPtr && application.Arguments.Length = 1 then
                    Some("MutPtr", MirRawPointer(MutablePointer, application.Arguments.Head), false)
                elif
                    application.TemplateTypeId = builtins.NullablePtr
                    && application.Arguments.Length = 1
                then
                    Some("NullablePtr", MirRawPointer(NullableReadPointer, application.Arguments.Head), false)
                elif
                    application.TemplateTypeId = builtins.NullableMutPtr
                    && application.Arguments.Length = 1
                then
                    Some("NullableMutPtr", MirRawPointer(NullableMutablePointer, application.Arguments.Head), false)
                elif application.TemplateTypeId = builtins.Out && application.Arguments.Length = 1 then
                    Some("Out", MirRawPointer(OutValue, application.Arguments.Head), true)
                elif application.TemplateTypeId = builtins.OutPtr && application.Arguments.Length = 1 then
                    Some("OutPtr", MirRawPointer(OutPointer, application.Arguments.Head), true)
                elif application.TemplateTypeId = builtins.Uninit && application.Arguments.Length = 1 then
                    Some("Uninit", MirRawPointer(Uninitialized, application.Arguments.Head), true)
                elif
                    application.TemplateTypeId = builtins.SmallList
                    && application.Arguments.Length = 2
                then
                    body.FixedArrays
                    |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                    |> Option.map (fun storage ->
                        "SmallList", MirSmallList(application.Arguments[0], storage.TypeId, storage.Length), true)
                else
                    None

            if builtin.IsSome then
                let name, kind, moveOnly = builtin.Value

                Some
                    { TypeId = application.TypeId
                      Name = name
                      Kind = kind
                      Representation = None
                      MoveOnlyRoot = moveOnly
                      MustDropRoot =
                        match kind with
                        | MirShared _
                        | MirWeak _ -> true
                        | _ -> false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      Fields = []
                      Cases = [] }
            else
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.bind (fun template ->
                    let fields =
                        template.Definition.Fields
                        @ (template.Definition.Cases |> List.collect _.Fields)
                        |> List.map _.FieldId
                        |> Set.ofList

                    let cases = template.Definition.Cases |> List.map _.CaseId |> Set.ofList
                    let fieldIds = application.FieldIds |> Map.ofList
                    let caseIds = application.CaseIds |> Map.ofList

                    if
                        application.Arguments.Length <> template.Parameters.Length
                        || fieldIds.Count <> fields.Count
                        || caseIds.Count <> cases.Count
                        || (fields |> Set.exists (fieldIds.ContainsKey >> not))
                        || (cases |> Set.exists (caseIds.ContainsKey >> not))
                    then
                        None
                    else
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let lowerField (field: MirFieldDefinition) =
                            { field with
                                FieldId = fieldIds[field.FieldId]
                                Type = substitute substitution field.Type }

                        let kind =
                            match template.Definition.Kind with
                            | MirTuple elements -> MirTuple(elements |> List.map (substitute substitution))
                            | MirOpaque payload -> MirOpaque(substitute substitution payload)
                            | MirBox payload -> MirBox(substitute substitution payload)
                            | MirView payload -> MirView(substitute substitution payload)
                            | MirMutView payload -> MirMutView(substitute substitution payload)
                            | MirSpan payload -> MirSpan(substitute substitution payload)
                            | MirMutableSpan payload -> MirMutableSpan(substitute substitution payload)
                            | MirList payload -> MirList(substitute substitution payload)
                            | MirSmallList(payload, storage, capacity) ->
                                MirSmallList(
                                    substitute substitution payload,
                                    substitute substitution storage,
                                    capacity
                                )
                            | MirOwnedArray payload -> MirOwnedArray(substitute substitution payload)
                            | MirShared payload -> MirShared(substitute substitution payload)
                            | MirWeak payload -> MirWeak(substitute substitution payload)
                            | MirAtomic payload -> MirAtomic(substitute substitution payload)
                            | MirRawPointer(pointerKind, payload) ->
                                MirRawPointer(pointerKind, substitute substitution payload)
                            | MirCFunctionPointer(convention, parameters, result) ->
                                MirCFunctionPointer(
                                    convention,
                                    parameters |> List.map (substitute substitution),
                                    substitute substitution result
                                )
                            | MirCallable contract ->
                                MirCallable
                                    { contract with
                                        ParameterTypes = contract.ParameterTypes |> List.map (substitute substitution)
                                        ResultType = substitute substitution contract.ResultType
                                        FailureType = contract.FailureType |> Option.map (substitute substitution) }
                            | kind -> kind

                        let definition =
                            { template.Definition with
                                TypeId = application.TypeId
                                Kind = kind
                                Fields = template.Definition.Fields |> List.map lowerField
                                Cases =
                                    template.Definition.Cases
                                    |> List.map (fun case ->
                                        { case with
                                            CaseId = caseIds[case.CaseId]
                                            Fields = case.Fields |> List.map lowerField }) }

                        match definition.Kind with
                        | MirCallable contract ->
                            { definition with
                                MoveOnlyRoot = contract.Invocation = Take }
                        | _ -> definition
                        |> Some))

    let internal materializeFunctions builtins concreteOnly (body: UncheckedMir) =
        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let typeApplicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let functionTemplates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let functionApplications =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let functionApplicationsByKey =
            body.FunctionApplications
            |> List.map (fun application -> (application.TemplateFunctionId, application.Arguments), application)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            body.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let constructors =
            body.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let concreteTypes =
            (body.Types @ materializeApplications builtins concreteOnly body)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let fieldOwners =
            [ yield!
                  (body.Types @ (body.TypeTemplates |> List.map _.Definition))
                  |> List.collect (fun definition ->
                      (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                      |> List.map (fun field -> field.FieldId, definition.TypeId))
              for application in body.TypeApplications do
                  for _, field in application.FieldIds do
                      yield field, application.TypeId ]
            |> Map.ofList

        let callables =
            body.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callablesByKey =
            callables
            |> Map.toList
            |> List.map (fun (typeId, contract) -> contract, typeId)
            |> Map.ofList

        let tuples =
            body.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let tuplesByKey =
            tuples
            |> Map.toList
            |> List.map (fun (typeId, elements) -> elements, typeId)
            |> Map.ofList

        let substituteType =
            substituteStructuralType
                typeApplications
                typeApplicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey

        let rec dispositionCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.StringView
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId concreteTypes with
                | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                | Some { Kind = MirBox _ }
                | Some { Kind = MirList _ }
                | Some { Kind = MirOwnedArray _ } -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.forall (fun field -> dispositionCopy (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]

                    array.Length = 0UL
                    || dispositionCopy (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let intrinsicCleanup typeId =
            match Map.tryFind typeId concreteTypes with
            | Some { Kind = MirList _ }
            | Some { Kind = MirOwnedArray _ } -> Some MirListDischargeRemaining
            | Some { Kind = MirSmallList _ } -> Some MirSmallListDischargeRemaining
            | Some { Kind = MirShared _ } -> Some MirSharedRelease
            | Some { Kind = MirWeak _ } -> Some MirWeakRelease
            | Some definition when definition.Name = "<SmallList.IntoIter>" -> Some MirSmallListDischargeRemaining
            | _ -> None

        let substituteFunction substitution functionId =
            match Map.tryFind functionId functionApplications with
            | None ->
                match Map.tryFind functionId functionTemplates with
                | Some template ->
                    let arguments =
                        template.Parameters
                        |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                    functionApplicationsByKey
                    |> Map.tryFind (functionId, arguments)
                    |> Option.map _.FunctionId
                    |> Option.defaultValue functionId
                | None ->
                    functionApplicationsByKey
                    |> Map.toList
                    |> List.choose (fun ((template, _), application) ->
                        if template = functionId && application.Concrete then
                            Some application.FunctionId
                        else
                            None)
                    |> List.distinct
                    |> List.tryExactlyOne
                    |> Option.defaultValue functionId
            | Some application ->
                let arguments = application.Arguments |> List.map (substituteType substitution)

                functionApplicationsByKey
                |> Map.tryFind (application.TemplateFunctionId, arguments)
                |> Option.map _.FunctionId
                |> Option.defaultValue functionId

        let rec substituteField originalOwner replacementOwner fieldId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteField original.Arguments.Head replacement.Arguments.Head fieldId
            | Some original, Some replacement ->
                original.FieldIds
                |> List.tryFind (snd >> (=) fieldId)
                |> Option.bind (fun (templateField, _) ->
                    replacement.FieldIds |> List.tryFind (fst >> (=) templateField))
                |> Option.map snd
                |> Option.defaultValue fieldId
            | _ ->
                match Map.tryFind originalOwner concreteTypes, Map.tryFind replacementOwner concreteTypes with
                | Some { Kind = MirTuple _
                         Fields = originalFields },
                  Some { Kind = MirTuple _
                         Fields = replacementFields } when originalFields.Length = replacementFields.Length ->
                    originalFields
                    |> List.tryFindIndex (fun field -> field.FieldId = fieldId)
                    |> Option.map (fun index -> replacementFields[index].FieldId)
                    |> Option.defaultValue fieldId
                | _ -> fieldId

        let rec substituteCase originalOwner replacementOwner caseId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteCase original.Arguments.Head replacement.Arguments.Head caseId
            | Some original, Some replacement ->
                original.CaseIds
                |> List.tryFind (snd >> (=) caseId)
                |> Option.bind (fun (templateCase, _) -> replacement.CaseIds |> List.tryFind (fst >> (=) templateCase))
                |> Option.map snd
                |> Option.defaultValue caseId
            | _ -> caseId

        body.FunctionApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            functionTemplates
            |> Map.tryFind application.TemplateFunctionId
            |> Option.bind (fun template ->
                if application.Arguments.Length <> template.Parameters.Length then
                    None
                else
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let locals = application.LocalIds |> Map.ofList

                    let local localId =
                        Map.tryFind localId locals |> Option.defaultValue localId

                    let rollbackPlace (place: MirRollbackPlace) : MirRollbackPlace =
                        { Root = local place.Root
                          FieldPath =
                            place.FieldPath
                            |> List.map (fun (owner, fieldId) ->
                                let replacement = substituteType substitution owner
                                replacement, substituteField owner replacement fieldId)
                          Type = substituteType substitution place.Type }

                    let rec value (input: MirValue) =
                        let replacementType = substituteType substitution input.Type

                        let kind =
                            match input.Kind with
                            | MirLoadLocal localId -> MirLoadLocal(local localId)
                            | MirFunctionAddress target -> MirFunctionAddress(substituteFunction substitution target)
                            | MirTransfer(retires, disarm, transferred) ->
                                MirTransfer(retires, disarm, value transferred)
                            | MirPass(index, mode, retires, disarm, passed) ->
                                MirPass(index, mode, retires, disarm, value passed)
                            | MirCall(functionId, arguments) ->
                                MirCall(substituteFunction substitution functionId, arguments |> List.map value)
                            | MirCallableCall(callable, arguments) ->
                                MirCallableCall(value callable, arguments |> List.map value)
                            | MirClosedThunk(functionId, captures, resultType, failureType, cleanup) ->
                                let field field =
                                    Map.tryFind field fieldOwners
                                    |> Option.map (fun owner ->
                                        substituteField owner (substituteType substitution owner) field)
                                    |> Option.defaultValue field

                                let cleanup: MirClosureCleanupPlan =
                                    { Origins =
                                        cleanup.Origins
                                        |> List.map (fun (origin, action) ->
                                            (match origin with
                                             | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                             | MirCanonicalLocalCleanup(localId, typeId) ->
                                                 MirCanonicalLocalCleanup(
                                                     local localId,
                                                     substituteType substitution typeId
                                                 )
                                             | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                                 MirCanonicalFieldCleanup(
                                                     field fieldId,
                                                     substituteType substitution typeId
                                                 )
                                             | MirCanonicalPlaceCleanup place ->
                                                 MirCanonicalPlaceCleanup(rollbackPlace place)),
                                            match action with
                                            | MirClosureDeferredThunk(target, captures) ->
                                                MirClosureDeferredThunk(
                                                    substituteFunction substitution target,
                                                    captures
                                                    |> List.map (fun (capture, mode, typeId) ->
                                                        field capture, mode, substituteType substitution typeId)
                                                )
                                            | MirClosureStaticCleanup(capture, typeId, target) ->
                                                MirClosureStaticCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    substituteFunction substitution target
                                                )
                                            | MirClosureIntrinsicCleanup(capture, typeId, operation) ->
                                                MirClosureIntrinsicCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    operation
                                                )
                                            | MirClosureCallableCleanup(capture, typeId) ->
                                                MirClosureCallableCleanup(
                                                    field capture,
                                                    substituteType substitution typeId
                                                ))
                                      Actions =
                                        cleanup.Actions
                                        |> List.map (function
                                            | MirClosureDeferredThunk(target, captures) ->
                                                MirClosureDeferredThunk(
                                                    substituteFunction substitution target,
                                                    captures
                                                    |> List.map (fun (capture, mode, typeId) ->
                                                        field capture, mode, substituteType substitution typeId)
                                                )
                                            | MirClosureStaticCleanup(capture, typeId, target) ->
                                                MirClosureStaticCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    substituteFunction substitution target
                                                )
                                            | MirClosureIntrinsicCleanup(capture, typeId, operation) ->
                                                MirClosureIntrinsicCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    operation
                                                )
                                            | MirClosureCallableCleanup(capture, typeId) ->
                                                MirClosureCallableCleanup(
                                                    field capture,
                                                    substituteType substitution typeId
                                                ))
                                      Reclaims =
                                        cleanup.Reclaims
                                        |> List.map (fun (capture, typeId) ->
                                            field capture, substituteType substitution typeId) }

                                MirClosedThunk(
                                    substituteFunction substitution functionId,
                                    captures
                                    |> List.map (fun (field, capture) ->
                                        let replacement =
                                            Map.tryFind field fieldOwners
                                            |> Option.map (fun owner ->
                                                substituteField owner (substituteType substitution owner) field)
                                            |> Option.defaultValue field

                                        replacement, value capture),
                                    substituteType substitution resultType,
                                    failureType |> Option.map (substituteType substitution),
                                    cleanup
                                )
                            | MirInterfaceCall(subject, interfaceId, functionId, arguments, interfaceArguments) ->
                                MirInterfaceCall(
                                    substituteType substitution subject,
                                    interfaceId,
                                    substituteFunction substitution functionId,
                                    arguments |> List.map value,
                                    interfaceArguments |> List.map (substituteType substitution)
                                )
                            | MirUnary(MirThreadSpawn target, operand) ->
                                MirUnary(MirThreadSpawn(substituteFunction substitution target), value operand)
                            | MirUnary(MirThreadJoin target, operand) ->
                                MirUnary(MirThreadJoin(substituteFunction substitution target), value operand)
                            | MirUnary(operation, operand) -> MirUnary(operation, value operand)
                            | MirBinary(left, MirScopeSpawn target, right) ->
                                MirBinary(
                                    value left,
                                    MirScopeSpawn(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, MirThreadScopeSpawn target, right) ->
                                MirBinary(
                                    value left,
                                    MirThreadScopeSpawn(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, operation, right) -> MirBinary(value left, operation, value right)
                            | MirAtomicOperation(operation, arguments) ->
                                MirAtomicOperation(operation, arguments |> List.map value)
                            | MirProduct(typeId, fields) ->
                                let owner = substituteType substitution typeId

                                MirProduct(
                                    owner,
                                    fields
                                    |> List.map (fun (fieldId, fieldValue) ->
                                        substituteField typeId owner fieldId, value fieldValue)
                                )
                            | MirFixedArrayValue values -> MirFixedArrayValue(values |> List.map value)
                            | MirFixedArrayRepeat(item, length) -> MirFixedArrayRepeat(value item, length)
                            | MirField(receiver, fieldId) ->
                                let replacement = value receiver
                                MirField(replacement, substituteField receiver.Type replacement.Type fieldId)
                            | MirSumCase(typeId, caseId, payload) ->
                                let owner = substituteType substitution typeId
                                MirSumCase(owner, substituteCase typeId owner caseId, payload |> List.map value)
                            | MirCaseTest(receiver, caseId) ->
                                let replacement = value receiver
                                MirCaseTest(replacement, substituteCase receiver.Type replacement.Type caseId)
                            | MirCasePayload(receiver, caseId, fieldId) ->
                                let replacement = value receiver

                                MirCasePayload(
                                    replacement,
                                    substituteCase receiver.Type replacement.Type caseId,
                                    substituteField receiver.Type replacement.Type fieldId
                                )
                            | MirOpaquePack(implementer, packed) ->
                                MirOpaquePack(substituteType substitution implementer, value packed)
                            | MirErasedPack(implementer, interfaceId, packed) ->
                                MirErasedPack(substituteType substitution implementer, interfaceId, value packed)
                            | MirAwait awaited -> MirAwait(value awaited)
                            | constant -> constant

                        { Kind = kind; Type = replacementType }

                    let instruction =
                        let cleanupAction =
                            function
                            | MirDeferredThunk(target, captures) ->
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            | MirStaticCleanup(owner, ownerType, target) ->
                                MirStaticCleanup(
                                    local owner,
                                    substituteType substitution ownerType,
                                    substituteFunction substitution target
                                )
                            | MirIntrinsicCleanup(owner, ownerType, operation) ->
                                MirIntrinsicCleanup(local owner, substituteType substitution ownerType, operation)
                            | MirCallableCleanup(owner, ownerType) ->
                                MirCallableCleanup(local owner, substituteType substitution ownerType)
                            | MirStaticPlaceCleanup(place, target) ->
                                MirStaticPlaceCleanup(rollbackPlace place, substituteFunction substitution target)
                            | MirIntrinsicPlaceCleanup(place, operation) ->
                                MirIntrinsicPlaceCleanup(rollbackPlace place, operation)
                            | MirCallablePlaceCleanup place -> MirCallablePlaceCleanup(rollbackPlace place)

                        function
                        | MirDeclareLocal(localId, mutable', typeId) ->
                            MirDeclareLocal(local localId, mutable', substituteType substitution typeId)
                        | MirStoreLocal(localId, stored) -> MirStoreLocal(local localId, value stored)
                        | MirStoreField(localId, path, stored) ->
                            MirStoreField(
                                local localId,
                                path
                                |> List.map (fun (owner, field) ->
                                    let replacement = substituteType substitution owner
                                    replacement, substituteField owner replacement field),
                                value stored
                            )
                        | MirEvaluate evaluated -> MirEvaluate(value evaluated)
                        | MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            )
                        | MirRegisterCleanup(cleanupId, MirStaticCleanup(owner, ownerType, target)) ->
                            let ownerType = substituteType substitution ownerType

                            let action =
                                intrinsicCleanup ownerType
                                |> Option.map (fun operation ->
                                    MirIntrinsicCleanup(local owner, ownerType, operation))
                                |> Option.defaultValue (
                                    MirStaticCleanup(local owner, ownerType, substituteFunction substitution target)
                                )

                            MirRegisterCleanup(cleanupId, action)
                        | MirRegisterCleanup(cleanupId, MirIntrinsicCleanup(owner, ownerType, operation)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirIntrinsicCleanup(local owner, substituteType substitution ownerType, operation)
                            )
                        | MirRegisterCleanup(cleanupId, MirCallableCleanup(owner, ownerType)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirCallableCleanup(local owner, substituteType substitution ownerType)
                            )
                        | MirRegisterCleanup(cleanupId, (MirStaticPlaceCleanup _ as action))
                        | MirRegisterCleanup(cleanupId, (MirIntrinsicPlaceCleanup _ as action))
                        | MirRegisterCleanup(cleanupId, (MirCallablePlaceCleanup _ as action)) ->
                            MirRegisterCleanup(cleanupId, cleanupAction action)
                        | MirRunCleanups cleanupIds -> MirRunCleanups cleanupIds
                        | MirRetireLocal(localId, typeId) ->
                            MirRetireLocal(local localId, substituteType substitution typeId)
                        | MirStorageReclaim(localId, typeId) ->
                            MirStorageReclaim(local localId, substituteType substitution typeId)
                        | MirCancellationSnapshot(kind, origins, actions, reclaimOrigins, reclaims) ->
                            MirCancellationSnapshot(
                                kind,
                                origins
                                |> List.map (fun (origin, action) ->
                                    (match origin with
                                     | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                     | MirCanonicalLocalCleanup(localId, typeId) ->
                                         MirCanonicalLocalCleanup(local localId, substituteType substitution typeId)
                                     | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                         MirCanonicalFieldCleanup(fieldId, substituteType substitution typeId)
                                     | MirCanonicalPlaceCleanup place ->
                                         MirCanonicalPlaceCleanup(rollbackPlace place)),
                                    cleanupAction action),
                                actions |> List.map cleanupAction,
                                reclaimOrigins |> List.map rollbackPlace,
                                reclaims |> List.map rollbackPlace
                            )
                        | MirSuspendPoint(point, invoke, locals, pending, cancellation, invokeCancellation) ->
                            let plan plan =
                                { Origins =
                                    plan.Origins
                                    |> List.map (fun (origin, action) ->
                                        (match origin with
                                         | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                         | MirCanonicalLocalCleanup(localId, typeId) ->
                                             MirCanonicalLocalCleanup(
                                                 local localId,
                                                 substituteType substitution typeId
                                             )
                                         | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                             MirCanonicalFieldCleanup(fieldId, substituteType substitution typeId)
                                         | MirCanonicalPlaceCleanup place ->
                                             MirCanonicalPlaceCleanup(rollbackPlace place)),
                                        cleanupAction action)
                                  Actions = plan.Actions |> List.map cleanupAction
                                  ReclaimOrigins = plan.ReclaimOrigins |> List.map rollbackPlace
                                  Reclaims = plan.Reclaims |> List.map rollbackPlace }

                            MirSuspendPoint(
                                point,
                                invoke,
                                locals |> List.map local,
                                pending |> List.map local,
                                plan cancellation,
                                invokeCancellation |> Option.map plan
                            )

                    let terminator =
                        function
                        | MirReturn returned -> MirReturn(value returned)
                        | MirFail failed -> MirFail(value failed)
                        | MirInvoke(target, arguments, success, failure) ->
                            MirInvoke(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirInvokeNoPanic(target, arguments, success) ->
                            MirInvokeNoPanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success
                            )
                        | MirInvokePanic(target, arguments, success, panic) ->
                            MirInvokePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                            MirInvokeFailurePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic
                            )
                        | MirInterfaceInvoke(subject,
                                             interfaceId,
                                             target,
                                             arguments,
                                             success,
                                             failure,
                                             interfaceArguments) ->
                            MirInterfaceInvoke(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokeNoPanic(subject,
                                                    interfaceId,
                                                    target,
                                                    arguments,
                                                    success,
                                                    interfaceArguments) ->
                            MirInterfaceInvokeNoPanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokePanic(subject,
                                                  interfaceId,
                                                  target,
                                                  arguments,
                                                  success,
                                                  panic,
                                                  interfaceArguments) ->
                            MirInterfaceInvokePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                panic,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokeFailurePanic(subject,
                                                         interfaceId,
                                                         target,
                                                         arguments,
                                                         success,
                                                         failure,
                                                         panic,
                                                         interfaceArguments) ->
                            MirInterfaceInvokeFailurePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                            MirBoxCreate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure) ->
                            MirSystemBoxAllocate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirListReserve(receiver, additional, success, failure) ->
                            MirListReserve(value receiver, value additional, success, failure)
                        | MirSystemListReserve(receiver, additional, success, failure) ->
                            MirSystemListReserve(value receiver, value additional, success, failure)
                        | MirSmallListAdd(receiver, added, success, failure) ->
                            MirSmallListAdd(value receiver, value added, success, failure)
                        | MirSmallListSet(receiver, index, replacement, success, failure) ->
                            MirSmallListSet(value receiver, value index, value replacement, success, failure)
                        | MirCheckedBinary(left, operation, right, resultType, success, panic) ->
                            MirCheckedBinary(
                                value left,
                                operation,
                                value right,
                                substituteType substitution resultType,
                                success,
                                panic
                            )
                        | MirCheckedRefCount(operation, operand, resultType, success, panic) ->
                            MirCheckedRefCount(
                                operation,
                                value operand,
                                substituteType substitution resultType,
                                success,
                                panic
                            )
                        | MirTryResult(result, okCase, success, errorCase, failure) ->
                            let replacement = value result

                            MirTryResult(
                                replacement,
                                substituteCase result.Type replacement.Type okCase,
                                success,
                                substituteCase result.Type replacement.Type errorCase,
                                failure
                            )
                        | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                            MirCallableInvoke(value callable, arguments |> List.map value, success, failure, panic)
                        | MirBranch(condition, yes, no) -> MirBranch(value condition, yes, no)
                        | other -> other

                    let materialized: MirFunction =
                        { FunctionId = application.FunctionId
                          BodyId = application.BodyId
                          OwnerTypeId = template.Function.OwnerTypeId |> Option.map (substituteType substitution)
                          HasReceiver = template.Function.HasReceiver
                          IsCleanup = template.Function.IsCleanup
                          UnsafeCallerObligation = template.Function.UnsafeCallerObligation
                          Pure = template.Function.Pure
                          NoAlloc = template.Function.NoAlloc
                          NonBlocking = template.Function.NonBlocking
                          Effects = template.Function.Effects
                          Blocking = template.Function.Blocking
                          CompilerPrimitive = template.Function.CompilerPrimitive
                          ConcurrencyPrimitive = template.Function.ConcurrencyPrimitive
                          RuntimeLinkRole = template.Function.RuntimeLinkRole
                          Execution = template.Function.Execution
                          PublishedExecution = template.Function.PublishedExecution
                          Frame = None
                          Relations = template.Function.Relations
                          AccessSummary = template.Function.AccessSummary
                          Parameters =
                            template.Function.Parameters
                            |> List.map (fun parameter ->
                                { LocalId = local parameter.LocalId
                                  Role = parameter.Role
                                  Mode = parameter.Mode
                                  Type = substituteType substitution parameter.Type })
                          TakeFailureDispositions =
                            template.Function.TakeFailureDispositions
                            |> List.filter (fun (index, _) ->
                                template.Function.Parameters
                                |> List.tryItem index
                                |> Option.exists (fun parameter ->
                                    parameter.Mode = Take
                                    && not (dispositionCopy Set.empty (substituteType substitution parameter.Type))))
                            |> List.map (fun (index, dispositions) ->
                                index,
                                dispositions
                                |> List.map (function
                                    | Transferred typeId -> Transferred(substituteType substitution typeId)
                                    | EnvironmentDischarged typeId ->
                                        EnvironmentDischarged(substituteType substitution typeId)
                                    | Discharged target -> Discharged(substituteFunction substitution target)
                                    | Committed target -> Committed(substituteFunction substitution target)
                                    | Invoked typeId -> Invoked(substituteType substitution typeId)
                                    | Returned -> Returned))
                          ResultType = substituteType substitution template.Function.ResultType
                          FailureType = template.Function.FailureType |> Option.map (substituteType substitution)
                          Blocks =
                            template.Function.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions = block.Instructions |> List.map instruction
                                    Terminator = block.Terminator |> Option.map terminator }) }

                    let mutableLocals =
                        materialized.Blocks
                        |> List.collect _.Instructions
                        |> List.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofList

                    let inferred =
                        if not (RelationDescriptor.relations materialized.Relations).IsEmpty then
                            None
                        else
                            infer
                                builtins
                                concreteTypes
                                (body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)
                                mutableLocals
                                (fun _ -> None)
                                false
                                materialized
                            |> Option.bind (RelationDescriptor.create >> Result.toOption)

                    inferred
                    |> Option.map (fun relations ->
                        { materialized with
                            Relations = relations })
                    |> Option.defaultValue materialized
                    |> Some))

    let internal inferMaterializedRelations
        builtins
        typeDefinitions
        (body: UncheckedMir)
        (materialized: MirFunction list)
        =
        let pinned =
            materialized
            |> List.choose (fun function' ->
                if (RelationDescriptor.relations function'.Relations).IsEmpty then
                    None
                else
                    Some function'.FunctionId)
            |> Set.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, method')))
            |> Map.ofList

        let importedFunctions =
            body.ImportedFunctions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let inferPass (current: MirFunction list) =
            let functions =
                body.Functions @ current
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            current
            |> List.map (fun function' ->
                if Set.contains function'.FunctionId pinned then
                    function'
                else
                    let blocks =
                        function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                    let call target arguments =
                        Map.tryFind target functions
                        |> Option.map (fun callee ->
                            callee.HasReceiver, callee.ResultType, callee.Relations, arguments)
                        |> Option.orElseWith (fun () ->
                            Map.tryFind target importedFunctions
                            |> Option.map (fun callee ->
                                callee.HasReceiver, callee.ResultType, callee.Relations, arguments))

                    let interfaceCall interfaceId target arguments =
                        match Map.tryFind target interfaceMethods with
                        | Some(owner, method') when owner = interfaceId ->
                            Some(method'.HasReceiver, method'.ResultType, method'.Relations, arguments)
                        | _ -> None

                    let terminatorCall =
                        function
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> call target arguments
                        | Some(MirInterfaceInvoke(_, interfaceId, target, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, interfaceId, target, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, interfaceId, target, arguments, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, target, arguments, _, _, _, _)) ->
                            interfaceCall interfaceId target arguments
                        | _ -> None

                    let resolveCall (value: MirValue) =
                        match value.Kind with
                        | MirCall(target, arguments) -> call target arguments
                        | MirInterfaceCall(_, interfaceId, target, arguments, interfaceArguments) ->
                            interfaceCall interfaceId target arguments
                        | MirInvokeSuccess predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.bind (fun block -> terminatorCall block.Terminator)
                        | _ -> None

                    let mutableLocals =
                        function'.Blocks
                        |> List.collect _.Instructions
                        |> List.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofList

                    infer
                        builtins
                        typeDefinitions
                        (body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)
                        mutableLocals
                        resolveCall
                        true
                        function'
                    |> Option.bind (RelationDescriptor.create >> Result.toOption)
                    |> Option.map (fun relations -> { function' with Relations = relations })
                    |> Option.defaultValue function')

        let mutable inferred = materialized
        let mutable changed = true

        let passLimit =
            max
                1
                (materialized.Length
                 * (materialized |> List.sumBy (fun function' -> function'.Parameters.Length + 1))
                 + 1)

        let mutable passes = 0

        while changed && passes <= passLimit do
            passes <- passes + 1
            let next = inferPass inferred
            changed <- next <> inferred
            inferred <- next

        if changed then materialized else inferred

    let internal verifyUnchecked
        (expectedPhase: MirPhase)
        (builtins: BuiltinTypes)
        (concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>)
        (concurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (body: UncheckedMir)
        =
        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let verifyCleanupFlow (function': MirFunction) =
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let incoming =
                Dictionary<BlockId, (CleanupId * MirCleanupAction) list * Set<LocalId>>()

            let queue = Queue<BlockId>()
            let registrations = HashSet<CleanupId>()
            let protectedAtExit = Dictionary<BlockId, Set<LocalId>>()
            let mutable problem = None

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | MirRegisterCleanup(cleanupId, action) when
                        expectedPhase <> Primitive && expectedPhase <> CodegenReady
                        ->
                        if not (registrations.Add cleanupId) then
                            problem <- Some "MIR048 invalid cleanup registration"
                    | MirRunCleanups cleanupIds when expectedPhase <> Primitive && expectedPhase <> CodegenReady ->
                        if cleanupIds.IsEmpty then
                            problem <- Some "MIR049 invalid cleanup run"
                    | MirRegisterCleanup _
                    | MirRunCleanups _ -> problem <- Some "MIR050 semantic cleanup reached primitive MIR"
                    | _ -> ()

            let merge target stack cleaned =
                if blocks.ContainsKey target then
                    match incoming.TryGetValue target with
                    | true, (knownStack, _) when knownStack <> stack -> problem <- Some "MIR049 defer stack mismatch"
                    | true, (knownStack, knownCleaned) ->
                        let merged = Set.union knownCleaned cleaned

                        if merged <> knownCleaned then
                            incoming[target] <- knownStack, merged
                            queue.Enqueue target
                    | _ ->
                        incoming[target] <- stack, cleaned
                        queue.Enqueue target

            let rec valueLocals (value: MirValue) =
                let many values = values |> List.collect valueLocals

                match value.Kind with
                | MirLoadLocal local -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _)
                | MirSumCase(_, _, values) -> many values
                | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirAwait nested
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> valueLocals nested
                | MirBinary(left, _, right) -> valueLocals left @ valueLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> valueLocals)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> valueLocals value
                | _ -> []

            let rec retiredLocals (value: MirValue) =
                let many values = values |> List.collect retiredLocals

                match value.Kind with
                | MirTransfer(true, _, { Kind = MirLoadLocal local })
                | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> [ local ]
                | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) })
                | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _)
                | MirSumCase(_, _, values) -> many values
                | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirAwait nested
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> retiredLocals nested
                | MirBinary(left, _, right) -> retiredLocals left @ retiredLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> retiredLocals)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> retiredLocals value
                | _ -> []

            let pinnedLocals stack =
                stack
                |> List.collect (fun (_, action) ->
                    match action with
                    | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                    | MirStaticCleanup _
                    | MirIntrinsicCleanup _
                    | MirCallableCleanup _
                    | MirStaticPlaceCleanup _
                    | MirIntrinsicPlaceCleanup _
                    | MirCallablePlaceCleanup _ -> [])
                |> Set.ofList

            let staticOwners stack =
                stack
                |> List.choose (function
                    | _, MirStaticCleanup(owner, _, _)
                    | _, MirIntrinsicCleanup(owner, _, _)
                    | _, MirCallableCleanup(owner, _) -> Some owner
                    | _, MirStaticPlaceCleanup(place, _)
                    | _, MirIntrinsicPlaceCleanup(place, _)
                    | _, MirCallablePlaceCleanup place -> Some place.Root
                    | _ -> None)
                |> Set.ofList

            let dischargedOwners stack =
                stack
                |> List.collect (fun (_, action) ->
                    match action with
                    | MirStaticCleanup(owner, _, _)
                    | MirIntrinsicCleanup(owner, _, _)
                    | MirCallableCleanup(owner, _) -> [ owner ]
                    | MirStaticPlaceCleanup(place, _)
                    | MirIntrinsicPlaceCleanup(place, _)
                    | MirCallablePlaceCleanup place -> [ place.Root ]
                    | MirDeferredThunk(_, captures) ->
                        captures
                        |> List.choose (fun (local, mode, _, _) -> if mode = Take then Some local else None))
                |> Set.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let rec copyType visiting typeId =
                if
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                then
                    true
                elif Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
                    | Some array, _ -> array.Length = 0UL || copyType (Set.add typeId visiting) array.ElementTypeId
                    | None, Some definition ->
                        match definition.Kind with
                        | MirBox _
                        | MirList _
                        | MirSmallList _
                        | MirErasedInterface _ -> false
                        | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                        | _ ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.forall (fun field -> copyType (Set.add typeId visiting) field.Type)
                    | _ -> false

            let disarm stack cleanupId mode retires (passed: MirValue) =
                match mode, retires, passed.Kind with
                | Take, true, MirLoadLocal owner ->
                    match stack |> List.tryFind (fun (id, _) -> id = cleanupId) with
                    | Some(_, MirStaticCleanup(expectedOwner, ownerType, _))
                    | Some(_, MirIntrinsicCleanup(expectedOwner, ownerType, _))
                    | Some(_, MirCallableCleanup(expectedOwner, ownerType)) when
                        expectedOwner = owner && ownerType = passed.Type
                        ->
                        stack |> List.filter (fun (id, _) -> id <> cleanupId)
                    | _ ->
                        problem <- Some "MIR052 invalid cleanup disarm"
                        stack
                | Take,
                  true,
                  MirField({ Kind = MirLoadLocal owner
                             Type = ownerType },
                           field) ->
                    let exactSingleField =
                        Map.tryFind ownerType typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun candidate -> candidate.FieldId = field)
                            |> Option.exists (fun selected ->
                                selected.Type = passed.Type
                                && (definition.Fields
                                    |> List.filter (fun candidate -> candidate.FieldId <> field)
                                    |> List.forall (fun candidate -> copyType Set.empty candidate.Type))))

                    match stack |> List.tryFind (fun (id, _) -> id = cleanupId) with
                    | Some(_, MirStaticCleanup(expectedOwner, expectedType, _))
                    | Some(_, MirIntrinsicCleanup(expectedOwner, expectedType, _))
                    | Some(_, MirCallableCleanup(expectedOwner, expectedType)) when
                        exactSingleField && expectedOwner = owner && expectedType = ownerType
                        ->
                        stack |> List.filter (fun (id, _) -> id <> cleanupId)
                    | _ ->
                        problem <- Some "MIR052 invalid cleanup disarm"
                        stack
                | _ ->
                    problem <- Some "MIR052 invalid cleanup disarm"
                    stack

            let rec evaluateValue stack (value: MirValue) =
                let evaluateMany values = values |> List.fold evaluateValue stack

                match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments, _) -> evaluateArguments stack arguments
                | MirTransfer(retires, cleanup, nested) ->
                    let stack = evaluateValue stack nested

                    match cleanup with
                    | Some cleanupId -> disarm stack cleanupId Take retires nested
                    | None -> stack
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirAwait nested -> evaluateValue stack nested
                | MirPass(_, _, _, Some _, _) ->
                    problem <- Some "MIR052 cleanup disarm outside call entry"
                    stack
                | MirPass(_, _, _, None, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> evaluateValue stack nested
                | MirSumCase(_, _, values) -> evaluateMany values
                | MirClosedThunk(_, captures, _, _, _) -> evaluateArguments stack (captures |> List.map snd)
                | MirBinary(left, _, right) -> evaluateValue (evaluateValue stack left) right
                | MirProduct(_, fields) -> fields |> List.map snd |> List.fold evaluateValue stack
                | MirFixedArrayValue values -> values |> List.fold evaluateValue stack
                | MirFixedArrayRepeat(value, _) -> evaluateValue stack value
                | _ -> stack

            and evaluateArguments stack arguments =
                arguments
                |> List.fold
                    (fun stack argument ->
                        match argument.Kind with
                        | MirPass(_, mode, retires, cleanup, passed) ->
                            let nestedCleanup =
                                match passed.Kind with
                                | MirTransfer(true, nested, _) -> nested
                                | _ -> None

                            let stack = evaluateValue stack passed

                            match cleanup with
                            | Some cleanupId when nestedCleanup <> Some cleanupId ->
                                disarm stack cleanupId mode retires passed
                            | None -> stack
                            | Some _ -> stack
                        | _ ->
                            problem <- Some "MIR019 cleanup-flow call argument has no passing form"
                            stack)
                    stack

            let evaluateInstruction stack =
                function
                | MirStoreLocal(_, value)
                | MirStoreField(_, _, value)
                | MirEvaluate value -> evaluateValue stack value
                | _ -> stack

            let evaluateTerminator stack =
                function
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) ->
                    evaluateArguments stack arguments
                | Some(MirBoxCreate(_, boxType, arguments, _, _))
                | Some(MirSystemBoxAllocate(_, boxType, arguments, _, _)) ->
                    match arguments with
                    | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                        evaluateValue (evaluateArguments stack [ count; allocator; discharge ]) initialize
                    | _ -> evaluateArguments stack arguments
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                    evaluateValue (evaluateValue stack receiver) additional
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    evaluateValue (evaluateValue (evaluateValue stack receiver) index) value
                | Some(MirCheckedBinary(left, _, right, _, _, _)) -> evaluateValue (evaluateValue stack left) right
                | Some(MirCheckedRefCount(_, operand, _, _, _)) -> evaluateValue stack operand
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> evaluateValue stack value
                | _ -> stack

            let instructionRetirements =
                function
                | MirStoreLocal(_, value)
                | MirStoreField(_, _, value)
                | MirEvaluate value -> retiredLocals value
                | MirRetireLocal(local, _) -> [ local ]
                | _ -> []

            let terminatorRetirements =
                function
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> retiredLocals value
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
                | Some(MirBoxCreate(_, _, arguments, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments |> List.collect retiredLocals
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                    [ receiver; additional ] |> List.collect retiredLocals
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    [ receiver; index; value ] |> List.collect retiredLocals
                | Some(MirCheckedBinary(left, _, right, _, _, _)) -> [ left; right ] |> List.collect retiredLocals
                | Some(MirCheckedRefCount(_, operand, _, _, _)) -> retiredLocals operand
                | _ -> []

            let drain () =
                while queue.Count > 0 && problem.IsNone do
                    let block = blocks[queue.Dequeue()]
                    let initialStack, initialCleaned = incoming[block.Id]
                    let mutable stack = initialStack
                    let mutable cleaned = initialCleaned

                    for instruction in block.Instructions do
                        if problem.IsNone then
                            let used =
                                match instruction with
                                | MirStoreLocal(_, value)
                                | MirEvaluate value -> valueLocals value
                                | MirStoreField(local, _, value) -> local :: valueLocals value
                                | _ -> []

                            if used |> List.exists cleaned.Contains then
                                problem <- Some "MIR052 cleaned owner is used"

                            let before = stack
                            stack <- evaluateInstruction stack instruction

                            if instructionRetirements instruction |> List.exists (pinnedLocals before).Contains then
                                problem <- Some "MIR051 active defer local is retired"

                            if instructionRetirements instruction |> List.exists (staticOwners stack).Contains then
                                problem <- Some "MIR052 active cleanup owner is retired without disarm"

                            if
                                match instruction with
                                | MirStoreLocal(_, { Kind = MirUnary(MirSharedRetain, _) })
                                | MirStoreLocal(_, { Kind = MirUnary(MirSharedDowngrade, _) })
                                | MirStoreLocal(_, { Kind = MirUnary(MirWeakUpgrade, _) }) -> false
                                | MirStoreLocal(target, value) ->
                                    valueLocals value
                                    |> List.exists (fun source ->
                                        source <> target
                                        && (stack
                                            |> List.exists (function
                                                | _, MirStaticCleanup(owner, ownerType, _)
                                                | _, MirIntrinsicCleanup(owner, ownerType, _) ->
                                                    owner = source && ownerType = value.Type
                                                | _ -> false)))
                                | _ -> false
                            then
                                problem <- Some "MIR052 active cleanup owner escapes into storage"

                            match instruction with
                            | MirStoreLocal(local, _) when (staticOwners before).Contains local ->
                                problem <- Some "MIR052 active cleanup owner is overwritten"
                            | MirStoreLocal(local, _) -> cleaned <- Set.remove local cleaned
                            | MirRegisterCleanup(_, MirStaticCleanup(owner, _, _))
                            | MirRegisterCleanup(_, MirIntrinsicCleanup(owner, _, _)) when
                                (staticOwners stack).Contains owner || cleaned.Contains owner
                                ->
                                problem <- Some "MIR052 duplicate cleanup owner"
                            | MirRegisterCleanup(_, MirCallableCleanup(owner, _)) when
                                (staticOwners stack).Contains owner || cleaned.Contains owner
                                ->
                                problem <- Some "MIR052 duplicate cleanup owner"
                            | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                            | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                                let mutable disarmed = Set.empty<CleanupId>

                                for cleanupId in cleanupIds do
                                    if disarmed.Contains cleanupId then
                                        disarmed <- Set.remove cleanupId disarmed
                                    else
                                        match stack with
                                        | (registered, action) :: rest when registered = cleanupId ->
                                            stack <- rest

                                            match action with
                                            | MirStaticCleanup(owner, _, _)
                                            | MirIntrinsicCleanup(owner, _, _)
                                            | MirCallableCleanup(owner, _) -> cleaned <- Set.add owner cleaned
                                            | MirStaticPlaceCleanup(place, _)
                                            | MirIntrinsicPlaceCleanup(place, _)
                                            | MirCallablePlaceCleanup place -> cleaned <- Set.add place.Root cleaned
                                            | MirDeferredThunk(_, captures) ->
                                                for local, mode, typeId, captureCleanup in captures do
                                                    if mode = Take then
                                                        cleaned <- Set.add local cleaned

                                                    match captureCleanup with
                                                    | Some captured ->
                                                        match stack |> List.tryFind (fst >> (=) captured) with
                                                        | Some(_, MirStaticCleanup(owner, ownerType, _))
                                                        | Some(_, MirIntrinsicCleanup(owner, ownerType, _))
                                                        | Some(_, MirCallableCleanup(owner, ownerType)) when
                                                            owner = local && ownerType = typeId && mode = Take
                                                            ->
                                                            stack <-
                                                                disarm
                                                                    stack
                                                                    captured
                                                                    mode
                                                                    true
                                                                    { Kind = MirLoadLocal local
                                                                      Type = typeId }

                                                            cleaned <- Set.add owner cleaned
                                                            disarmed <- Set.add captured disarmed
                                                        | _ -> problem <- Some "MIR052 invalid deferred cleanup disarm"
                                                    | None -> ()
                                        | _ -> problem <- Some "MIR049 defer run is not exact LIFO"
                            | MirRunCleanups cleanupIds ->
                                problem <-
                                    Some
                                        $"MIR049 cleanup run exceeds active stack in bb{BlockId.value block.Id}: requested %A{cleanupIds}, active %A{stack |> List.map fst}"
                            | _ -> ()

                    if problem.IsNone then
                        let used =
                            match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueLocals value
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.collect valueLocals
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                [ receiver; additional ] |> List.collect valueLocals
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                [ receiver; index; value ] |> List.collect valueLocals
                            | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                                [ left; right ] |> List.collect valueLocals
                            | Some(MirCheckedRefCount(_, operand, _, _, _)) -> valueLocals operand
                            | _ -> []

                        if used |> List.exists cleaned.Contains then
                            problem <- Some "MIR052 cleaned owner is used"

                        let before = stack
                        stack <- evaluateTerminator stack block.Terminator

                        if
                            terminatorRetirements block.Terminator
                            |> List.exists (pinnedLocals before).Contains
                        then
                            problem <- Some "MIR051 active defer local is retired"

                        if
                            terminatorRetirements block.Terminator
                            |> List.exists (staticOwners stack).Contains
                        then
                            problem <- Some "MIR052 active cleanup owner is retired without disarm"

                        protectedAtExit[block.Id] <- dischargedOwners stack

                        let successors =
                            match block.Terminator with
                            | Some(MirInvoke(_, _, success, failure))
                            | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirListReserve(_, _, success, failure))
                            | Some(MirSystemListReserve(_, _, success, failure))
                            | Some(MirSmallListAdd(_, _, success, failure))
                            | Some(MirSmallListSet(_, _, _, success, failure))
                            | Some(MirCheckedBinary(_, _, _, _, success, failure))
                            | Some(MirCheckedRefCount(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, interfaceArguments)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, _)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirInterfaceInvokeFailurePanic(_,
                                                                  _,
                                                                  _,
                                                                  _,
                                                                  success,
                                                                  failure,
                                                                  panic,
                                                                  interfaceArguments)) -> [ success; failure; panic ]
                            | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                                success :: (failure |> Option.toList) @ (panic |> Option.toList)
                            | Some(MirGoto target) -> [ target ]
                            | Some(MirReturn _) when not stack.IsEmpty ->
                                problem <- Some "MIR049 return bypasses active defer"
                                []
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack cleaned)

            if problem.IsNone then
                incoming[function'.Blocks.Head.Id] <- [], Set.empty
                queue.Enqueue function'.Blocks.Head.Id
                drain ()

            for block in function'.Blocks do
                if problem.IsNone && not (incoming.ContainsKey block.Id) then
                    incoming[block.Id] <- [], Set.empty
                    queue.Enqueue block.Id
                    drain ()

            match problem with
            | Some value -> Error value
            | None -> protectedAtExit |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq |> Ok

        if body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" then
            Error "MIR008 module has no name"
        elif body.Functions.IsEmpty && expectedPhase <> SemanticGeneric then
            Ok body
        else
            let effectiveTypes =
                if expectedPhase = SemanticGeneric then
                    body.Types @ materializeApplications builtins false body
                else
                    body.Types

            let effectiveTypeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let effectiveFunctions =
                if expectedPhase = SemanticGeneric then
                    let applications =
                        materializeFunctions builtins false body
                        |> inferMaterializedRelations
                            builtins
                            (effectiveTypes |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                            body

                    body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications
                else
                    body.Functions

            let driveTemplateArities =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template.Parameters.Length)
                |> Map.ofList

            let driveGenericArities =
                body.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application.Arguments.Length)
                |> List.fold (fun arities (functionId, arity) -> Map.add functionId arity arities) driveTemplateArities

            let validDriveExecutionContract (function': MirFunction) =
                let definition typeId =
                    Map.tryFind typeId effectiveTypeDefinitions

                let opaque typeId =
                    definition typeId
                    |> Option.bind (fun value ->
                        match value.Kind, value.Cases with
                        | MirOpaque representation, [] when value.Fields |> List.map _.Type = [ representation ] ->
                            Some(representation, [])
                        | _ -> None)

                let fields typeId kind =
                    definition typeId
                    |> Option.bind (fun value ->
                        if value.Kind = kind && value.Cases.IsEmpty then
                            Some(value.Fields |> List.map _.Type)
                        else
                            None)

                let cases typeId kind =
                    definition typeId
                    |> Option.bind (fun value ->
                        if value.Kind = kind && value.Fields.IsEmpty then
                            Some(value.Cases |> List.map (fun case' -> case'.Fields |> List.map _.Type))
                        else
                            None)

                let callable typeId =
                    definition typeId
                    |> Option.bind (fun value ->
                        match value.Kind, value.Fields, value.Cases with
                        | MirCallable contract, [], [] ->
                            Some
                                { UnsafeCallerObligation = contract.UnsafeCallerObligation
                                  Scoped = contract.Scoped
                                  Escaping = contract.Escaping
                                  NoAlloc = contract.NoAlloc
                                  NonBlocking = contract.NonBlocking
                                  Effects = contract.Effects
                                  Blocking = contract.Blocking
                                  NoPanic = contract.NoPanic
                                  NoTrap = contract.NoTrap
                                  Invocation = contract.Invocation
                                  ParameterModes = contract.ParameterModes
                                  ParameterTypes = contract.ParameterTypes
                                  ResultType = contract.ResultType
                                  FailureType = contract.FailureType
                                  Execution = contract.Execution }
                        | _ -> None)

                let genericArity =
                    Map.tryFind function'.FunctionId driveGenericArities
                    |> Option.defaultValue (if expectedPhase = SemanticGeneric then 0 else 3)

                let header =
                    { GenericArity = genericArity
                      OwnerType = function'.OwnerTypeId
                      IsCleanup = function'.IsCleanup
                      HasReceiver = function'.HasReceiver
                      UnsafeCallerObligation = function'.UnsafeCallerObligation
                      CExported = body.CExports |> List.exists (fst >> (=) function'.FunctionId)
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

                match function'.Parameters, function'.FailureType with
                | [ config; runtime; bodyCallable; dischargeCallable; _ ], Some failureType ->
                    let configRepresentation, configFields =
                        opaque config.Type |> Option.map fst, opaque config.Type |> Option.map snd

                    let runtimeRepresentation, runtimeFields =
                        opaque runtime.Type |> Option.map fst, opaque runtime.Type |> Option.map snd

                    let failureCases = cases failureType MirUnion

                    let capacityCases =
                        failureCases
                        |> Option.bind (List.tryItem 2)
                        |> Option.bind List.tryHead
                        |> Option.bind (fun capacity -> cases capacity MirEnum)

                    CompilerPrimitiveContract.validDriveExecutionStructure
                        { Header = header
                          AllocatorIdentity = builtins.Allocator
                          AllocErrorIdentity = builtins.AllocError
                          I32Identity = builtins.I32
                          USizeIdentity = builtins.USize
                          UnitIdentity = builtins.Unit
                          ConfigRepresentation = configRepresentation
                          ConfigFields = configFields
                          ConfigStorageFields =
                            configRepresentation |> Option.bind (fun storage -> fields storage MirStruct)
                          RuntimeRepresentation = runtimeRepresentation
                          RuntimeFields = runtimeFields
                          FailureCasePayloads = failureCases
                          CapacityCasePayloads = capacityCases
                          BodyCallable = callable bodyCallable.Type
                          DischargeCallable = callable dischargeCallable.Type
                          InvokedFailureParameterType =
                            match function'.TakeFailureDispositions with
                            | [ 2, [ Invoked typeId ] ] -> Some typeId
                            | _ -> None
                          BodyExecutionValid =
                            callable bodyCallable.Type
                            |> Option.exists (fun contract ->
                                match expectedPhase with
                                | SemanticGeneric
                                | Instantiated -> contract.Execution = Selectable
                                | Specialized
                                | Primitive
                                | CodegenReady -> contract.Execution <> Selectable) }
                | _ -> false

            let invalidDriveExecutionContract =
                effectiveFunctions
                |> List.exists (fun function' ->
                    function'.CompilerPrimitive = Some DriveExecution
                    && not (validDriveExecutionContract function'))

            let retirementFixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let rec retirementCopy visiting typeId =
                if
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                then
                    true
                elif Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId effectiveTypeDefinitions with
                    | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ }
                    | Some { Kind = MirErasedInterface _ } -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> retirementCopy (Set.add typeId visiting) field.Type)
                    | None when retirementFixedArrays.ContainsKey typeId ->
                        let array = retirementFixedArrays[typeId]

                        array.Length = 0UL
                        || retirementCopy (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let rec validTransferValue allowTransfer (value: MirValue) =
                let all allow values =
                    values |> List.forall (validTransferValue allow)

                let rec containsTransfer (value: MirValue) =
                    let many values = values |> List.exists containsTransfer

                    match value.Kind with
                    | MirTransfer _
                    | MirPass(_, Take, true, _, _) -> true
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> containsTransfer nested
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirSumCase(_, _, values) -> many values
                    | MirBinary(left, _, right) -> containsTransfer left || containsTransfer right
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
                    | MirFixedArrayValue values -> values |> List.exists containsTransfer
                    | MirFixedArrayRepeat(value, _) -> containsTransfer value
                    | _ -> false

                let rec mayExit (value: MirValue) =
                    let many values = values |> List.exists mayExit

                    match value.Kind with
                    | MirCall _
                    | MirInterfaceCall _ -> true
                    | MirBinary(_, (MirAdd | MirSubtract | MirMultiply | MirDivide | MirRemainder), _) -> true
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> mayExit nested
                    | MirBinary(left, _, right) -> mayExit left || mayExit right
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> mayExit)
                    | MirFixedArrayValue values -> values |> List.exists mayExit
                    | MirFixedArrayRepeat(value, _) -> mayExit value
                    | MirSumCase(_, _, values) -> many values
                    | _ -> false

                let ordered (values: MirValue list) =
                    values
                    |> List.mapi (fun index value ->
                        not (containsTransfer value)
                        || (values
                            |> List.mapi (fun otherIndex other -> otherIndex, other)
                            |> List.forall (fun (otherIndex, other) -> otherIndex = index || not (mayExit other))))
                    |> List.forall id

                match value.Kind with
                | MirTransfer(retires, cleanup, nested) ->
                    allowTransfer
                    && nested.Type = value.Type
                    && (match retires, cleanup, nested.Kind with
                        | true, _, MirLoadLocal _ -> true
                        | true, _, MirField _ -> true
                        | true, _, MirCasePayload _ -> true
                        | false, None, _ -> true
                        | _ -> false)
                    && validTransferValue false nested
                | MirOpaquePack(_, nested) -> validTransferValue allowTransfer nested
                | MirErasedPack(_, _, nested) -> validTransferValue false nested
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _) -> ordered values && all false values
                | MirSumCase(_, _, values) -> ordered values && all true values
                | MirUnary((MirListIntoIter | MirListDischargeRemaining | MirSmallListIntoIter | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease | MirCallableDischarge | MirThreadSpawn _ | MirThreadJoin _),
                           nested) -> validTransferValue true nested
                | MirBinary(left, MirFixedArrayIntoIter, right) ->
                    validTransferValue true left && validTransferValue false right
                | MirBinary(left, (MirScopeSpawn _ | MirThreadScopeSpawn _), right) ->
                    validTransferValue false left && validTransferValue true right
                | MirPass(_, Take, _, _, nested) -> validTransferValue true nested
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> validTransferValue false nested
                | MirBinary(left, MirListAddReserved, right) ->
                    validTransferValue false left && validTransferValue true right
                | MirBinary(left, _, right) -> validTransferValue false left && validTransferValue false right
                | MirProduct(_, fields) ->
                    let values = fields |> List.map snd
                    ordered values && List.forall (validTransferValue true) values
                | MirFixedArrayValue values -> ordered values && List.forall (validTransferValue true) values
                | MirFixedArrayRepeat(value, _) -> validTransferValue false value
                | _ -> true

            let exactCleanupOwners =
                [ yield!
                      effectiveFunctions
                      |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None)
                  yield!
                      body.ImportedFunctions
                      |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None) ]
                |> Set.ofList

            let rec projectionPath local ownerType (value: MirValue) =
                match value.Kind with
                | MirLoadLocal owner when owner = local && value.Type = ownerType -> Some []
                | MirTransfer(true, None, nested) -> projectionPath local ownerType nested
                | MirField(receiver, field) ->
                    projectionPath local ownerType receiver
                    |> Option.bind (fun path ->
                        Map.tryFind receiver.Type effectiveTypeDefinitions
                        |> Option.bind (fun definition ->
                            definition.Fields
                            |> List.tryFind (fun candidate ->
                                candidate.FieldId = field && candidate.Type = value.Type))
                        |> Option.map (fun _ -> path @ [ Choice1Of2 field ]))
                | MirCasePayload(receiver, caseId, field) ->
                    projectionPath local ownerType receiver
                    |> Option.bind (fun path ->
                        Map.tryFind receiver.Type effectiveTypeDefinitions
                        |> Option.bind (fun definition ->
                            definition.Cases
                            |> List.tryFind (fun candidate -> candidate.CaseId = caseId)
                            |> Option.bind (fun case ->
                                case.Fields
                                |> List.tryFind (fun candidate ->
                                    candidate.FieldId = field && candidate.Type = value.Type)))
                        |> Option.map (fun _ -> path @ [ Choice2Of2(caseId, field) ]))
                | _ -> None

            let rec replaceLocalRoot source target (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local when local = source ->
                    Some
                        { value with
                            Kind = MirLoadLocal target }
                | MirField(receiver, field) ->
                    replaceLocalRoot source target receiver
                    |> Option.map (fun replaced ->
                        { value with
                            Kind = MirField(replaced, field) })
                | MirCasePayload(receiver, caseId, field) ->
                    replaceLocalRoot source target receiver
                    |> Option.map (fun replaced ->
                        { value with
                            Kind = MirCasePayload(replaced, caseId, field) })
                | _ -> None

            let caseHasOnlyCopyFields receiverType caseId =
                Map.tryFind receiverType effectiveTypeDefinitions
                |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                |> Option.exists (fun case ->
                    case.Fields |> List.forall (fun field -> retirementCopy Set.empty field.Type))

            let rec exactRetirementCover (function': MirFunction) allowRootCleanup ownerType paths =
                let definition = Map.tryFind ownerType effectiveTypeDefinitions

                let cleanupSafe =
                    not (exactCleanupOwners.Contains ownerType)
                    || (allowRootCleanup
                        && function'.IsCleanup
                        && function'.OwnerTypeId = Some ownerType)

                if paths = [ [] ] then
                    definition.IsNone || cleanupSafe
                else
                    match definition with
                    | Some definition when cleanupSafe ->
                        let exactFields select (fields: MirFieldDefinition list) =
                            not fields.IsEmpty
                            && fields
                               |> List.forall (fun field ->
                                   let tails = paths |> List.choose (select field)

                                   match tails with
                                   | [ [] ] -> true
                                   | [] -> retirementCopy Set.empty field.Type
                                   | _ when tails |> List.exists List.isEmpty -> false
                                   | _ -> exactRetirementCover function' false field.Type tails)

                        match definition.Kind with
                        | MirStruct
                        | MirTuple _ ->
                            exactFields
                                (fun field ->
                                    function
                                    | Choice1Of2 head :: tail when head = field.FieldId -> Some tail
                                    | _ -> None)
                                definition.Fields
                        | MirUnion ->
                            let caseHeads =
                                paths
                                |> List.choose (function
                                    | Choice2Of2(caseId, _) :: _ -> Some caseId
                                    | _ -> None)

                            match caseHeads |> List.distinct with
                            | [ caseId ] when caseHeads.Length = paths.Length ->
                                definition.Cases
                                |> List.tryFind (fun case -> case.CaseId = caseId)
                                |> Option.exists (fun case ->
                                    exactFields
                                        (fun field ->
                                            function
                                            | Choice2Of2(selected, head) :: tail when
                                                selected = caseId && head = field.FieldId
                                                ->
                                                Some tail
                                            | _ -> None)
                                        case.Fields)
                            | _ -> false
                        | _ -> false
                    | _ -> false

            let projectionPair (block: MirBlock) local ownerType index =
                match block.Instructions |> List.tryItem index, block.Instructions |> List.tryItem (index + 1) with
                | Some(MirDeclareLocal(target, false, targetType)), Some(MirStoreLocal(stored, value)) when
                    target = stored && targetType = value.Type
                    ->
                    projectionPath local ownerType value |> Option.map (fun path -> path, value)
                | _ -> None

            let aggregateRetirementShape (block: MirBlock) index local ownerType =
                let rec gather cursor projections =
                    if cursor < 2 then
                        cursor, projections
                    else
                        match projectionPair block local ownerType (cursor - 2) with
                        | Some projection -> gather (cursor - 2) (projection :: projections)
                        | None -> cursor, projections

                let start, projections = gather index []
                let paths = projections |> List.map fst

                let strictPrefix
                    (prefix: Choice<FieldId, CaseId * FieldId> list)
                    (path: Choice<FieldId, CaseId * FieldId> list)
                    =
                    prefix.Length < path.Length && List.take prefix.Length path = prefix

                if
                    paths.Length = (paths |> List.distinct |> List.length)
                    && (paths |> List.forall (List.isEmpty >> not))
                    && (paths
                        |> List.forall (fun path -> paths |> List.forall (fun other -> not (strictPrefix path other))))
                then
                    Some(start, projections)
                else
                    None

            let invalidTransferPlacement =
                effectiveFunctions
                |> List.exists (fun function' ->
                    function'.Blocks
                    |> List.exists (fun block ->
                        let validReturnSpill local value =
                            validTransferValue true value
                            && (match block.Terminator with
                                | Some(MirReturn { Kind = MirLoadLocal returned }) when returned = local -> true
                                | _ -> false)
                            && (block.Instructions
                                |> List.skipWhile (function
                                    | MirStoreLocal(stored, _) when stored = local -> false
                                    | _ -> true)
                                |> function
                                    | MirStoreLocal(stored, _) :: rest when stored = local ->
                                        rest
                                        |> List.forall (function
                                            | MirRunCleanups _ -> true
                                            | MirStorageReclaim _ -> true
                                            | _ -> false)
                                    | _ -> false)

                        let validPatternTransfer (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, None, ({ Kind = MirCasePayload _ } as payload)) ->
                                validTransferValue false payload
                            | _ -> false

                        let validExplicitLocalTransfer (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, _, _) -> validTransferValue true value
                            | _ -> false

                        let validMatchResultHandoff target (value: MirValue) =
                            match value.Kind, block.Terminator with
                            | MirTransfer(true, _, { Kind = MirLoadLocal source }), Some(MirGoto join) when
                                source <> target
                                ->
                                let incoming =
                                    function'.Blocks
                                    |> List.filter (fun predecessor -> predecessor.Terminator = Some(MirGoto join))

                                validTransferValue true value
                                && not incoming.IsEmpty
                                && (incoming
                                    |> List.forall (fun predecessor ->
                                        match predecessor.Instructions |> List.tryLast with
                                        | Some(MirStoreLocal(stored, candidate)) when stored = target ->
                                            match candidate.Kind with
                                            | MirTransfer(true, _, { Kind = MirLoadLocal candidateSource }) ->
                                                candidateSource <> target && validTransferValue true candidate
                                            | _ -> false
                                        | _ -> false))
                            | _ -> false

                        let validEmptyCaseDiscard (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, None, { Kind = MirLoadLocal local }) ->
                                function'.Blocks
                                |> List.exists (fun predecessor ->
                                    match predecessor.Terminator with
                                    | Some(MirBranch(condition, _, failure)) when failure = block.Id ->
                                        match condition.Kind with
                                        | MirCaseTest(subject, selectedCase) ->
                                            match subject.Kind with
                                            | MirLoadLocal tested when tested = local ->
                                                effectiveTypes
                                                |> List.tryFind (fun definition -> definition.TypeId = subject.Type)
                                                |> Option.exists (fun definition ->
                                                    definition.Cases
                                                    |> List.filter (fun case -> case.CaseId <> selectedCase)
                                                    |> List.forall (fun case -> case.Fields.IsEmpty))
                                            | _ -> false
                                        | _ -> false
                                    | _ -> false)
                            | _ -> false

                        let validProductRetirementInitializer (index: int) (local: LocalId) (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source <> local ->
                                let rec afterPairs cursor =
                                    match projectionPair block local value.Type cursor with
                                    | Some _ -> afterPairs (cursor + 2)
                                    | None -> cursor

                                let markerIndex = afterPairs (index + 1)

                                match block.Instructions |> List.tryItem markerIndex with
                                | Some(MirRetireLocal(retired, ownerType)) when
                                    expectedPhase <> CodegenReady && retired = local && ownerType = value.Type
                                    ->
                                    aggregateRetirementShape block markerIndex local ownerType
                                    |> Option.map fst
                                    |> (=) (Some(index + 1))
                                | Some(MirEvaluate { Kind = MirTransfer(true, None, { Kind = MirLoadLocal retired })
                                                     Type = ownerType }) when
                                    expectedPhase = CodegenReady && retired = local && ownerType = value.Type
                                    ->
                                    aggregateRetirementShape block markerIndex local ownerType
                                    |> Option.map fst
                                    |> (=) (Some(index + 1))
                                | _ -> false
                            | _ -> false

                        let validProductRetirementDiscard index (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, None, { Kind = MirLoadLocal local }) when expectedPhase = CodegenReady ->
                                aggregateRetirementShape block index local value.Type |> Option.isSome
                            | _ -> false

                        let rec storageRoot (value: MirValue) =
                            match value.Kind with
                            | MirLoadLocal local -> Some(local, value.Type)
                            | MirField(receiver, _)
                            | MirCasePayload(receiver, _, _) -> storageRoot receiver
                            | _ -> None

                        let rec hasRawOwnerConstituent (value: MirValue) =
                            let any values =
                                values |> List.exists hasRawOwnerConstituent

                            match value.Kind with
                            | MirTransfer(true, _, _)
                            | MirPass(_, Take, true, _, _) -> false
                            | MirLoadLocal _
                            | MirField _
                            | MirCasePayload _ -> not (retirementCopy Set.empty value.Type)
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested) -> hasRawOwnerConstituent nested
                            | MirProduct(_, fields) -> fields |> List.map snd |> any
                            | MirSumCase(_, _, values)
                            | MirFixedArrayValue values -> any values
                            | MirFixedArrayRepeat(nested, _) -> hasRawOwnerConstituent nested
                            | _ -> false

                        let rec containsRetiringTransfer (value: MirValue) =
                            let any values =
                                values |> List.exists containsRetiringTransfer

                            match value.Kind with
                            | MirTransfer(true, _, _)
                            | MirPass(_, Take, true, _, _) -> true
                            | MirTransfer(_, _, nested)
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirUnary(_, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> containsRetiringTransfer nested
                            | MirCall(_, values)
                            | MirInterfaceCall(_, _, _, values, _)
                            | MirSumCase(_, _, values) -> any values
                            | MirBinary(left, _, right) -> any [ left; right ]
                            | MirProduct(_, fields) -> fields |> List.map snd |> any
                            | MirFixedArrayValue values -> any values
                            | MirFixedArrayRepeat(nested, _) -> containsRetiringTransfer nested
                            | _ -> false

                        let validNestedOwnedTransfer value =
                            containsRetiringTransfer value
                            && not (hasRawOwnerConstituent value)
                            && validTransferValue true value

                        let validAggregateProjectionStore index (value: MirValue) =
                            match storageRoot value with
                            | Some(owner, ownerType) when index > 0 ->
                                let pairIndex = index - 1

                                match projectionPair block owner ownerType pairIndex with
                                | Some(_, projected) when projected = value ->
                                    let rec afterPairs cursor =
                                        match projectionPair block owner ownerType cursor with
                                        | Some _ -> afterPairs (cursor + 2)
                                        | None -> cursor

                                    let markerIndex = afterPairs pairIndex

                                    match block.Instructions |> List.tryItem markerIndex with
                                    | Some(MirRetireLocal(retired, typeId)) when
                                        expectedPhase <> CodegenReady && retired = owner && typeId = ownerType
                                        ->
                                        aggregateRetirementShape block markerIndex owner ownerType
                                        |> Option.exists (fun (start, _) -> start <= pairIndex)
                                    | Some(MirEvaluate { Kind = MirTransfer(true,
                                                                            None,
                                                                            { Kind = MirLoadLocal retired })
                                                         Type = typeId }) when
                                        expectedPhase = CodegenReady && retired = owner && typeId = ownerType
                                        ->
                                        aggregateRetirementShape block markerIndex owner ownerType
                                        |> Option.exists (fun (start, _) -> start <= pairIndex)
                                    | _ -> false
                                | _ -> false
                            | _ -> false

                        let invalid =
                            (block.Instructions
                             |> List.indexed
                             |> List.exists (fun (index, instruction) ->
                                 match instruction with
                                 | MirStoreLocal(local, value) ->
                                     let declaredLater =
                                         block.Instructions
                                         |> List.skip (index + 1)
                                         |> List.exists (function
                                             | MirDeclareLocal(declared, _, _) when declared = local -> true
                                             | _ -> false)

                                     declaredLater
                                     || not (
                                         (validTransferValue false value && not (hasRawOwnerConstituent value))
                                         || validExplicitLocalTransfer value
                                         || validNestedOwnedTransfer value
                                         || validAggregateProjectionStore index value
                                         || validMatchResultHandoff local value
                                         || validReturnSpill local value
                                         || validPatternTransfer value
                                         || validProductRetirementInitializer index local value
                                     )
                                 | MirStoreField(_, _, value) -> not (validTransferValue false value)
                                 | MirEvaluate value ->
                                     not (
                                         validTransferValue false value
                                         || validEmptyCaseDiscard value
                                         || validProductRetirementDiscard index value
                                     )
                                 | MirRetireLocal(local, ownerType) ->
                                     aggregateRetirementShape block index local ownerType |> Option.isNone
                                 | _ -> false))
                            || (match block.Terminator with
                                | Some(MirReturn value)
                                | Some(MirFail value) -> not (validTransferValue true value)
                                | Some(MirTryResult(value, _, _, _, _))
                                | Some(MirBranch(value, _, _)) -> not (validTransferValue false value)
                                | Some(MirInvoke(_, values, _, _))
                                | Some(MirInvokeNoPanic(_, values, _))
                                | Some(MirInvokePanic(_, values, _, _))
                                | Some(MirInvokeFailurePanic(_, values, _, _, _))
                                | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                                | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                                | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                                | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                                | Some(MirBoxCreate(_, _, values, _, _))
                                | Some(MirSystemBoxAllocate(_, _, values, _, _)) ->
                                    not (
                                        validTransferValue
                                            false
                                            { Kind = MirCall(function'.FunctionId, values)
                                              Type = builtins.Unit }
                                    )
                                | Some(MirListReserve(receiver, additional, _, _))
                                | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                                    not (validTransferValue false receiver && validTransferValue false additional)
                                | Some(MirSmallListAdd(receiver, added, _, _)) ->
                                    not (validTransferValue false receiver && validTransferValue true added)
                                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                    not (
                                        validTransferValue false receiver
                                        && validTransferValue false index
                                        && validTransferValue true value
                                    )
                                | _ -> false)

                        invalid))

            let invalidGenericMetadata =
                let validMapping expected mappings =
                    List.length mappings = List.length expected
                    && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                    && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

                let concreteTypes =
                    body.Types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let invalidConcreteApplications =
                    expectedPhase <> SemanticGeneric
                    && (body.TypeApplications
                        |> List.exists (fun application ->
                            Map.containsKey application.TypeId concreteTypes <> application.Concrete))

                let typeIdentities =
                    (body.Types |> List.map _.TypeId)
                    @ (body.TypeConstructors |> List.map _.TypeId)
                    @ (body.TypeApplications
                       |> List.choose (fun application ->
                           if expectedPhase = SemanticGeneric || not application.Concrete then
                               Some application.TypeId
                           else
                               None))
                    @ (body.TypeTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.FunctionTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.Conformances
                       |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                    @ (body.Interfaces
                       |> List.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map fst)
                               @ (interface'.Methods
                                  |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

                let opaqueTypeIdentities = body.OpaqueInterfaces |> List.map _.TypeId

                let invalidTypeIdentities =
                    let expectedIdentityCount =
                        let typeTemplateParameters =
                            body.TypeTemplates
                            |> List.map (fun template ->
                                template.Definition.TypeId, (template.Parameters |> List.map _.TypeId |> Set.ofList))
                            |> Map.ofList

                        let applicationTemplates =
                            body.TypeApplications
                            |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                            |> Map.ofList

                        let ownerParameters owner =
                            let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                            Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

                        let rec closedTargetsValue (value: MirValue) =
                            let many values =
                                values |> List.collect closedTargetsValue

                            match value.Kind with
                            | MirFunctionAddress target -> [ target ]
                            | MirClosedThunk(target, captures, _, _, _) ->
                                target :: (captures |> List.collect (snd >> closedTargetsValue))
                            | MirCall(target, values) -> target :: many values
                            | MirInterfaceCall(_, _, _, values, _)
                            | MirFixedArrayValue values
                            | MirSumCase(_, _, values) -> many values
                            | MirTransfer(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirUnary(_, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _)
                            | MirAwait nested
                            | MirFixedArrayRepeat(nested, _) -> closedTargetsValue nested
                            | MirBinary(left, _, right) -> many [ left; right ]
                            | MirProduct(_, fields) -> fields |> List.collect (snd >> closedTargetsValue)
                            | _ -> []

                        let deferredParents =
                            body.FunctionTemplates
                            |> List.collect (fun template ->
                                template.Function.Blocks
                                |> List.collect (fun block ->
                                    [ yield!
                                          block.Instructions
                                          |> List.collect (function
                                              | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> [ target ]
                                              | MirStoreLocal(_, value)
                                              | MirStoreField(_, _, value)
                                              | MirEvaluate value -> closedTargetsValue value
                                              | _ -> [])

                                      match block.Terminator with
                                      | Some(MirReturn value)
                                      | Some(MirFail value)
                                      | Some(MirBranch(value, _, _))
                                      | Some(MirTryResult(value, _, _, _, _)) -> yield! closedTargetsValue value
                                      | Some(MirInvoke(_, values, _, _))
                                      | Some(MirInvokeNoPanic(_, values, _))
                                      | Some(MirInvokePanic(_, values, _, _))
                                      | Some(MirInvokeFailurePanic(_, values, _, _, _))
                                      | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                                      | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                                      | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                                      | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                                      | Some(MirBoxCreate(_, _, values, _, _))
                                      | Some(MirSystemBoxAllocate(_, _, values, _, _)) ->
                                          yield! values |> List.collect closedTargetsValue
                                      | Some(MirListReserve(left, right, _, _))
                                      | Some(MirSystemListReserve(left, right, _, _))
                                      | Some(MirSmallListAdd(left, right, _, _))
                                      | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                                          yield! closedTargetsValue left
                                          yield! closedTargetsValue right
                                      | Some(MirCheckedRefCount(_, operand, _, _, _)) ->
                                          yield! closedTargetsValue operand
                                      | Some(MirSmallListSet(first, second, third, _, _)) ->
                                          yield! closedTargetsValue first
                                          yield! closedTargetsValue second
                                          yield! closedTargetsValue third
                                      | _ -> () ])
                                |> List.map (fun target ->
                                    target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                            |> List.groupBy fst
                            |> List.map (fun (target, parents) -> target, (parents |> List.map snd |> Set.unionMany))
                            |> Map.ofList

                        let conformanceParents =
                            body.Conformances
                            |> List.collect (fun conformance ->
                                conformance.MethodBindings
                                |> List.map (fun (_, implementation) ->
                                    implementation, (conformance.Parameters |> List.map _.TypeId |> Set.ofList)))
                            |> Map.ofList

                        let functionDeclarations =
                            body.FunctionTemplates
                            |> List.collect (fun template ->
                                let inherited =
                                    (template.Function.OwnerTypeId
                                     |> Option.map ownerParameters
                                     |> Option.defaultValue Set.empty)
                                    |> Set.union (
                                        Map.tryFind template.Function.FunctionId deferredParents
                                        |> Option.defaultValue Set.empty
                                    )
                                    |> Set.union (
                                        Map.tryFind template.Function.FunctionId conformanceParents
                                        |> Option.defaultValue Set.empty
                                    )

                                template.Parameters
                                |> List.map _.TypeId
                                |> List.filter (fun parameter -> not (inherited.Contains parameter)))

                        let genericDeclarations =
                            (body.TypeTemplates
                             |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                            @ functionDeclarations
                            @ (body.Conformances
                               |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                            @ (body.Interfaces
                               |> List.collect (fun interface' ->
                                   (interface'.Parameters |> List.map _.TypeId)
                                   @ (interface'.Methods
                                      |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))

                        body.Types.Length
                        + body.TypeConstructors.Length
                        + (body.TypeApplications
                           |> List.filter (fun application ->
                               expectedPhase = SemanticGeneric || not application.Concrete)
                           |> List.length)
                        + genericDeclarations.Length
                        + (body.Interfaces
                           |> List.sumBy (fun interface' -> 1 + interface'.AssociatedTypes.Length))

                    (typeIdentities |> Set.ofList |> Set.count) <> expectedIdentityCount
                    || (opaqueTypeIdentities |> Set.ofList |> Set.count) <> opaqueTypeIdentities.Length
                    || not (
                        Set.intersect (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)
                        |> Set.isEmpty
                    )
                    || ((typeIdentities @ opaqueTypeIdentities)
                        |> List.exists (fun typeId ->
                            typeId = builtins.I32
                            || typeId = builtins.I64
                            || typeId = builtins.U8
                            || typeId = builtins.U16
                            || typeId = builtins.U32
                            || typeId = builtins.USize
                            || typeId = builtins.Bool
                            || typeId = builtins.Unit
                            || typeId = builtins.StringView
                            || typeId = builtins.Allocator
                            || typeId = builtins.Box
                            || typeId = builtins.AllocError
                            || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                            || typeId = builtins.View
                            || typeId = builtins.MutView
                            || typeId = builtins.Span
                            || typeId = builtins.MutableSpan
                            || typeId = builtins.List))

                let typeTemplates =
                    body.TypeTemplates
                    |> List.map (fun template -> template.Definition.TypeId, template)
                    |> Map.ofList

                let functionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template -> template.Function.FunctionId, template)
                    |> Map.ofList

                let applicationTypes =
                    body.TypeApplications
                    |> List.map (fun application -> application.TypeId, application)
                    |> Map.ofList

                let generativeTypeDefinitions =
                    body.Types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let generativeFixedArrays =
                    body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

                let rec containsGenerativeTypeUnder substitutions needle visiting typeId =
                    let typeId = Map.tryFind typeId substitutions |> Option.defaultValue typeId

                    if typeId = needle then
                        true
                    elif Set.contains typeId visiting then
                        false
                    else
                        let visiting = Set.add typeId visiting
                        let contains = containsGenerativeTypeUnder substitutions needle visiting

                        let definitionContains =
                            Map.tryFind typeId generativeTypeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract ->
                                    [ yield! contract.ParameterTypes
                                      yield contract.ResultType
                                      yield! contract.FailureType |> Option.toList ]
                                    |> List.exists contains
                                | MirOpaque payload
                                | MirBox payload
                                | MirView payload
                                | MirMutView payload
                                | MirSpan payload
                                | MirMutableSpan payload
                                | MirList payload
                                | MirOwnedArray payload
                                | MirShared payload
                                | MirWeak payload
                                | MirAtomic payload
                                | MirRawPointer(_, payload) -> contains payload
                                | MirSmallList(payload, storage, _) -> contains payload || contains storage
                                | MirCFunctionPointer(_, parameters, result) ->
                                    contains result || (parameters |> List.exists contains)
                                | _ ->
                                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                    |> List.exists (fun field -> contains field.Type))

                        definitionContains
                        || (Map.tryFind typeId applicationTypes
                            |> Option.exists (fun application -> application.Arguments |> List.exists contains))
                        || (Map.tryFind typeId generativeFixedArrays
                            |> Option.exists (fun array -> contains array.ElementTypeId))

                let containsGenerativeType = containsGenerativeTypeUnder Map.empty

                let invalidGenerativeTemplate (template: MirFunctionTemplate) =
                    match template.GenerativeParameter with
                    | None -> template.Function.ConcurrencyPrimitive = Some RuntimeHostRun
                    | Some marker ->
                        let escapingCallableContainsMarker =
                            generativeTypeDefinitions
                            |> Map.exists (fun typeId definition ->
                                match definition.Kind with
                                | MirCallable contract when contract.Escaping ->
                                    containsGenerativeType marker Set.empty typeId
                                | MirCFunctionPointer _ -> containsGenerativeType marker Set.empty typeId
                                | _ -> false)

                        let markerCount =
                            template.Parameters
                            |> List.filter (fun parameter ->
                                parameter.TypeId = marker && parameter.Kind = ConcreteTypeKind)
                            |> List.length

                        let carriers =
                            template.Function.Parameters
                            |> List.filter (fun parameter ->
                                parameter.Role = Ordinary
                                && containsGenerativeType marker Set.empty parameter.Type)

                        let validSupport =
                            template.Function.Parameters
                            |> List.forall (fun parameter ->
                                not (containsGenerativeType marker Set.empty parameter.Type)
                                || parameter.Role = Ordinary
                                || (parameter.Role = UsingCapability && parameter.Mode = Look))

                        let supportSubjects =
                            template.Function.Parameters
                            |> List.choose (fun parameter ->
                                if parameter.Role = UsingCapability && parameter.Mode = Look then
                                    Some parameter.Type
                                else
                                    None)
                            |> Set.ofList

                        let validCarrierDisposition =
                            template.Function.Parameters
                            |> List.tryFindIndex (fun parameter ->
                                parameter.Role = Ordinary
                                && containsGenerativeType marker Set.empty parameter.Type)
                            |> Option.bind (fun index ->
                                template.Function.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                            |> Option.forall (fun (_, dispositions) ->
                                dispositions
                                |> List.forall (function
                                    | Discharged _
                                    | EnvironmentDischarged _
                                    | Committed _
                                    | Invoked _ -> true
                                    | Returned
                                    | Transferred _ -> false))

                        template.Function.ConcurrencyPrimitive <> Some RuntimeHostRun
                        || markerCount <> 1
                        || carriers.Length <> 1
                        || not validSupport
                        || not validCarrierDisposition
                        || escapingCallableContainsMarker
                        || (template.Function.OwnerTypeId
                            |> Option.exists (containsGenerativeType marker Set.empty))
                        || (carriers
                            |> List.exists (fun parameter ->
                                match Map.tryFind parameter.Type generativeTypeDefinitions with
                                | Some { Kind = MirCallable contract } ->
                                    parameter.Role <> Ordinary
                                    || parameter.Mode <> Take
                                    || not contract.Scoped
                                    || contract.Escaping
                                    || contract.Invocation <> Take
                                    || (contract.ParameterTypes
                                        |> List.exists (containsGenerativeType marker Set.empty)
                                        |> not)
                                    || containsGenerativeType marker Set.empty contract.ResultType
                                    || (contract.FailureType |> Option.exists (containsGenerativeType marker Set.empty))
                                | _ -> true))
                        || containsGenerativeType marker Set.empty template.Function.ResultType
                        || (template.Function.FailureType
                            |> Option.exists (containsGenerativeType marker Set.empty))
                        || (template.Constraints
                            |> List.exists (fun constraint' ->
                                (containsGenerativeType marker Set.empty constraint'.Subject
                                 || (constraint'.Arguments |> List.exists (containsGenerativeType marker Set.empty)))
                                && not (supportSubjects.Contains constraint'.Subject)))

                let scopedGenerativeTypes =
                    [ yield! body.FunctionApplications |> List.choose _.GenerativeDomain
                      yield! body.FunctionTemplates |> List.choose _.GenerativeParameter ]

                let generativeDomains = scopedGenerativeTypes |> List.distinct

                let occupiedGenerativeDomains =
                    Set.unionMany
                        [ typeIdentities |> Set.ofList
                          opaqueTypeIdentities |> Set.ofList
                          body.TypeApplications |> List.map _.TypeId |> Set.ofList
                          body.FixedArrays |> List.map _.TypeId |> Set.ofList
                          body.TypeConstructors |> List.map _.TypeId |> Set.ofList
                          body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList
                          BuiltinTypeIdentity.all
                          |> List.map (fst >> BuiltinTypes.id builtins)
                          |> Set.ofList ]

                let invalidEscapingGenerativeCallable =
                    generativeTypeDefinitions
                    |> Map.exists (fun typeId definition ->
                        match definition.Kind with
                        | MirCallable contract when contract.Escaping ->
                            generativeDomains
                            |> List.exists (fun domain -> containsGenerativeType domain Set.empty typeId)
                        | MirCFunctionPointer _ ->
                            generativeDomains
                            |> List.exists (fun domain -> containsGenerativeType domain Set.empty typeId)
                        | _ -> false)

                let invalidGenerativeCapture =
                    let containsForbidden substitutions typeId =
                        generativeDomains
                        |> List.exists (fun domain -> containsGenerativeTypeUnder substitutions domain Set.empty typeId)

                    let rec value substitutions (candidate: MirValue) =
                        let nestedValue = value substitutions
                        let many values = values |> List.exists nestedValue

                        let nested =
                            match candidate.Kind with
                            | MirCall(_, values)
                            | MirInterfaceCall(_, _, _, values, _)
                            | MirAtomicOperation(_, values)
                            | MirFixedArrayValue values
                            | MirSumCase(_, _, values) -> many values
                            | MirCallableCall(callable, values) -> many (callable :: values)
                            | MirClosedThunk(_, captures, _, _, _)
                            | MirProduct(_, captures) -> captures |> List.map snd |> many
                            | MirTransfer(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirUnary(_, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _)
                            | MirAwait nested
                            | MirFixedArrayRepeat(nested, _) -> nestedValue nested
                            | MirBinary(left, _, right) -> many [ left; right ]
                            | MirOpaquePack(implementer, nested)
                            | MirErasedPack(implementer, _, nested) ->
                                nestedValue nested || containsForbidden substitutions implementer
                            | _ -> false

                        nested
                        || (match candidate.Kind with
                            | MirClosedThunk(_, captures, _, _, _) ->
                                let canEscape =
                                    Map.tryFind candidate.Type generativeTypeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirCallable contract -> contract.Escaping
                                        | MirCFunctionPointer _ -> true
                                        | _ -> false)

                                canEscape
                                && (captures
                                    |> List.exists (fun (_, capture) -> containsForbidden substitutions capture.Type))
                            | _ -> false)

                    let instruction substitutions =
                        function
                        | MirStoreLocal(_, candidate)
                        | MirStoreField(_, _, candidate)
                        | MirEvaluate candidate -> value substitutions candidate
                        | _ -> false

                    let terminator substitutions =
                        let nestedValue = value substitutions
                        let many values = values |> List.exists nestedValue

                        function
                        | Some(MirReturn candidate)
                        | Some(MirFail candidate)
                        | Some(MirBranch(candidate, _, _))
                        | Some(MirTryResult(candidate, _, _, _, _)) -> nestedValue candidate
                        | Some(MirInvoke(_, values, _, _))
                        | Some(MirInvokeNoPanic(_, values, _))
                        | Some(MirInvokePanic(_, values, _, _))
                        | Some(MirInvokeFailurePanic(_, values, _, _, _))
                        | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                        | Some(MirBoxCreate(_, _, values, _, _))
                        | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> many values
                        | Some(MirCallableInvoke(callable, values, _, _, _)) -> many (callable :: values)
                        | Some(MirListReserve(left, right, _, _))
                        | Some(MirSystemListReserve(left, right, _, _))
                        | Some(MirSmallListAdd(left, right, _, _))
                        | Some(MirCheckedBinary(left, _, right, _, _, _)) -> many [ left; right ]
                        | Some(MirSmallListSet(first, second, third, _, _)) -> many [ first; second; third ]
                        | Some(MirCheckedRefCount(_, candidate, _, _, _)) -> nestedValue candidate
                        | _ -> false

                    let functionEscapes substitutions function' =
                        function'.Blocks
                        |> List.exists (fun block ->
                            (block.Instructions |> List.exists (instruction substitutions))
                            || terminator substitutions block.Terminator)

                    (body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                     |> List.exists (functionEscapes Map.empty))
                    || (body.FunctionApplications
                        |> List.exists (fun application ->
                            match Map.tryFind application.TemplateFunctionId functionTemplates with
                            | Some template when template.Parameters.Length = application.Arguments.Length ->
                                let substitutions =
                                    List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                                    |> Map.ofList

                                functionEscapes substitutions template.Function
                            | _ -> false))

                let interfaceMethodTemplates =
                    body.Interfaces
                    |> List.collect _.Methods
                    |> List.map (fun method' -> method'.FunctionId, method')
                    |> Map.ofList

                let rec isAllocatorImplementation visiting typeId =
                    if typeId = builtins.Allocator then
                        true
                    elif Set.contains typeId visiting then
                        false
                    else
                        body.Types
                        |> List.tryFind (fun definition -> definition.TypeId = typeId)
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirOpaque representation ->
                                isAllocatorImplementation (Set.add typeId visiting) representation
                            | _ -> false)

                invalidTypeIdentities
                || invalidConcreteApplications
                || ((expectedPhase <> SemanticGeneric && expectedPhase <> Instantiated)
                    && not body.TypeConstructors.IsEmpty)
                || (body.TypeConstructors |> List.map _.TypeId |> Set.ofList |> Set.count)
                   <> body.TypeConstructors.Length
                || (body.TypeConstructors
                    |> List.exists (fun constructor ->
                        constructor.Arguments.IsEmpty
                        || constructor.Arguments |> List.forall Option.isSome))
                || (expectedPhase <> SemanticGeneric
                    && (not body.FunctionTemplates.IsEmpty
                        || (expectedPhase <> Instantiated && not body.FunctionApplications.IsEmpty)))
                || typeTemplates.Count <> body.TypeTemplates.Length
                || functionTemplates.Count <> body.FunctionTemplates.Length
                || (body.FunctionTemplates |> List.exists invalidGenerativeTemplate)
                || not (ScopedRuntimeDomain.areFresh scopedGenerativeTypes)
                || invalidEscapingGenerativeCallable
                || invalidGenerativeCapture
                || (body.TypeApplications |> List.map _.TypeId |> Set.ofList |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.map (fun application -> application.TemplateTypeId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.exists (fun application ->
                        match Map.tryFind application.TemplateTypeId typeTemplates with
                        | None when application.TemplateTypeId = builtins.Box ->
                            application.Arguments.Length <> 1
                            || application.Arguments.Head = builtins.Allocator
                            || (body.TypeApplications
                                |> List.exists (fun nested ->
                                    nested.TypeId = application.Arguments.Head
                                    && nested.TemplateTypeId = builtins.Box))
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when
                            application.TemplateTypeId = builtins.View
                            || application.TemplateTypeId = builtins.MutView
                            || application.TemplateTypeId = builtins.Span
                            || application.TemplateTypeId = builtins.MutableSpan
                            || application.TemplateTypeId = builtins.List
                            || application.TemplateTypeId = builtins.SmallListIterator
                            || application.TemplateTypeId = builtins.OwnedArray
                            || application.TemplateTypeId = builtins.Shared
                            || application.TemplateTypeId = builtins.Weak
                            || application.TemplateTypeId = builtins.Atomic
                            || application.TemplateTypeId = builtins.Ptr
                            || application.TemplateTypeId = builtins.MutPtr
                            || application.TemplateTypeId = builtins.NullablePtr
                            || application.TemplateTypeId = builtins.NullableMutPtr
                            || application.TemplateTypeId = builtins.Out
                            || application.TemplateTypeId = builtins.OutPtr
                            || application.TemplateTypeId = builtins.Uninit
                            ->
                            application.Arguments.Length <> 1
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when application.TemplateTypeId = builtins.SmallList ->
                            application.Arguments.Length <> 2
                            || (body.FixedArrays
                                |> List.tryFind (fun storage -> storage.TypeId = application.Arguments[1])
                                |> Option.forall (fun storage -> storage.ElementTypeId <> application.Arguments[0]))
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when
                            body.Interfaces
                            |> List.exists (fun interface' -> interface'.SelfTypeId = application.TemplateTypeId)
                            ->
                            application.Arguments.IsEmpty
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when
                            [ yield! body.TypeTemplates |> List.collect _.Parameters
                              yield! body.FunctionTemplates |> List.collect _.Parameters
                              yield! body.Conformances |> List.collect _.Parameters
                              yield!
                                  body.Interfaces
                                  |> List.collect (fun interface' ->
                                      interface'.Parameters @ (interface'.Methods |> List.collect _.Parameters)) ]
                            |> List.exists (fun parameter -> parameter.TypeId = application.TemplateTypeId)
                            ->
                            application.Arguments.IsEmpty
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None -> true
                        | Some template ->
                            let fields =
                                template.Definition.Fields
                                @ (template.Definition.Cases |> List.collect _.Fields)
                                |> List.map _.FieldId

                            application.Arguments.Length <> template.Parameters.Length
                            || List.contains builtins.Allocator application.Arguments
                            || (application.Arguments
                                |> List.exists (fun typeId ->
                                    body.TypeApplications
                                    |> List.exists (fun nested ->
                                        nested.TypeId = typeId && nested.TemplateTypeId = builtins.Box)))
                            || not (validMapping fields application.FieldIds)
                            || not (validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds)))
                || (body.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.exists (fun application ->
                        match
                            Map.tryFind application.TemplateFunctionId functionTemplates,
                            Map.tryFind application.TemplateFunctionId interfaceMethodTemplates
                        with
                        | None, Some method' ->
                            application.Arguments.Length <> method'.Parameters.Length
                            || application.Effects <> method'.Effects
                            || application.Blocking <> method'.Blocking
                            || application.GenerativeDomain.IsSome
                            || not application.LocalIds.IsEmpty
                        | Some template, _ ->
                            let allocatorArgumentsAdmitted =
                                application.Arguments.Length = template.Parameters.Length
                                && (List.zip template.Parameters application.Arguments
                                    |> List.forall (fun (parameter, argument) ->
                                        not (isAllocatorImplementation Set.empty argument)
                                        || ((template.Constraints
                                             |> List.exists (fun constraint' ->
                                                 constraint'.Subject = parameter.TypeId
                                                 && constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                                                 && constraint'.Arguments.IsEmpty))
                                            && (template.Function.Parameters
                                                |> List.exists (fun functionParameter ->
                                                    functionParameter.Type = parameter.TypeId
                                                    && functionParameter.Role = StorageDestination)))))

                            let generativeIndex =
                                template.GenerativeParameter
                                |> Option.bind (fun marker ->
                                    template.Parameters
                                    |> List.map _.TypeId
                                    |> ScopedRuntimeDomain.tryMarkerIndex marker)

                            let generativeArgumentsInvalid =
                                match generativeIndex, application.GenerativeDomain with
                                | None, None -> false
                                | Some markerIndex, Some _ ->
                                    application.Arguments
                                    |> List.indexed
                                    |> List.exists (fun (index, argument) ->
                                        index <> markerIndex
                                        && (generativeDomains
                                            |> List.exists (fun domain ->
                                                containsGenerativeType domain Set.empty argument)))
                                | _ -> true

                            let applicationMatches =
                                ScopedRuntimeDomain.applicationMatches
                                    generativeIndex
                                    application.Arguments
                                    application.GenerativeDomain

                            let domainOccupied =
                                application.GenerativeDomain |> Option.exists occupiedGenerativeDomains.Contains

                            let sourceLocalsUnique =
                                (application.LocalIds |> List.map fst |> Set.ofList |> Set.count) = application.LocalIds.Length

                            let targetLocalsUnique =
                                (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length

                            let invalid =
                                application.Arguments.Length <> template.Parameters.Length
                                || application.Effects <> template.Function.Effects
                                || application.Blocking <> template.Function.Blocking
                                || not applicationMatches
                                || generativeArgumentsInvalid
                                || domainOccupied
                                || not allocatorArgumentsAdmitted
                                || not sourceLocalsUnique
                                || not targetLocalsUnique

                            invalid
                        | None, None when
                            expectedPhase = Instantiated
                            && (body.Functions
                                |> List.exists (fun function' -> function'.FunctionId = application.FunctionId))
                            ->
                            false
                        | None, None -> true))

            let typeApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let typeTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList

            let typeApplicationsByKey =
                body.TypeApplications
                |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
                |> Map.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let fixedArraysByKey =
                body.FixedArrays
                |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
                |> Map.ofList

            let constructors =
                body.TypeConstructors
                |> List.map (fun constructor -> constructor.TypeId, constructor)
                |> Map.ofList

            let callables =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirCallable contract -> Some(definition.TypeId, contract)
                    | _ -> None)
                |> Map.ofList

            let callablesByKey =
                callables
                |> Map.toList
                |> List.map (fun (typeId, contract) -> contract, typeId)
                |> Map.ofList

            let tuples =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirTuple elements -> Some(definition.TypeId, elements)
                    | _ -> None)
                |> Map.ofList

            let tuplesByKey =
                tuples
                |> Map.toList
                |> List.map (fun (typeId, elements) -> elements, typeId)
                |> Map.ofList

            let substituteType =
                substituteStructuralType
                    typeApplications
                    typeApplicationsByKey
                    constructors
                    fixedArrays
                    fixedArraysByKey
                    callables
                    callablesByKey
                    tuples
                    tuplesByKey

            let validTypes =
                (effectiveTypes |> List.map _.TypeId) @ (body.FixedArrays |> List.map _.TypeId)
                |> Set.ofList
                |> Set.add builtins.I32
                |> Set.add builtins.I64
                |> Set.add builtins.U8
                |> Set.add builtins.U16
                |> Set.add builtins.U32
                |> Set.add builtins.USize
                |> Set.add builtins.Bool
                |> Set.add builtins.Unit
                |> Set.add builtins.StringView
                |> Set.add builtins.Allocator
                |> Set.add builtins.AllocError
                |> fun types ->
                    [ builtins.CVoid
                      builtins.CChar
                      builtins.CSChar
                      builtins.CUChar
                      builtins.CShort
                      builtins.CUShort
                      builtins.CInt
                      builtins.CUInt
                      builtins.CLong
                      builtins.CULong
                      builtins.CLongLong
                      builtins.CULongLong
                      builtins.CSize
                      builtins.CSSize
                      builtins.CFloat
                      builtins.CDouble
                      builtins.CWChar
                      builtins.CBool ]
                    |> List.fold (fun state typeId -> Set.add typeId state) types

            let validTypes =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.SelfTypeId
                    :: ((interface'.Parameters |> List.map _.TypeId)
                        @ (interface'.AssociatedTypes |> List.map fst)
                        @ (interface'.Methods
                           |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))
                |> List.fold (fun types typeId -> Set.add typeId types) validTypes

            let validTypes =
                (body.TypeTemplates
                 |> List.collect (fun template ->
                     template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
                @ (body.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (body.Conformances
                   |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                @ (body.TypeApplications |> List.map _.TypeId)
                @ (body.TypeConstructors |> List.map _.TypeId)
                @ (body.OpaqueInterfaces |> List.map _.TypeId)
                |> List.fold (fun types typeId -> Set.add typeId types) validTypes

            let typeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let boundaryApplicationTemplates =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                |> Map.ofList

            let boundaryConstructorTemplates =
                body.TypeConstructors
                |> List.map (fun constructor -> constructor.TypeId, constructor.TemplateTypeId)
                |> Map.ofList

            let boundaryTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                |> Map.ofList

            let boundaryDefinition typeId =
                Map.tryFind typeId typeDefinitions
                |> Option.orElseWith (fun () ->
                    Map.tryFind typeId boundaryApplicationTemplates
                    |> Option.orElseWith (fun () -> Map.tryFind typeId boundaryConstructorTemplates)
                    |> Option.bind (fun template ->
                        Map.tryFind template typeDefinitions
                        |> Option.orElseWith (fun () -> Map.tryFind template boundaryTemplates)))

            let allocatorConstrainedTypes =
                body.FunctionTemplates
                |> List.collect _.Constraints
                |> List.choose (fun constraint' ->
                    if
                        constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                        && constraint'.Arguments.IsEmpty
                    then
                        Some constraint'.Subject
                    else
                        None)
                |> Set.ofList

            let rec isAllocatorImplementation visiting typeId =
                if typeId = builtins.Allocator || allocatorConstrainedTypes.Contains typeId then
                    true
                elif Set.contains typeId visiting then
                    false
                else
                    boundaryDefinition typeId
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirOpaque representation ->
                            isAllocatorImplementation (Set.add typeId visiting) representation
                        | _ -> false)

            let rec validBoundaryPath typeId path =
                match path, boundaryDefinition typeId with
                | [], _ -> true
                | name :: rest, Some definition ->
                    match definition.Kind with
                    | MirView payload
                    | MirMutView payload when payload <> typeId -> validBoundaryPath payload path
                    | MirStruct
                    | MirViewStruct
                    | MirTuple _
                    | MirOpaque _ ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.Name = name)
                        |> Option.exists (fun field -> validBoundaryPath field.Type rest)
                    | MirUnion
                    | MirEnum ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.Name = name)
                        |> Option.exists (fun case ->
                            if case.Fields.Length = 1 then
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    validBoundaryPath case.Fields.Head.Type fieldRest
                                | _ -> validBoundaryPath case.Fields.Head.Type rest
                            else
                                match rest with
                                | [] -> true
                                | fieldName :: fieldRest ->
                                    case.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName)
                                    |> Option.exists (fun field -> validBoundaryPath field.Type fieldRest))
                    | _ -> false
                | _ -> false

            let validBoundaryDescriptor hasReceiver parameterTypes resultType descriptor =
                let offset = if hasReceiver then 1 else 0

                let rootType place =
                    match place.Root with
                    | ReceiverRoot when hasReceiver -> List.tryHead parameterTypes
                    | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) parameterTypes
                    | ResultRoot -> Some resultType
                    | _ -> None

                descriptor
                |> RelationDescriptor.relations
                |> List.collect RelationDescriptor.places
                |> List.forall (fun place ->
                    rootType place
                    |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path))

            let validAccessSummary hasReceiver parameterModes parameterTypes summary =
                let offset = if hasReceiver then 1 else 0

                let root place =
                    match place.Root with
                    | ReceiverRoot when hasReceiver -> List.tryHead parameterModes, List.tryHead parameterTypes
                    | ParameterRoot index when index >= 0 ->
                        List.tryItem (index + offset) parameterModes, List.tryItem (index + offset) parameterTypes
                    | _ -> None, None

                let accesses = AccessSummary.accesses summary

                parameterModes.Length = parameterTypes.Length
                && accesses = (accesses |> AccessSummary.create |> AccessSummary.accesses)
                && (accesses
                    |> List.forall (fun access ->
                        match root access.Target with
                        | Some mode, Some typeId when validBoundaryPath typeId access.Target.Path ->
                            match access.AccessKind, mode with
                            | AccessLook, _
                            | AccessRetain, _
                            | AccessChange, Change
                            | AccessChange, Take
                            | AccessInvalidate, Change
                            | AccessInvalidate, Take
                            | AccessTake, Take -> true
                            | _ -> false
                        | _ -> false))

            let invalidAccessMetadata =
                (effectiveFunctions
                 |> List.exists (fun function' ->
                     validAccessSummary
                         function'.HasReceiver
                         (function'.Parameters |> List.map _.Mode)
                         (function'.Parameters |> List.map _.Type)
                         function'.AccessSummary
                     |> not))
                || (body.ImportedFunctions
                    |> List.exists (fun function' ->
                        validAccessSummary
                            function'.HasReceiver
                            function'.ParameterModes
                            function'.ParameterTypes
                            function'.AccessSummary
                        |> not))
                || (body.Interfaces
                    |> List.collect _.Methods
                    |> List.exists (fun method' ->
                        validAccessSummary
                            method'.HasReceiver
                            method'.ParameterModes
                            method'.ParameterTypes
                            method'.AccessSummary
                        |> not))

            let opaqueTypes =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
                |> Map.ofList

            let opaqueInterfaces =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.InterfaceId)
                |> Map.ofList

            let rec isMustDrop visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match boundaryDefinition typeId with
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && isMustDrop (Set.add typeId visiting) array.ElementTypeId
                    | None -> false
                    | Some definition ->
                        definition.MustDropRoot
                        || (match definition.Kind with
                            | MirList payload
                            | MirOwnedArray payload
                            | MirSmallList(payload, _, _) -> isMustDrop (Set.add typeId visiting) payload
                            | MirOpaque representation -> isMustDrop (Set.add typeId visiting) representation
                            | _ -> false)
                        || ((definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

            let rec dispositionCopy visiting typeId =
                if
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                then
                    true
                elif Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ } -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> dispositionCopy (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]

                        array.Length = 0UL
                        || dispositionCopy (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let validResultApplication typeId =
                match Map.tryFind typeId typeApplications with
                | None -> false
                | Some application ->
                    match Map.tryFind application.TemplateTypeId typeTemplates with
                    | Some template when
                        template.Definition.Name = "Result"
                        && template.Definition.Kind = MirUnion
                        && template.Definition.Fields.IsEmpty
                        && template.Parameters.Length = 2
                        && template.Parameters[0].TypeId <> template.Parameters[1].TypeId
                        ->
                        match
                            template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                            template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Err")
                        with
                        | Some ok, Some error ->
                            ok.Fields.Length = 1
                            && error.Fields.Length = 1
                            && ok.Fields.Head.Type = template.Parameters[0].TypeId
                            && error.Fields.Head.Type = template.Parameters[1].TypeId
                        | _ -> false
                    | _ -> false

            let fields =
                effectiveTypes
                |> List.collect (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
                |> Map.ofList

            let cases =
                effectiveTypes
                |> List.collect (fun definition ->
                    definition.Cases
                    |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
                |> Map.ofList

            let functionTemplatesById =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template)
                |> Map.ofList

            let applicationSignatures =
                body.FunctionApplications
                |> List.choose (fun application ->
                    Map.tryFind application.TemplateFunctionId functionTemplatesById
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
                                 template.Function.Parameters |> List.map (_.Type >> substituteType substitution),
                                 substituteType substitution template.Function.ResultType,
                                 template.Function.FailureType |> Option.map (substituteType substitution))
                            )))

            let signatures =
                (effectiveFunctions
                 |> List.map (fun function' ->
                     function'.FunctionId,
                     (function'.Parameters |> List.map _.Mode,
                      function'.Parameters |> List.map _.Type,
                      function'.ResultType,
                      function'.FailureType)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported ->
                       imported.FunctionId,
                       (imported.ParameterModes, imported.ParameterTypes, imported.ResultType, imported.FailureType)))
                @ applicationSignatures
                |> Map.ofList

            let functionRoles =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, (function'.Parameters |> List.map _.Role)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
                @ (body.FunctionApplications
                   |> List.choose (fun application ->
                       Map.tryFind application.TemplateFunctionId functionTemplatesById
                       |> Option.map (fun template ->
                           application.FunctionId, (template.Function.Parameters |> List.map _.Role))))
                |> Map.ofList

            let functionsById =
                effectiveFunctions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            let importedFunctionsById =
                body.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList

            let functionEffectApplicationsById =
                body.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application)
                |> Map.ofList

            let importedCleanup owner target =
                Map.tryFind target importedFunctionsById
                |> Option.exists (fun cleanup ->
                    cleanup.IsCleanup
                    && cleanup.OwnerTypeId = Some owner
                    && cleanup.HasReceiver
                    && cleanup.ParameterRoles = [ Ordinary ]
                    && cleanup.ParameterModes = [ Take ]
                    && cleanup.ParameterTypes = [ owner ]
                    && cleanup.ResultType = builtins.Unit
                    && cleanup.FailureType.IsNone
                    && cleanup.NoAlloc
                    && not cleanup.MayPanic
                    && not cleanup.MayTrap)

            let validIntrinsicCleanup owner operation =
                match Map.tryFind owner typeDefinitions, operation with
                | Some { Kind = MirList _ }, MirListDischargeRemaining
                | Some { Kind = MirOwnedArray _ }, MirListDischargeRemaining
                | Some { Kind = MirSmallList _ }, MirSmallListDischargeRemaining
                | Some { Kind = MirShared _ }, MirSharedRelease
                | Some { Kind = MirWeak _ }, MirWeakRelease -> true
                | Some definition, MirSmallListDischargeRemaining when definition.Name = "<SmallList.IntoIter>" -> true
                | _ -> false

            let invalidSourceMetadata =
                let authenticSourceMap =
                    match body.SourceMapProof with
                    | SourceMapProof(blocks, locals, points, functions, localOrigins) ->
                        blocks = body.SourceBlocks
                        && locals = body.SourceLocals
                        && points = body.SourcePoints
                        && functions = body.FunctionOrigins
                        && localOrigins = body.LocalOrigins

                let sourceFunctions =
                    body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                    |> List.map (fun function' -> function'.FunctionId, function')
                    |> Map.ofList

                let functionOriginIds =
                    body.FunctionOrigins
                    |> List.map (fun (origin: MirFunctionOrigin) -> origin.FunctionId)

                let originDomain = functionOriginIds |> Set.ofList

                let sourceBlockKeys =
                    body.SourceBlocks
                    |> List.map (fun (functionId, blockId, _) -> functionId, blockId)

                let sourceBlocks =
                    body.SourceBlocks
                    |> List.map (fun (functionId, blockId, count) -> (functionId, blockId), count)
                    |> Map.ofList

                let sourceLocals = body.SourceLocals |> Set.ofList

                let validRange range = range.Start >= 0 && range.Length >= 0

                let validPoint (point: MirSourcePoint) =
                    originDomain.Contains point.FunctionId
                    && validRange point.Origin
                    && point.Index >= 0
                    && BlockId.value point.BlockId >= 0
                    && (sourceBlocks
                        |> Map.tryFind (point.FunctionId, point.BlockId)
                        |> Option.exists (fun count -> point.Index <= count))

                let validLocal (origin: MirLocalOrigin) =
                    originDomain.Contains origin.FunctionId
                    && validRange origin.Origin
                    && LocalId.value origin.LocalId >= 0
                    && sourceLocals.Contains(origin.FunctionId, origin.LocalId)

                [ "unauthenticated source map", not authenticSourceMap
                  "duplicate function origin", functionOriginIds.Length <> originDomain.Count
                  "invalid function origin range",
                  (body.FunctionOrigins
                   |> List.exists (fun (origin: MirFunctionOrigin) -> not (validRange origin.Origin)))
                  "wrong semantic function origin domain",
                  (expectedPhase = SemanticGeneric
                   && originDomain <> (sourceFunctions |> Map.keys |> Set.ofSeq))
                  "duplicate source block", (sourceBlockKeys.Length <> (sourceBlockKeys |> Set.ofList |> Set.count))
                  "invalid source block",
                  (body.SourceBlocks
                   |> List.exists (fun (functionId, blockId, count) ->
                       not (originDomain.Contains functionId) || BlockId.value blockId < 0 || count < 0))
                  "duplicate source local", (body.SourceLocals.Length <> sourceLocals.Count)
                  "invalid source local",
                  (body.SourceLocals
                   |> List.exists (fun (functionId, local) ->
                       not (originDomain.Contains functionId) || LocalId.value local < 0))
                  "duplicate source point",
                  (body.SourcePoints.Length
                   <> (body.SourcePoints
                       |> List.map (fun (point: MirSourcePoint) -> point.FunctionId, point.BlockId, point.Index)
                       |> Set.ofList
                       |> Set.count))
                  "invalid source point", (body.SourcePoints |> List.exists (validPoint >> not))
                  "duplicate local origin",
                  (body.LocalOrigins.Length
                   <> (body.LocalOrigins
                       |> List.map (fun (origin: MirLocalOrigin) -> origin.FunctionId, origin.LocalId)
                       |> Set.ofList
                       |> Set.count))
                  "invalid local origin", (body.LocalOrigins |> List.exists (validLocal >> not)) ]
                |> List.tryPick (fun (problem, invalid) -> if invalid then Some problem else None)

            let functionRelations =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, function'.Relations))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.Relations))
                |> Map.ofList

            let exactConformance subject interfaceId interfaceArguments =
                match
                    selectExactConformance
                        constructors
                        typeApplications
                        typeDefinitions
                        fixedArrays
                        body.Conformances
                        subject
                        interfaceId
                        interfaceArguments
                with
                | ExactConformance(conformance, bindings) -> Some(conformance, bindings)
                | NoExactConformance
                | AmbiguousExactConformance -> None

            let dispositionInterfaceTarget subject interfaceId interfaceArguments slot =
                exactConformance subject interfaceId interfaceArguments
                |> Option.bind (fun (conformance, _) ->
                    conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)

            let dispositionTakenLocal (value: MirValue) =
                match value.Kind with
                | MirPass(index, Take, true, _, { Kind = MirLoadLocal local }) -> Some(index, local)
                | _ -> None

            let dispositionFunction functionId =
                Map.tryFind functionId functionEffectApplicationsById
                |> Option.map _.TemplateFunctionId
                |> Option.defaultValue functionId

            let directTakeDisposition target =
                let semanticTarget = dispositionFunction target

                match Map.tryFind semanticTarget functionsById with
                | Some function' when function'.FailureType.IsSome -> None
                | Some function' when function'.IsCleanup -> Some(Discharged target)
                | Some _ -> Some(Committed target)
                | None when
                    Map.tryFind semanticTarget importedFunctionsById
                    |> Option.exists (fun imported ->
                        imported.OwnerTypeId
                        |> Option.exists (fun owner -> importedCleanup owner semanticTarget))
                    ->
                    Some(Discharged target)
                | None when
                    Map.tryFind semanticTarget importedFunctionsById
                    |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
                    ->
                    Some(Committed target)
                | None -> None

            let invalidDispositionFailureType (function': MirFunction) =
                function'.FailureType
                |> Option.exists (fun typeId ->
                    typeId = builtins.Allocator
                    || (Map.tryFind typeId typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirBox _
                            | MirList _ -> true
                            | _ -> false)))

            let analyzeTakeDisposition (function': MirFunction) (parameter: MirParameter) =
                let parameterLocal = parameter.LocalId

                let cleanupTargetsByOwner =
                    [ effectiveFunctions
                      |> List.choose (fun cleanup ->
                          if cleanup.IsCleanup then
                              cleanup.OwnerTypeId |> Option.map (fun owner -> owner, cleanup.FunctionId)
                          else
                              None)
                      body.ImportedFunctions
                      |> List.choose (fun cleanup ->
                          if cleanup.IsCleanup then
                              cleanup.OwnerTypeId |> Option.map (fun owner -> owner, cleanup.FunctionId)
                          else
                              None) ]
                    |> List.concat
                    |> List.groupBy fst
                    |> List.choose (fun (owner, candidates) ->
                        match candidates |> List.map snd |> List.distinct with
                        | [ target ] -> Some(owner, target)
                        | _ -> None)
                    |> Map.ofList

                let cleanupDispositionsByLocal =
                    let action =
                        function
                        | MirStaticCleanup(local, _, target) -> Some(local, Discharged target)
                        | MirIntrinsicCleanup(local, owner, _) ->
                            Map.tryFind owner cleanupTargetsByOwner
                            |> Option.map (fun target -> local, Discharged target)
                        | MirCallableCleanup(local, typeId) -> Some(local, EnvironmentDischarged typeId)
                        | MirDeferredThunk _
                        | MirStaticPlaceCleanup _
                        | MirIntrinsicPlaceCleanup _
                        | MirCallablePlaceCleanup _ -> None

                    function'.Blocks
                    |> List.collect (fun block ->
                        block.Instructions
                        |> List.collect (function
                            | MirRegisterCleanup(_, cleanup) -> action cleanup |> Option.toList
                            | MirSuspendPoint(_, _, _, _, cancellation, invokeCancellation) ->
                                cancellation.Actions
                                @ (invokeCancellation |> Option.toList |> List.collect _.Actions)
                                |> List.choose action
                            | _ -> []))
                    |> Map.ofList

                let blocksById =
                    function'.Blocks |> Seq.map (fun block -> block.Id, block) |> Map.ofSeq

                let rec propagatesFailure visiting blockId =
                    if Set.contains blockId visiting then
                        false
                    else
                        let next target =
                            propagatesFailure (Set.add blockId visiting) target

                        match Map.tryFind blockId blocksById |> Option.bind _.Terminator with
                        | Some(MirFail _) -> true
                        | Some(MirGoto target)
                        | Some(MirInvokeNoPanic(_, _, target))
                        | Some(MirInterfaceInvokeNoPanic(_, _, _, _, target, _)) -> next target
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _))
                        | Some(MirBoxCreate(_, _, _, success, failure))
                        | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure))
                        | Some(MirSmallListAdd(_, _, success, failure))
                        | Some(MirSmallListSet(_, _, _, success, failure))
                        | Some(MirCheckedBinary(_, _, _, _, success, failure))
                        | Some(MirCheckedRefCount(_, _, _, success, failure))
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) -> next success && next failure
                        | Some(MirInvokePanic(_, _, success, _))
                        | Some(MirInterfaceInvokePanic(_, _, _, _, success, _, _)) -> next success
                        | Some(MirInvokeFailurePanic(_, _, success, failure, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, _, _)) ->
                            next success && next failure
                        | Some(MirCallableInvoke(_, _, success, failure, _)) ->
                            next success && (failure |> Option.forall next)
                        | Some MirPanic
                        | Some MirTrap
                        | Some MirUnreachable -> true
                        | _ -> false

                let rec analyzeValue inFailurePayload (value: MirValue) =
                    let many values =
                        values
                        |> List.map (analyzeValue inFailurePayload)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)

                    let call target values =
                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) (index, _) ->
                                match directTakeDisposition target with
                                | Some disposition -> Set.add disposition dispositions, dependencies
                                | None -> dispositions, Set.add (target, index) dependencies)
                            (many values)

                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal local }) when local = parameterLocal ->
                        if inFailurePayload then
                            Set.singleton Returned, Set.empty
                        else
                            Set.empty, Set.empty
                    | MirCall(target, values) -> call target values
                    | MirInterfaceCall(subject, interfaceId, slot, values, interfaceArguments) ->
                        dispositionInterfaceTarget subject interfaceId interfaceArguments slot
                        |> Option.map (fun target -> call target values)
                        |> Option.toList
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (many values)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> analyzeValue inFailurePayload nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirProduct(_, fields) -> fields |> List.map snd |> many
                    | MirFixedArrayValue values -> many values
                    | MirFixedArrayRepeat(value, _) -> analyzeValue inFailurePayload value
                    | MirSumCase(_, _, values) -> many values
                    | _ -> Set.empty, Set.empty

                let instruction failurePayloadLocal =
                    function
                    | MirStoreLocal(local, value) ->
                        match value.Kind with
                        | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source = parameterLocal ->
                            match Map.tryFind local cleanupDispositionsByLocal with
                            | Some disposition -> Set.singleton disposition, Set.empty
                            | None -> analyzeValue (failurePayloadLocal = Some local) value
                        | MirUnary(MirOwnedArrayFromList,
                                   { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal source }) }) when
                            source = parameterLocal
                            ->
                            Set.singleton (Transferred value.Type), Set.empty
                        | _ -> analyzeValue (failurePayloadLocal = Some local) value
                    | MirStoreField(_, _, value) -> analyzeValue false value
                    | MirEvaluate value -> analyzeValue false value
                    | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                        captures
                        |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
                        ->
                        Set.singleton (Discharged target), Set.empty
                    | _ -> Set.empty, Set.empty

                let terminator =
                    function
                    | Some(MirReturn value) -> analyzeValue false value
                    | Some(MirFail value) -> analyzeValue true value
                    | Some(MirInvoke(target, values, _, _))
                    | Some(MirInvokeNoPanic(target, values, _))
                    | Some(MirInvokePanic(target, values, _, _))
                    | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                        let nested = values |> List.map (analyzeValue false)

                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) (index, _) ->
                                match directTakeDisposition target with
                                | Some disposition -> Set.add disposition dispositions, dependencies
                                | None -> dispositions, Set.add (target, index) dependencies)
                            (nested
                             |> List.fold
                                 (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                     Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                 (Set.empty, Set.empty))
                    | Some(MirInterfaceInvoke(subject, interfaceId, slot, values, _, _, interfaceArguments))
                    | Some(MirInterfaceInvokeNoPanic(subject, interfaceId, slot, values, _, interfaceArguments))
                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, values, _, _, interfaceArguments))
                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                          interfaceId,
                                                          slot,
                                                          values,
                                                          _,
                                                          _,
                                                          _,
                                                          interfaceArguments)) ->
                        dispositionInterfaceTarget subject interfaceId interfaceArguments slot
                        |> Option.map (fun target ->
                            values
                            |> List.choose dispositionTakenLocal
                            |> List.filter (snd >> (=) parameterLocal)
                            |> List.fold
                                (fun (dispositions, dependencies) (index, _) ->
                                    match directTakeDisposition target with
                                    | Some disposition -> Set.add disposition dispositions, dependencies
                                    | None -> dispositions, Set.add (target, index) dependencies)
                                (Set.empty, Set.empty))
                        |> Option.toList
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                        let dispositions, dependencies =
                            callable :: values
                            |> List.map (analyzeValue false)
                            |> List.fold
                                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                (Set.empty, Set.empty)

                        match dispositionTakenLocal callable with
                        | Some(_, local) when local = parameterLocal ->
                            Set.add (Invoked parameter.Type) dispositions, dependencies
                        | _ -> dispositions, dependencies
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) ->
                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                            (Set.empty, Set.empty)
                    | Some(MirListReserve(receiver, additional, _, _))
                    | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                        [ receiver; additional ]
                        |> List.map (analyzeValue false)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirSmallListAdd(receiver, added, _, _)) ->
                        [ analyzeValue false receiver; analyzeValue true added ]
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        [ analyzeValue false receiver
                          analyzeValue false index
                          analyzeValue true value ]
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirTryResult(value, _, _, _, _))
                    | Some(MirBranch(value, _, _)) -> analyzeValue false value
                    | _ -> Set.empty, Set.empty

                function'.Blocks
                |> List.collect (fun block ->
                    let failurePayloadLocal =
                        match block.Terminator with
                        | Some(MirFail { Kind = MirLoadLocal local }) -> Some local
                        | _ -> None

                    let tryDisposition =
                        match block.Terminator with
                        | Some(MirTryResult({ Kind = MirLoadLocal resultLocal }, _, _, _, failure)) when
                            propagatesFailure Set.empty failure
                            && (block.Instructions
                                |> Seq.exists (function
                                    | MirStoreLocal(local,
                                                    { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) ->
                                        local = resultLocal && source = parameterLocal
                                    | _ -> false))
                            ->
                            Set.singleton Returned, Set.empty
                        | _ -> Set.empty, Set.empty

                    (block.Instructions |> List.map (instruction failurePayloadLocal))
                    @ [ terminator block.Terminator; tryDisposition ])
                |> List.fold
                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                        Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                    (Set.empty, Set.empty)

            let takeDispositionAnalyses =
                effectiveFunctions
                |> List.collect (fun function' ->
                    function'.Parameters
                    |> List.mapi (fun index parameter -> index, parameter)
                    |> List.filter (fun (_, parameter) ->
                        function'.FailureType.IsSome
                        && not (invalidDispositionFailureType function')
                        && parameter.Mode = Take
                        && not (dispositionCopy Set.empty parameter.Type))
                    |> List.map (fun (index, parameter) ->
                        (function'.FunctionId, index), analyzeTakeDisposition function' parameter))
                |> Map.ofList

            let dispositionOwnerTypes =
                effectiveFunctions
                |> List.collect (fun function' ->
                    function'.Parameters
                    |> List.mapi (fun index parameter -> (function'.FunctionId, index), parameter.Type))
                |> Map.ofList

            let mutable verifiedTakeDispositions =
                body.ImportedFunctions
                |> List.collect (fun imported ->
                    imported.TakeFailureDispositions
                    |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
                |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

            takeDispositionAnalyses
            |> Map.iter (fun key (dispositions, _) ->
                verifiedTakeDispositions <- Map.add key dispositions verifiedTakeDispositions)

            let mutable takeDispositionChanged = true

            while takeDispositionChanged do
                takeDispositionChanged <- false

                for KeyValue(key, (direct, dependencies)) in takeDispositionAnalyses do
                    let ownerType = dispositionOwnerTypes[key]

                    let resolved =
                        dependencies
                        |> Seq.fold
                            (fun state dependency ->
                                Map.tryFind dependency verifiedTakeDispositions
                                |> Option.map (fun dispositions ->
                                    dispositions
                                    |> Set.map (function
                                        | Invoked _ -> Invoked ownerType
                                        | disposition -> disposition)
                                    |> Set.union state)
                                |> Option.defaultValue state)
                            direct

                    if Map.tryFind key verifiedTakeDispositions <> Some resolved then
                        verifiedTakeDispositions <- Map.add key resolved verifiedTakeDispositions
                        takeDispositionChanged <- true

            let invalidTakeDispositions =
                let invalidImported =
                    body.ImportedFunctions
                    |> List.exists (fun import ->
                        let requiredIndices =
                            if import.FailureType.IsSome then
                                List.zip import.ParameterModes import.ParameterTypes
                                |> List.indexed
                                |> List.choose (fun (index, (mode, typeId)) ->
                                    if mode = Take && not (dispositionCopy Set.empty typeId) then
                                        Some index
                                    else
                                        None)
                            else
                                []

                        let invalid =
                            (import.TakeFailureDispositions |> List.map fst) <> requiredIndices
                            || (import.TakeFailureDispositions
                                |> List.exists (fun (index, values) ->
                                    values.IsEmpty
                                    || values <> (values |> List.distinct |> List.sort)
                                    || (values
                                        |> List.exists (function
                                            | Returned -> false
                                            | Transferred typeId -> not (validTypes.Contains typeId)
                                            | Discharged target ->
                                                directTakeDisposition target <> Some(Discharged target)
                                            | EnvironmentDischarged typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirCallable contract } ->
                                                    typeId <> import.ParameterTypes[index]
                                                    || contract.Invocation <> Take
                                                | _ -> true
                                            | Committed target ->
                                                directTakeDisposition target <> Some(Committed target)
                                            | Invoked typeId ->
                                                match Map.tryFind typeId typeDefinitions with
                                                | Some { Kind = MirCallable contract } ->
                                                    typeId <> import.ParameterTypes[index]
                                                    || contract.Invocation <> Take
                                                | _ -> true))))

                        invalid)

                invalidImported
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        let expected =
                            function'.Parameters
                            |> List.mapi (fun index parameter -> index, parameter)
                            |> List.choose (fun (index, parameter) ->
                                if
                                    function'.FailureType.IsSome
                                    && not (invalidDispositionFailureType function')
                                    && parameter.Mode = Take
                                    && not (dispositionCopy Set.empty parameter.Type)
                                then
                                    let key = function'.FunctionId, index

                                    let values =
                                        match Map.tryFind key takeDispositionAnalyses with
                                        | Some(_, dependencies) when
                                            dependencies
                                            |> Set.forall (fun dependency ->
                                                Map.tryFind dependency verifiedTakeDispositions
                                                |> Option.exists (Set.isEmpty >> not))
                                            ->
                                            Map.tryFind key verifiedTakeDispositions |> Option.defaultValue Set.empty
                                        | _ -> Set.empty

                                    Some(index, values |> Set.toList)
                                else
                                    None)

                        if expected |> List.exists (snd >> List.isEmpty) then
                            true
                        elif expectedPhase = Primitive || expectedPhase = CodegenReady then
                            let requiredIndices = expected |> List.map fst

                            let invalid =
                                expected <> function'.TakeFailureDispositions
                                || (function'.TakeFailureDispositions |> List.map fst) <> requiredIndices
                                || (function'.TakeFailureDispositions
                                    |> List.exists (fun (index, dispositions) ->
                                        index < 0
                                        || index >= function'.Parameters.Length
                                        || dispositions.IsEmpty
                                        || dispositions <> (dispositions |> List.distinct |> List.sort)
                                        || (dispositions
                                            |> List.exists (function
                                                | Returned -> false
                                                | Transferred typeId -> not (validTypes.Contains typeId)
                                                | Discharged target ->
                                                    directTakeDisposition target <> Some(Discharged target)
                                                | EnvironmentDischarged typeId ->
                                                    match Map.tryFind typeId typeDefinitions with
                                                    | Some { Kind = MirCallable contract } ->
                                                        typeId <> function'.Parameters[index].Type
                                                        || contract.Invocation <> Take
                                                    | _ -> true
                                                | Committed target ->
                                                    directTakeDisposition target <> Some(Committed target)
                                                | Invoked typeId ->
                                                    match Map.tryFind typeId typeDefinitions with
                                                    | Some { Kind = MirCallable contract } ->
                                                        typeId <> function'.Parameters[index].Type
                                                        || contract.Invocation <> Take
                                                    | _ -> true))))

                            invalid
                        else
                            expected <> function'.TakeFailureDispositions))

            let rec cleanupFunctionSafe visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported ->
                            imported.FailureType.IsNone
                            && imported.NoAlloc
                            && not imported.MayPanic
                            && not imported.MayTrap)
                    | Some function' when function'.FailureType.IsSome -> false
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && cleanupFunctionSafe visiting target
                            | MirInterfaceCall _ -> false
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirUnary(MirNegate, _) -> false
                            | MirUnary(_, nested) -> valueSafe nested
                            | MirBinary(left, operation, right) ->
                                valueSafe left
                                && valueSafe right
                                && (match operation with
                                    | MirAdd
                                    | MirSubtract
                                    | MirMultiply
                                    | MirDivide
                                    | MirRemainder
                                    | MirListAddReserved -> false
                                    | _ -> true)
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                            | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                            | _ -> true

                        let terminatorSafe =
                            function
                            | Some(MirReturn value) -> valueSafe value
                            | Some(MirGoto _)
                            | Some MirUnreachable
                            | None -> true
                            | Some(MirBranch(condition, _, _)) -> valueSafe condition
                            | Some(MirInvokeNoPanic(target, arguments, _)) ->
                                List.forall valueSafe arguments && cleanupFunctionSafe visiting target
                            | _ -> false

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec drainFunctionSafe visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported -> not imported.MayPanic && not imported.MayTrap)
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && drainFunctionSafe visiting target
                            | MirInterfaceCall _ -> false
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirUnary(MirNegate, _) -> false
                            | MirUnary(_, nested) -> valueSafe nested
                            | MirBinary(left, operation, right) ->
                                valueSafe left
                                && valueSafe right
                                && operation <> MirAdd
                                && operation <> MirSubtract
                                && operation <> MirMultiply
                                && operation <> MirDivide
                                && operation <> MirRemainder
                                && operation <> MirListAddReserved
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                            | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                            | _ -> true

                        let terminatorSafe =
                            function
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, arguments, _, _))
                            | Some(MirInvokeNoPanic(target, arguments, _)) ->
                                List.forall valueSafe arguments && drainFunctionSafe visiting target
                            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                            | Some(MirBoxCreate(_, _, arguments, _, _))
                            | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> List.forall valueSafe arguments
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                valueSafe receiver && valueSafe additional
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                valueSafe receiver && valueSafe index && valueSafe value
                            | Some(MirGoto _)
                            | Some MirUnreachable
                            | None -> true
                            | _ -> false

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec functionExitSafe requireNoPanic requireNoTrap visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported ->
                            (not requireNoPanic || not imported.MayPanic)
                            && (not requireNoTrap || not imported.MayTrap))
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let callableSafe typeId =
                            Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirCallable contract ->
                                    (not requireNoPanic || contract.NoPanic)
                                    && (not requireNoTrap || contract.NoTrap)
                                | _ -> false)

                        let interfaceSafe slot =
                            body.Interfaces
                            |> List.collect _.Methods
                            |> List.tryFind (fun method' -> method'.FunctionId = slot)
                            |> Option.exists (fun method' ->
                                (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap))

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) ->
                                many arguments && functionExitSafe requireNoPanic requireNoTrap visiting target
                            | MirInterfaceCall(_, _, slot, arguments, interfaceArguments) ->
                                many arguments && interfaceSafe slot
                            | MirCallableCall(callable, arguments) ->
                                many (callable :: arguments) && callableSafe callable.Type
                            | MirUnary(MirNegate, nested) -> valueSafe nested && not requireNoPanic
                            | MirUnary(_, nested)
                            | MirAwait nested
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _)
                            | MirFixedArrayRepeat(nested, _) -> valueSafe nested
                            | MirBinary(left, operation, right) ->
                                valueSafe left
                                && valueSafe right
                                && (not requireNoPanic
                                    || (operation <> MirAdd
                                        && operation <> MirSubtract
                                        && operation <> MirMultiply
                                        && operation <> MirDivide
                                        && operation <> MirRemainder))
                                && (not requireNoTrap || operation <> MirListAddReserved)
                            | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                functionExitSafe requireNoPanic requireNoTrap visiting target
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> true
                            | MirRegisterCleanup(_, MirCallableCleanup _) -> true
                            | _ -> true

                        let terminatorSafe =
                            function
                            | Some MirPanic -> not requireNoPanic
                            | Some MirTrap -> not requireNoTrap
                            | Some(MirCheckedBinary _)
                            | Some(MirCheckedRefCount _) -> not requireNoPanic
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, arguments, _, _))
                            | Some(MirInvokeNoPanic(target, arguments, _))
                            | Some(MirInvokePanic(target, arguments, _, _))
                            | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                                List.forall valueSafe arguments
                                && functionExitSafe requireNoPanic requireNoTrap visiting target
                            | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                                List.forall valueSafe arguments && interfaceSafe slot
                            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                                valueSafe callable
                                && List.forall valueSafe arguments
                                && callableSafe callable.Type
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                valueSafe receiver && valueSafe additional
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                valueSafe receiver && valueSafe index && valueSafe value
                            | Some(MirBoxCreate(_, _, arguments, _, _))
                            | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> List.forall valueSafe arguments
                            | _ -> true

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec effectFunctionSafe requirePure visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported -> imported.NoAlloc && (not requirePure || imported.Pure))
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let callableSafe typeId =
                            not requirePure
                            && (Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirCallable contract -> contract.NoAlloc
                                    | _ -> false))

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) ->
                                many arguments && effectFunctionSafe requirePure visiting target
                            | MirInterfaceCall(_, _, slot, arguments, interfaceArguments) ->
                                many arguments
                                && (body.Interfaces
                                    |> List.collect _.Methods
                                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    |> Option.exists (fun method' ->
                                        method'.NoAlloc && (not requirePure || method'.Pure)))
                            | MirCallableCall(callable, arguments) ->
                                many (callable :: arguments) && callableSafe callable.Type
                            | MirClosedThunk(_, captures, _, _, _) -> captures |> List.forall (snd >> valueSafe)
                            | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                                       nested) -> valueSafe nested && not requirePure
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirUnary(_, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) ->
                                effectFunctionSafe requirePure visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                effectFunctionSafe requirePure visiting target
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> not requirePure
                            | MirRegisterCleanup(_, MirCallableCleanup _) -> not requirePure
                            | _ -> true

                        let argumentsSafe values = List.forall valueSafe values

                        let terminatorSafe =
                            function
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, values, _, _))
                            | Some(MirInvokeNoPanic(target, values, _))
                            | Some(MirInvokePanic(target, values, _, _))
                            | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                                argumentsSafe values && effectFunctionSafe requirePure visiting target
                            | Some(MirInterfaceInvoke(_, _, slot, values, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, slot, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, slot, values, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, slot, values, _, _, _, _)) ->
                                argumentsSafe values
                                && (body.Interfaces
                                    |> List.collect _.Methods
                                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    |> Option.exists (fun method' ->
                                        method'.NoAlloc && (not requirePure || method'.Pure)))
                            | Some(MirCallableInvoke(callable, values, _, _, _)) ->
                                valueSafe callable && argumentsSafe values && callableSafe callable.Type
                            | Some(MirBoxCreate _)
                            | Some(MirSystemBoxAllocate _)
                            | Some(MirListReserve _)
                            | Some(MirSystemListReserve _)
                            | Some(MirSmallListAdd _)
                            | Some(MirSmallListSet _) -> false
                            | _ -> true

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec functionNonBlocking visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None -> Map.tryFind functionId importedFunctionsById |> Option.exists _.NonBlocking
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && functionNonBlocking visiting target
                            | MirInterfaceCall(_, _, slot, arguments, interfaceArguments) ->
                                many arguments
                                && (body.Interfaces
                                    |> List.collect _.Methods
                                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    |> Option.exists _.NonBlocking)
                            | MirCallableCall(callable, arguments) ->
                                many (callable :: arguments)
                                && (Map.tryFind callable.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirCallable contract -> contract.NonBlocking
                                        | _ -> false))
                            | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                                       _) -> false
                            | MirUnary(MirThreadJoin _, _) -> false
                            | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> many
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirUnary(_, nested)
                            | MirAwait nested
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _)
                            | MirFixedArrayRepeat(nested, _) -> valueSafe nested
                            | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> functionNonBlocking visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                functionNonBlocking visiting target
                            | MirRegisterCleanup(_, MirIntrinsicCleanup _) -> false
                            | MirRegisterCleanup(_, MirCallableCleanup _) -> false
                            | _ -> true

                        let interfaceSafe slot =
                            body.Interfaces
                            |> List.collect _.Methods
                            |> List.tryFind (fun method' -> method'.FunctionId = slot)
                            |> Option.exists _.NonBlocking

                        let terminatorSafe =
                            function
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, arguments, _, _))
                            | Some(MirInvokeNoPanic(target, arguments, _))
                            | Some(MirInvokePanic(target, arguments, _, _))
                            | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                                List.forall valueSafe arguments && functionNonBlocking visiting target
                            | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                                List.forall valueSafe arguments && interfaceSafe slot
                            | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                                valueSafe callable
                                && List.forall valueSafe arguments
                                && (Map.tryFind callable.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirCallable contract -> contract.NonBlocking
                                        | _ -> false))
                            | Some(MirBoxCreate(_, _, arguments, _, _))
                            | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> List.forall valueSafe arguments
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                valueSafe receiver && valueSafe additional
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                valueSafe receiver && valueSafe index && valueSafe value
                            | Some(MirCheckedBinary(left, _, right, _, _, _)) -> valueSafe left && valueSafe right
                            | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueSafe value
                            | Some(MirGoto _)
                            | Some MirPanic
                            | Some MirTrap
                            | Some MirUnreachable
                            | None -> true

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let functionEffectFacts functionId =
                match Map.tryFind functionId functionsById with
                | Some function' ->
                    { Domains = function'.Effects
                      Blocking = function'.Blocking }
                | None ->
                    Map.tryFind functionId functionEffectApplicationsById
                    |> Option.map (fun application ->
                        { Domains = application.Effects
                          Blocking = application.Blocking })
                    |> Option.orElseWith (fun () ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.map (fun imported ->
                            { Domains = imported.Effects
                              Blocking = imported.Blocking }))
                    |> Option.defaultValue EffectFacts.unknown

            let functionBodyEffectFacts functionId =
                match Map.tryFind functionId functionsById with
                | None -> functionEffectFacts functionId
                | Some function' ->
                    let many values =
                        values |> List.fold EffectFacts.join EffectFacts.none

                    let thread blocking =
                        { Domains = Set.singleton EffectDomain.Thread
                          Blocking = blocking }

                    let rec valueFacts (value: MirValue) =
                        let nested values = values |> List.map valueFacts |> many

                        match value.Kind with
                        | MirCall(target, arguments) -> EffectFacts.join (nested arguments) (functionEffectFacts target)
                        | MirInterfaceCall(_, _, slot, arguments, interfaceArguments) ->
                            let contract =
                                body.Interfaces
                                |> List.collect _.Methods
                                |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                |> Option.map (fun method' ->
                                    { Domains = method'.Effects
                                      Blocking = method'.Blocking })
                                |> Option.defaultValue EffectFacts.unknown

                            EffectFacts.join (nested arguments) contract
                        | MirCallableCall(callable, arguments) ->
                            let contract =
                                Map.tryFind callable.Type typeDefinitions
                                |> Option.bind (fun definition ->
                                    match definition.Kind with
                                    | MirCallable contract ->
                                        Some
                                            { Domains = contract.Effects
                                              Blocking = contract.Blocking }
                                    | _ -> None)
                                |> Option.defaultValue EffectFacts.unknown

                            EffectFacts.join (nested (callable :: arguments)) contract
                        | MirUnary(MirThreadSpawn _, value) ->
                            EffectFacts.join (valueFacts value) (thread BlockingPolicy.NonBlocking)
                        | MirUnary(MirThreadJoin _, value) ->
                            EffectFacts.join (valueFacts value) (thread BlockingPolicy.Blocking)
                        | MirBinary(left, MirThreadScopeSpawn _, right) ->
                            EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.Blocking)
                        | MirAtomicOperation(_, arguments) ->
                            EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                        | MirUnary((MirListDischargeRemaining | MirSmallListDischargeRemaining | MirSharedRelease | MirWeakRelease),
                                   value) ->
                            EffectFacts.join
                                (valueFacts value)
                                { Domains = Set.empty
                                  Blocking = BlockingPolicy.Blocking }
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> nested
                        | MirOpaquePack(_, value)
                        | MirErasedPack(_, _, value)
                        | MirPass(_, _, _, _, value)
                        | MirUnary(_, value)
                        | MirAwait value
                        | MirField(value, _)
                        | MirCaseTest(value, _)
                        | MirCasePayload(value, _, _)
                        | MirFixedArrayRepeat(value, _) -> valueFacts value
                        | MirBinary(left, _, right) -> nested [ left; right ]
                        | MirProduct(_, fields) -> fields |> List.map snd |> nested
                        | MirFixedArrayValue values
                        | MirSumCase(_, _, values) -> nested values
                        | _ -> EffectFacts.none

                    let instructionFacts =
                        function
                        | MirStoreLocal(_, value)
                        | MirStoreField(_, _, value)
                        | MirEvaluate value -> valueFacts value
                        | MirRegisterCleanup(_, MirDeferredThunk(target, _))
                        | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) -> functionEffectFacts target
                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) ->
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                        | MirRegisterCleanup(_, MirCallableCleanup _) ->
                            { Domains = Set.empty
                              Blocking = BlockingPolicy.Blocking }
                        | _ -> EffectFacts.none

                    let interfaceFacts slot =
                        body.Interfaces
                        |> List.collect _.Methods
                        |> List.tryFind (fun method' -> method'.FunctionId = slot)
                        |> Option.map (fun method' ->
                            { Domains = method'.Effects
                              Blocking = method'.Blocking })
                        |> Option.defaultValue EffectFacts.unknown

                    let terminatorFacts =
                        function
                        | Some(MirReturn value)
                        | Some(MirFail value)
                        | Some(MirTryResult(value, _, _, _, _))
                        | Some(MirBranch(value, _, _)) -> valueFacts value
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) ->
                            EffectFacts.join (arguments |> List.map valueFacts |> many) (functionEffectFacts target)
                        | Some(MirInterfaceInvoke(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeNoPanic(_, _, slot, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, _, slot, arguments, _, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, _, slot, arguments, _, _, _, _)) ->
                            EffectFacts.join (arguments |> List.map valueFacts |> many) (interfaceFacts slot)
                        | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
                            let contract =
                                Map.tryFind callable.Type typeDefinitions
                                |> Option.bind (fun definition ->
                                    match definition.Kind with
                                    | MirCallable contract ->
                                        Some
                                            { Domains = contract.Effects
                                              Blocking = contract.Blocking }
                                    | _ -> None)
                                |> Option.defaultValue EffectFacts.unknown

                            EffectFacts.join (callable :: arguments |> List.map valueFacts |> many) contract
                        | Some(MirBoxCreate(_, _, arguments, _, _))
                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments |> List.map valueFacts |> many
                        | Some(MirListReserve(receiver, additional, _, _))
                        | Some(MirSystemListReserve(receiver, additional, _, _))
                        | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                            [ receiver; additional ] |> List.map valueFacts |> many
                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                            [ receiver; index; value ] |> List.map valueFacts |> many
                        | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                            [ left; right ] |> List.map valueFacts |> many
                        | Some(MirCheckedRefCount(_, value, _, _, _)) -> valueFacts value
                        | _ -> EffectFacts.none

                    function'.Blocks
                    |> List.collect (fun block ->
                        (block.Instructions |> List.map instructionFacts)
                        @ [ terminatorFacts block.Terminator ])
                    |> many

            let callableTargetSafe (contract: CallableContract) (target: FunctionId) =
                let execution =
                    Map.tryFind target functionsById
                    |> Option.map (fun function' ->
                        if expectedPhase = SemanticGeneric then
                            function'.PublishedExecution
                        else
                            function'.Execution)
                    |> Option.orElseWith (fun () -> Map.tryFind target importedFunctionsById |> Option.map _.Execution)

                let unsafeCallerObligation =
                    Map.tryFind target functionsById
                    |> Option.map _.UnsafeCallerObligation
                    |> Option.orElseWith (fun () ->
                        Map.tryFind target importedFunctionsById |> Option.map _.UnsafeCallerObligation)

                unsafeCallerObligation = Some contract.UnsafeCallerObligation
                && (execution
                    |> Option.exists (fun actual -> contract.Execution = Selectable || contract.Execution = actual))
                && (not contract.NoAlloc || effectFunctionSafe false Set.empty target)
                && (not contract.NonBlocking || functionNonBlocking Set.empty target)
                && EffectFacts.within
                    { Domains = contract.Effects
                      Blocking = contract.Blocking }
                    (functionEffectFacts target)
                && (not contract.NoPanic || functionExitSafe true false Set.empty target)
                && (not contract.NoTrap || functionExitSafe false true Set.empty target)

            let functionRoles =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, (function'.Parameters |> List.map _.Role)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
                |> Map.ofList

            let functionDispositions =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, function'.TakeFailureDispositions))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
                |> Map.ofList

            let mutable panicFunctions =
                Set.union
                    (effectiveFunctions
                     |> List.choose (fun function' ->
                         if
                             function'.Blocks
                             |> List.exists (fun block ->
                                 match block.Terminator with
                                 | Some MirPanic
                                 | Some(MirCheckedBinary _) -> true
                                 | Some(MirCheckedRefCount _) -> true
                                 | _ -> blockHasCheckedIndex block)
                         then
                             Some function'.FunctionId
                         else
                             None)
                     |> Set.ofList)
                    (body.ImportedFunctions
                     |> List.choose (fun function' ->
                         if function'.MayPanic then
                             Some function'.FunctionId
                         else
                             None)
                     |> Set.ofList)

            let mutable panicChanged = true

            let panicSlots functions =
                body.Conformances
                |> List.collect _.MethodBindings
                |> List.choose (fun (slot, target) -> if Set.contains target functions then Some slot else None)
                |> Set.ofList

            while panicChanged do
                let slots = panicSlots panicFunctions

                let next =
                    effectiveFunctions
                    |> List.fold
                        (fun state function' ->
                            if
                                function'.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(target, _, _, _))
                                    | Some(MirInvokePanic(target, _, _, _))
                                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                        panicFunctions.Contains target
                                    | Some(MirInterfaceInvoke(_, _, slot, _, _, _, _))
                                    | Some(MirInterfaceInvokeNoPanic(_, _, slot, _, _, _))
                                    | Some(MirInterfaceInvokePanic(_, _, slot, _, _, _, _))
                                    | Some(MirInterfaceInvokeFailurePanic(_, _, slot, _, _, _, _, _)) ->
                                        slots.Contains slot
                                    | Some(MirBoxCreate(_, _, arguments, _, _))
                                    | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) ->
                                        arguments
                                        |> List.exists (fun argument ->
                                            match argument.Kind with
                                            | MirCall(target, _) -> panicFunctions.Contains target
                                            | _ -> false)
                                    | _ -> false)
                            then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                panicChanged <- next <> panicFunctions
                panicFunctions <- next

            let panicInterfaceMethods = panicSlots panicFunctions

            let nonPanicSignatures =
                signatures
                |> Map.filter (fun functionId _ -> not (panicFunctions.Contains functionId))

            let bodyIds = effectiveFunctions |> List.map _.BodyId |> Set.ofList

            let cleanupRoleFunctions =
                if expectedPhase = SemanticGeneric then
                    body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                else
                    effectiveFunctions

            let badLocalCleanupOwners =
                if expectedPhase = SemanticGeneric then
                    cleanupRoleFunctions
                    |> List.filter (fun function' ->
                        function'.IsCleanup
                        && (function'.OwnerTypeId |> Option.exists (isMustDrop Set.empty) |> not))
                else
                    []

            let duplicateLocalCleanupOwners =
                cleanupRoleFunctions
                |> List.filter _.IsCleanup
                |> List.choose _.OwnerTypeId
                |> List.countBy id
                |> List.filter (snd >> (<>) 1)

            let invalidCleanupRoles =
                not badLocalCleanupOwners.IsEmpty
                || not duplicateLocalCleanupOwners.IsEmpty
                || (body.ImportedFunctions
                    |> List.exists (fun imported ->
                        imported.IsCleanup
                        && (imported.OwnerTypeId
                            |> Option.forall (fun owner ->
                                not (validTypes.Contains owner)
                                || not (isMustDrop Set.empty owner)
                                || not (importedCleanup owner imported.FunctionId)))))
                || (body.ImportedFunctions
                    |> List.filter _.IsCleanup
                    |> List.choose _.OwnerTypeId
                    |> List.countBy id
                    |> List.exists (fun (_, count) -> count <> 1))

            let localIds =
                effectiveFunctions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _, _) -> Some local
                               | _ -> None))))

            let interfaceIds = body.Interfaces |> List.map _.InterfaceId |> Set.ofList
            let conformanceIds = body.Conformances |> List.map _.ConformanceId |> Set.ofList

            let interfacesById =
                body.Interfaces
                |> List.map (fun value -> value.InterfaceId, value)
                |> Map.ofList

            let interfaceMethods =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                |> Map.ofList

            let functionApplicationsById =
                body.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application)
                |> Map.ofList

            let primitiveConst typeId (value: MirValue) =
                match value.Kind with
                | MirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
                | MirInt64Constant _ -> typeId = builtins.I64 && value.Type = typeId
                | MirUnsignedConstant number ->
                    value.Type = typeId
                    && ((typeId = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                        || (typeId = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                        || (typeId = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                        || typeId = builtins.USize)
                | MirStringConstant _ -> typeId = builtins.StringView && value.Type = typeId
                | MirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
                | _ -> false

            let invalidOpaqueMetadata =
                let ordinarySignatures =
                    body.Functions
                    |> List.map (fun (function': MirFunction) ->
                        function'.FunctionId,
                        (function'.Parameters |> List.map _.Mode,
                         function'.Parameters |> List.map _.Type,
                         function'.ResultType,
                         function'.FailureType))
                    |> Map.ofList

                opaqueTypes.Count <> body.OpaqueInterfaces.Length
                || (body.OpaqueInterfaces
                    |> List.exists (fun opaque ->
                        match
                            Map.tryFind opaque.InterfaceId interfacesById,
                            Map.tryFind opaque.FunctionId ordinarySignatures
                        with
                        | Some interface', Some(_, _, resultType, _) ->
                            opaque.InterfaceArguments.Length <> interface'.Parameters.Length
                            || not interface'.AssociatedTypes.IsEmpty
                            || not interface'.AssociatedConsts.IsEmpty
                            || not interface'.AssociatedRelations.IsEmpty
                            || (opaque.InterfaceArguments |> List.exists (validTypes.Contains >> not))
                            || not (validTypes.Contains opaque.ImplementerTypeId)
                            || opaque.ImplementerTypeId = opaque.TypeId
                            || isMustDrop Set.empty opaque.ImplementerTypeId
                            || (Map.tryFind opaque.ImplementerTypeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _
                                    | MirShared _ -> true
                                    | _ -> false))
                            || resultType <> opaque.TypeId
                            || not (
                                body.Conformances
                                |> List.exists (fun conformance ->
                                    conformance.TargetTypeId = opaque.ImplementerTypeId
                                    && conformance.InterfaceId = opaque.InterfaceId
                                    && conformance.InterfaceArguments = opaque.InterfaceArguments)
                            )
                        | _ -> true))

            let rec opaquePacks (value: MirValue) =
                let many values = values |> List.collect opaquePacks

                match value.Kind with
                | MirOpaquePack(_, nested) -> value.Type :: opaquePacks nested
                | MirErasedPack(_, _, nested) -> opaquePacks nested
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values, _)
                | MirSumCase(_, _, values) -> many values
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> opaquePacks nested
                | MirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> opaquePacks value
                | _ -> []

            let invalidOpaquePackOrigins =
                let empty value = opaquePacks value |> List.isEmpty

                let validTerminator functionId =
                    let ownsOpaque =
                        body.OpaqueInterfaces
                        |> List.exists (fun opaque -> opaque.FunctionId = functionId)

                    function
                    | Some(MirReturn({ Kind = MirOpaquePack _ } as value)) ->
                        opaquePacks value = [ value.Type ]
                        && (body.OpaqueInterfaces
                            |> List.exists (fun opaque -> opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                    | Some(MirReturn value) -> not ownsOpaque && empty value
                    | Some(MirFail value)
                    | Some(MirTryResult(value, _, _, _, _))
                    | Some(MirBranch(value, _, _)) -> empty value
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.forall empty
                    | Some(MirListReserve(receiver, additional, _, _))
                    | Some(MirSystemListReserve(receiver, additional, _, _))
                    | Some(MirSmallListAdd(receiver, additional, _, _)) -> empty receiver && empty additional
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        empty receiver && empty index && empty value
                    | _ -> true

                let validBlock functionId (block: MirBlock) =
                    let packed =
                        block.Instructions
                        |> List.indexed
                        |> List.choose (fun (index, instruction) ->
                            match instruction with
                            | MirStoreLocal(local, value) when not (empty value) -> Some(index, local, value)
                            | MirStoreField(_, _, value) when not (empty value) ->
                                Some(index, LocalId.create -1, value)
                            | MirEvaluate value when not (empty value) -> Some(index, LocalId.create -1, value)
                            | _ -> None)

                    match packed with
                    | [] ->
                        (block.Instructions
                         |> List.forall (function
                             | MirStoreLocal(_, value)
                             | MirStoreField(_, _, value)
                             | MirEvaluate value -> empty value
                             | _ -> true))
                        && validTerminator functionId block.Terminator
                    | [ index, local, ({ Kind = MirOpaquePack _ } as value) ] ->
                        index > 0
                        && (match block.Instructions[index - 1] with
                            | MirDeclareLocal(declared, false, typeId) -> declared = local && typeId = value.Type
                            | _ -> false)
                        && (block.Instructions
                            |> List.skip (index + 1)
                            |> List.forall (function
                                | MirRunCleanups _ -> true
                                | _ -> false))
                        && (match block.Terminator with
                            | Some(MirReturn { Kind = MirLoadLocal returned
                                               Type = typeId }) ->
                                returned = local
                                && typeId = value.Type
                                && (body.OpaqueInterfaces
                                    |> List.exists (fun opaque ->
                                        opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                            | _ -> false)
                    | _ -> false

                (effectiveFunctions
                 |> List.exists (fun function' ->
                     (function'.Blocks |> List.exists (validBlock function'.FunctionId >> not))
                     || (body.OpaqueInterfaces
                         |> List.exists (fun opaque ->
                             function'.ResultType = opaque.TypeId
                             && function'.FunctionId <> opaque.FunctionId))))
                || (body.OpaqueInterfaces
                    |> List.exists (fun opaque ->
                        effectiveFunctions
                        |> List.tryFind (fun function' -> function'.FunctionId = opaque.FunctionId)
                        |> Option.exists (fun owner ->
                            owner.Blocks
                            |> List.collect _.Instructions
                            |> List.exists (function
                                | MirStoreLocal(_, { Kind = MirOpaquePack _ }) -> true
                                | _ -> false)
                            |> not
                            && (owner.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirReturn { Kind = MirOpaquePack _ }) -> true
                                    | _ -> false)
                                |> not))))

            let opaqueIds = body.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

            let invalidOpaqueTypePositions =
                (effectiveTypes
                 |> List.exists (fun definition ->
                     (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                     |> List.exists (fun field -> opaqueIds.Contains field.Type)))
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        (function'.Parameters
                         |> List.exists (fun parameter -> opaqueIds.Contains parameter.Type))
                        || (function'.FailureType |> Option.exists opaqueIds.Contains)))
                || (body.TypeApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))
                || (body.FunctionApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))

            let erasedByType =
                body.ErasedInterfaces
                |> List.map (fun erased -> erased.TypeId, erased)
                |> Map.ofList

            let erasedIds = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

            let erasedApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let rec containsInterfaceSelf selfType visiting typeId =
                if typeId = selfType then
                    true
                elif Set.contains typeId visiting then
                    false
                else
                    Map.tryFind typeId erasedApplications
                    |> Option.exists (fun application ->
                        application.Arguments
                        |> List.exists (containsInterfaceSelf selfType (Set.add typeId visiting)))

            let invalidErasedMetadata =
                erasedByType.Count <> body.ErasedInterfaces.Length
                || (effectiveTypes
                    |> List.filter (fun definition ->
                        match definition.Kind with
                        | MirErasedInterface _ -> true
                        | _ -> false)
                    |> List.map _.TypeId
                    |> Set.ofList)
                   <> erasedIds
                || (body.ErasedInterfaces
                    |> List.exists (fun erased ->
                        match
                            Map.tryFind erased.TypeId typeDefinitions, Map.tryFind erased.InterfaceId interfacesById
                        with
                        | Some definition, Some interface' ->
                            definition.Kind <> MirErasedInterface erased.InterfaceId
                            || not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || erased.InterfaceArguments.Length <> interface'.Parameters.Length
                            || not erased.InterfaceArguments.IsEmpty
                            || not interface'.Parameters.IsEmpty
                            || not interface'.Constraints.IsEmpty
                            || not interface'.AssociatedTypes.IsEmpty
                            || not interface'.AssociatedConsts.IsEmpty
                            || not interface'.AssociatedRelations.IsEmpty
                            || interface'.Methods.Length <> 1
                            || (interface'.Methods
                                |> List.exists (fun method' ->
                                    not method'.Parameters.IsEmpty
                                    || method'.FailureType.IsSome
                                    || not method'.Pure
                                    || not method'.NoAlloc
                                    || not method'.NoPanic
                                    || not method'.NoTrap
                                    || method'.ParameterModes.IsEmpty
                                    || method'.ParameterModes.Head <> Look
                                    || method'.ParameterTypes.Head <> interface'.SelfTypeId
                                    || containsInterfaceSelf interface'.SelfTypeId Set.empty method'.ResultType
                                    || (method'.ParameterTypes.Tail
                                        |> List.exists (containsInterfaceSelf interface'.SelfTypeId Set.empty))))
                        | _ -> true))

            let invalidErasedTypePositions =
                not (Set.intersect erasedIds opaqueIds).IsEmpty
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> erasedIds.Contains field.Type)))
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        erasedIds.Contains function'.ResultType
                        || (function'.FailureType |> Option.exists erasedIds.Contains)
                        || (function'.Parameters
                            |> List.exists (fun parameter ->
                                erasedIds.Contains parameter.Type && parameter.Mode <> Look))))
                || (body.TypeApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))
                || (body.FunctionApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))

            let hiddenIds = Set.union opaqueIds erasedIds

            let rec containsHidden visiting typeId =
                hiddenIds.Contains typeId
                || (not (Set.contains typeId visiting)
                    && (Map.tryFind typeId erasedApplications
                        |> Option.exists (fun application ->
                            application.Arguments |> List.exists (containsHidden (Set.add typeId visiting)))))

            let invalidHiddenInterfaceMetadata =
                (body.Interfaces
                 |> List.exists (fun interface' ->
                     (interface'.Constraints
                      |> List.exists (fun constraint' ->
                          containsHidden Set.empty constraint'.Subject
                          || (constraint'.Arguments |> List.exists (containsHidden Set.empty))))
                     || (interface'.AssociatedTypes
                         |> List.exists (snd >> Option.exists (containsHidden Set.empty)))
                     || (interface'.AssociatedConsts
                         |> List.exists (fun (typeId, value) ->
                             containsHidden Set.empty typeId
                             || (value
                                 |> Option.exists (fun expression -> containsHidden Set.empty expression.Type))))
                     || (interface'.Methods
                         |> List.exists (fun method' ->
                             (method'.ParameterTypes |> List.exists (containsHidden Set.empty))
                             || containsHidden Set.empty method'.ResultType
                             || (method'.FailureType |> Option.exists (containsHidden Set.empty))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        containsHidden Set.empty conformance.TargetTypeId
                        || (conformance.InterfaceArguments |> List.exists (containsHidden Set.empty))
                        || (conformance.AssociatedTypes |> List.exists (containsHidden Set.empty))
                        || (conformance.AssociatedConsts
                            |> List.exists (fun expression -> containsHidden Set.empty expression.Type))))

            let rec validErasedPackExpression allowPack (value: MirValue) =
                let rec argument (value: MirValue) =
                    match value.Kind with
                    | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                        validErasedPackExpression true packed
                    | _ -> noErasedPack value

                and noErasedPack (value: MirValue) =
                    match value.Kind with
                    | MirErasedPack _ -> false
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirSumCase(_, _, values) -> values |> List.forall argument
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> noErasedPack nested
                    | MirBinary(left, _, right) -> noErasedPack left && noErasedPack right
                    | MirProduct(_, fields) -> fields |> List.forall (snd >> noErasedPack)
                    | MirFixedArrayValue values -> values |> List.forall noErasedPack
                    | MirFixedArrayRepeat(value, _) -> noErasedPack value
                    | _ -> true

                match value.Kind with
                | MirErasedPack(implementer, interfaceId, { Kind = MirLoadLocal _ }) when allowPack ->
                    Map.tryFind value.Type erasedByType
                    |> Option.exists (fun erased ->
                        erased.InterfaceId = interfaceId
                        && (body.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = implementer
                                && conformance.InterfaceId = interfaceId
                                && conformance.InterfaceArguments = erased.InterfaceArguments)))
                | _ -> noErasedPack value

            let invalidErasedPackOrigins =
                let arguments (values: MirValue list) =
                    values
                    |> List.forall (fun (value: MirValue) ->
                        match value.Kind with
                        | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                            validErasedPackExpression true packed
                        | _ -> validErasedPackExpression false value)

                effectiveFunctions
                |> List.exists (fun function' ->
                    function'.Blocks
                    |> List.exists (fun block ->
                        (block.Instructions
                         |> List.exists (function
                             | MirStoreLocal(_, value)
                             | MirStoreField(_, _, value)
                             | MirEvaluate value -> not (validErasedPackExpression false value)
                             | _ -> false))
                        || (match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> not (validErasedPackExpression false value)
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> not (arguments values)
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                not (arguments [ receiver; additional ])
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                not (arguments [ receiver; index; value ])
                            | _ -> false)))

            let invalidInterfaceMetadata =
                let runtimeInterfaceIds =
                    body.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

                let effectiveMethodRelations selected (method': MirInterfaceMethod) =
                    RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
                    |> Result.toOption

                let validRelationApplication
                    (method': MirInterfaceMethod)
                    (application: AssociatedRelationApplication)
                    =
                    let offset = if method'.HasReceiver then 1 else 0

                    let valid place =
                        let rootType =
                            match place.Root with
                            | ReceiverRoot when method'.HasReceiver -> List.tryHead method'.ParameterTypes
                            | ParameterRoot index when index >= 0 ->
                                List.tryItem (index + offset) method'.ParameterTypes
                            | ResultRoot -> Some method'.ResultType
                            | _ -> None

                        rootType |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path)

                    valid application.Target && valid application.Source

                let validAssociatedDescriptor descriptor =
                    RelationDescriptor.validateSignature true [ Change ] descriptor |> List.isEmpty
                    && (descriptor
                        |> RelationDescriptor.relations
                        |> List.collect RelationDescriptor.places
                        |> List.forall (fun place ->
                            match place.Root with
                            | ResultRoot
                            | ReceiverRoot -> true
                            | ParameterRoot _ -> false))

                (effectiveFunctions
                 |> List.exists (fun function' ->
                     RelationDescriptor.validateSignature
                         function'.HasReceiver
                         (function'.Parameters |> List.map _.Mode)
                         function'.Relations
                     |> List.isEmpty
                     |> not
                     || not (
                         validBoundaryDescriptor
                             function'.HasReceiver
                             (function'.Parameters |> List.map _.Type)
                             function'.ResultType
                             function'.Relations
                     )))
                || ((expectedPhase = Specialized
                     || expectedPhase = Primitive
                     || expectedPhase = CodegenReady)
                    && (not body.OpaqueInterfaces.IsEmpty
                        || (body.Interfaces
                            |> List.exists (fun interface' -> not (runtimeInterfaceIds.Contains interface'.InterfaceId)))
                        || (body.Conformances
                            |> List.exists (fun conformance ->
                                not (runtimeInterfaceIds.Contains conformance.InterfaceId)))))
                || interfaceIds.Count <> body.Interfaces.Length
                || conformanceIds.Count <> body.Conformances.Length
                || (body.Conformances
                    |> List.map (fun conformance ->
                        conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.Conformances.Length
                || interfaceMethods.Count
                   <> (body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
                || (body.Interfaces
                    |> List.exists (fun interface' ->
                        interface'.AssociatedRelations.Length
                        <> (interface'.AssociatedRelations |> List.map fst |> Set.ofList |> Set.count)
                        || (interface'.AssociatedRelations
                            |> List.exists (fun (_, value) ->
                                match value with
                                | ExactRelation descriptor -> not (RelationDescriptor.isAssociatedPreset descriptor)
                                | ForwardedRelation -> false))
                        || (not interface'.Parameters.IsEmpty
                            && not (
                                interface'.Parameters.Length = 1
                                && interface'.Constraints.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConsts.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                                && interface'.Methods.Length = 1
                                && interface'.Methods.Head.Parameters.IsEmpty
                                && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                                && interface'.Methods.Head.FailureType.IsNone
                                && not interface'.Methods.Head.HasDefault
                                && (if interface'.FailureConversion then
                                        interface'.Methods.Head.ParameterModes = [ Look ]
                                        && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    else
                                        not interface'.Methods.Head.HasReceiver
                                        && interface'.Methods.Head.ParameterModes = [ Take ]
                                        && interface'.Methods.Head.ResultType = builtins.Unit)
                            ))
                        || (interface'.Constraints
                            |> List.exists (fun constraint' ->
                                constraint'.Subject <> interface'.SelfTypeId
                                || not (interfaceIds.Contains constraint'.InterfaceId)
                                || (constraint'.Arguments |> List.exists (validTypes.Contains >> not))))
                        || (interface'.AssociatedTypes
                            |> List.exists (fun (identity, defaultType) ->
                                not (validTypes.Contains identity)
                                || defaultType |> Option.exists (validTypes.Contains >> not)))
                        || (interface'.AssociatedConsts
                            |> List.exists (fun (typeId, value) ->
                                not (validTypes.Contains typeId)
                                || value |> Option.exists (primitiveConst typeId >> not)))
                        || (interface'.Methods
                            |> List.exists (fun method' ->
                                method'.HasDefault
                                || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                                || method'.ParameterRoles.Length <> method'.ParameterTypes.Length
                                || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                                || (let required =
                                        if method'.FailureType.IsSome then
                                            List.zip method'.ParameterModes method'.ParameterTypes
                                            |> List.indexed
                                            |> List.choose (fun (index, (mode, typeId)) ->
                                                if mode = Take && not (dispositionCopy Set.empty typeId) then
                                                    Some index
                                                else
                                                    None)
                                        else
                                            []

                                    method'.TakeFailureDispositions |> List.map fst <> required
                                    || method'.TakeFailureDispositions
                                       |> List.exists (fun (index, values) ->
                                           values.IsEmpty
                                           || values <> (values |> List.distinct |> List.sort)
                                           || values
                                              |> List.exists (function
                                                  | Returned -> false
                                                  | Transferred typeId -> not (validTypes.Contains typeId)
                                                  | Discharged target ->
                                                      directTakeDisposition target <> Some(Discharged target)
                                                  | EnvironmentDischarged typeId ->
                                                      match Map.tryFind typeId typeDefinitions with
                                                      | Some { Kind = MirCallable contract } ->
                                                          typeId <> method'.ParameterTypes[index]
                                                          || contract.Invocation <> Take
                                                      | _ -> true
                                                  | Committed target ->
                                                      directTakeDisposition target <> Some(Committed target)
                                                  | Invoked typeId ->
                                                      match Map.tryFind typeId typeDefinitions with
                                                      | Some { Kind = MirCallable contract } ->
                                                          typeId <> method'.ParameterTypes[index]
                                                          || contract.Invocation <> Take
                                                      | _ -> true)))
                                || method'.RelationApplications.Length
                                   <> (method'.RelationApplications |> List.map _.Name |> Set.ofList |> Set.count)
                                || (RelationDescriptor.validateSignature
                                        method'.HasReceiver
                                        method'.ParameterModes
                                        method'.Relations
                                    |> List.isEmpty
                                    |> not)
                                || not (
                                    validBoundaryDescriptor
                                        method'.HasReceiver
                                        method'.ParameterTypes
                                        method'.ResultType
                                        method'.Relations
                                )
                                || (method'.RelationApplications
                                    |> List.exists (validRelationApplication method' >> not))
                                || (effectiveMethodRelations interface'.AssociatedRelations method'
                                    |> Option.forall (fun relations ->
                                        not (
                                            RelationDescriptor.validateSignature
                                                method'.HasReceiver
                                                method'.ParameterModes
                                                relations
                                            |> List.isEmpty
                                        )
                                        || not (
                                            validBoundaryDescriptor
                                                method'.HasReceiver
                                                method'.ParameterTypes
                                                method'.ResultType
                                                relations
                                        )))
                                || (method'.Pure && not method'.NoAlloc)
                                || ((method'.NoPanic || method'.NoTrap) && not method'.NoAlloc)
                                || (List.zip method'.ParameterRoles method'.ParameterModes
                                    |> List.exists (fun (role, mode) -> role <> Ordinary && mode <> Look))
                                || not (validTypes.Contains method'.ResultType)
                                || method'.ResultType = builtins.Allocator
                                || method'.FailureType
                                   |> Option.exists (fun typeId ->
                                       not (validTypes.Contains typeId)
                                       || typeId = builtins.Allocator
                                       || (Map.tryFind typeId typeDefinitions
                                           |> Option.exists (fun definition ->
                                               match definition.Kind with
                                               | MirBox _
                                               | MirList _ -> true
                                               | _ -> false)))
                                || List.zip3 method'.ParameterTypes method'.ParameterRoles method'.ParameterModes
                                   |> List.exists (fun (typeId, role, mode) ->
                                       (typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                                       || (mode <> Take
                                           && (Map.tryFind typeId typeDefinitions
                                               |> Option.exists (fun definition ->
                                                   match definition.Kind with
                                                   | MirBox _
                                                   | MirList _ -> true
                                                   | _ -> false))))
                                || (method'.ParameterTypes |> List.exists (validTypes.Contains >> not))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> true
                        | Some _ when
                            (expectedPhase = SemanticGeneric || expectedPhase = Instantiated)
                            && constructors.ContainsKey conformance.TargetTypeId
                            ->
                            false
                        | Some _ when
                            not (validTypes.Contains conformance.TargetTypeId)
                            && (expectedPhase = Instantiated
                                || (expectedPhase = SemanticGeneric
                                    && (body.FunctionApplications
                                        |> List.exists (fun application ->
                                            application.Arguments |> List.contains conformance.TargetTypeId))))
                            ->
                            false
                        | Some interface' ->
                            let slots = conformance.MethodBindings |> List.map fst

                            let substitution =
                                (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            not (validTypes.Contains conformance.TargetTypeId)
                            || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                            || List.contains builtins.Allocator conformance.InterfaceArguments
                            || (conformance.InterfaceArguments |> List.exists (validTypes.Contains >> not))
                            || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                            || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                            || conformance.AssociatedRelations.Length <> interface'.AssociatedRelations.Length
                            || (conformance.AssociatedRelations |> List.map fst)
                               <> (interface'.AssociatedRelations |> List.map fst)
                            || (conformance.AssociatedRelations
                                |> List.exists (fun (_, value) ->
                                    match value with
                                    | ExactRelation descriptor -> not (validAssociatedDescriptor descriptor)
                                    | ForwardedRelation -> false))
                            || slots.Length <> interface'.Methods.Length
                            || (slots |> Set.ofList)
                               <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                            || (conformance.AssociatedTypes |> List.exists (validTypes.Contains >> not))
                            || (interface'.Constraints
                                |> List.exists (fun prerequisite ->
                                    let subject = substituteType substitution prerequisite.Subject
                                    let arguments = prerequisite.Arguments |> List.map (substituteType substitution)

                                    body.Conformances
                                    |> List.exists (fun candidate ->
                                        candidate.TargetTypeId = subject
                                        && candidate.InterfaceId = prerequisite.InterfaceId
                                        && candidate.InterfaceArguments = arguments)
                                    |> not))
                            || (conformance.AssociatedConsts
                                |> List.exists (fun value ->
                                    not (validTypes.Contains value.Type) || not (primitiveConst value.Type value)))
                            || (conformance.MethodBindings
                                |> List.exists (fun (slot, target) ->
                                    match Map.tryFind slot interfaceMethods with
                                    | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                        if
                                            expectedPhase = Instantiated
                                            && not (Map.containsKey target functionsById)
                                            && not (Map.containsKey target importedFunctionsById)
                                        then
                                            body.FunctionApplications
                                            |> List.exists (fun application ->
                                                application.TemplateFunctionId = target
                                                && Map.containsKey application.FunctionId functionsById)
                                            |> not
                                        else
                                            (Map.tryFind target functionRoles <> Some method'.ParameterRoles
                                             || Map.tryFind target functionDispositions
                                                <> Some(
                                                    method'.TakeFailureDispositions
                                                    |> List.map (fun (index, values) ->
                                                        index,
                                                        values
                                                        |> List.map (function
                                                            | Transferred typeId ->
                                                                Transferred(substituteType substitution typeId)
                                                            | value -> value))
                                                )
                                             || (effectiveMethodRelations conformance.AssociatedRelations method'
                                                 |> Option.bind (fun expected ->
                                                     match Map.tryFind target functionsById with
                                                     | Some targetFunction when
                                                         method'.HasReceiver && not targetFunction.HasReceiver
                                                         ->
                                                         RelationDescriptor.receiverAsFirstParameter expected
                                                         |> Result.toOption
                                                     | _ -> Some expected)
                                                 |> Option.forall (fun expected ->
                                                     Map.tryFind target functionRelations
                                                     |> Option.exists (RelationDescriptor.refines expected)
                                                     |> not))
                                             || ((method'.Pure || method'.NoAlloc)
                                                 && not (effectFunctionSafe method'.Pure Set.empty target))
                                             || (method'.NonBlocking && not (functionNonBlocking Set.empty target))
                                             || (method'.NoPanic && not (functionExitSafe true false Set.empty target))
                                             || (method'.NoTrap && not (functionExitSafe false true Set.empty target))
                                             || (match Map.tryFind target signatures with
                                                 | Some(modes, parameters, result, failure) ->
                                                     let expectedFailure =
                                                         method'.FailureType
                                                         |> Option.map (substituteType substitution)

                                                     modes <> method'.ParameterModes
                                                     || parameters
                                                        <> (method'.ParameterTypes
                                                            |> List.map (substituteType substitution))
                                                     || result <> substituteType substitution method'.ResultType
                                                     || (failure <> expectedFailure
                                                         && not (
                                                             failure.IsNone
                                                             && expectedFailure
                                                                |> Option.exists (fun typeId ->
                                                                    Map.tryFind typeId typeDefinitions
                                                                    |> Option.exists (fun definition ->
                                                                        definition.Name = "Never"
                                                                        && definition.Kind = MirUnion
                                                                        && definition.Cases.IsEmpty))
                                                         ))
                                                 | None -> true))
                                    | _ -> true))))

            let rec hasValueCycle visiting typeId =
                if Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        hasValueCycle (Set.add typeId visiting) array.ElementTypeId
                    | None -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

            let rec containsBox visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> containsBox (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> containsBox (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && containsBox (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let directContainer typeId =
                Map.tryFind typeId typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirList _
                    | MirOwnedArray _
                    | MirSmallList _ -> true
                    | _ -> false)

            let closureEnvironmentOwners =
                let rec owners (value: MirValue) =
                    let many values = values |> List.collect owners

                    match value.Kind with
                    | MirClosedThunk(_, captures, _, _, _) ->
                        [ match captures with
                          | (field, _) :: _ -> yield! Map.tryFind field fields |> Option.toList |> List.map fst
                          | [] -> ()
                          yield! captures |> List.map snd |> many ]
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values, _)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values -> many values
                    | MirCallableCall(callable, values) -> many (callable :: values)
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _)
                    | MirAwait nested
                    | MirFixedArrayRepeat(nested, _) -> owners nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirProduct(_, fields) -> fields |> List.map snd |> many
                    | _ -> []

                let blockValues (block: MirBlock) =
                    [ yield!
                          block.Instructions
                          |> List.choose (function
                              | MirStoreLocal(_, value)
                              | MirStoreField(_, _, value)
                              | MirEvaluate value -> Some value
                              | _ -> None)

                      match block.Terminator with
                      | Some(MirReturn value)
                      | Some(MirFail value)
                      | Some(MirTryResult(value, _, _, _, _))
                      | Some(MirBranch(value, _, _)) -> yield value
                      | Some(MirInvoke(_, values, _, _))
                      | Some(MirInvokeNoPanic(_, values, _))
                      | Some(MirInvokePanic(_, values, _, _))
                      | Some(MirInvokeFailurePanic(_, values, _, _, _))
                      | Some(MirInterfaceInvoke(_, _, _, values, _, _, _))
                      | Some(MirInterfaceInvokeNoPanic(_, _, _, values, _, _))
                      | Some(MirInterfaceInvokePanic(_, _, _, values, _, _, _))
                      | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _, _))
                      | Some(MirBoxCreate(_, _, values, _, _))
                      | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> yield! values
                      | Some(MirListReserve(receiver, additional, _, _))
                      | Some(MirSystemListReserve(receiver, additional, _, _))
                      | Some(MirSmallListAdd(receiver, additional, _, _)) -> yield! [ receiver; additional ]
                      | Some(MirSmallListSet(receiver, index, value, _, _)) -> yield! [ receiver; index; value ]
                      | Some(MirCallableInvoke(callable, values, _, _, _)) -> yield! callable :: values
                      | _ -> () ]

                effectiveFunctions
                |> List.collect (_.Blocks >> List.collect blockValues >> List.collect owners)
                |> Set.ofList

            let rec ownsStorage visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> ownsStorage (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> ownsStorage (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && ownsStorage (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let invalidTypeShape (definition: MirTypeDefinition) =
                match definition.Kind with
                | MirStruct
                | MirViewStruct -> not definition.Cases.IsEmpty
                | MirTuple elements ->
                    not definition.Cases.IsEmpty
                    || elements.Length <> definition.Fields.Length
                    || List.exists2
                        (fun element (field: MirFieldDefinition) -> element <> field.Type)
                        elements
                        definition.Fields
                | MirEnum ->
                    not definition.Fields.IsEmpty
                    || definition.Cases.IsEmpty
                    || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                | MirFlagsEnum -> true
                | MirUnion -> not definition.Fields.IsEmpty
                | MirOpaque representation ->
                    if definition.Name = "<SmallList.IntoIter>" then
                        not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || not (validTypes.Contains representation)
                    else
                        definition.Fields.Length <> 1
                        || definition.Fields.Head.Type <> representation
                        || not definition.Cases.IsEmpty
                | MirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
                | MirRawPointer(_, payload) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validTypes.Contains payload)
                | MirCFunctionPointer(_, parameters, result) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || (parameters |> List.exists (validTypes.Contains >> not))
                    || not (validTypes.Contains result)
                | MirCallable contract ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || definition.MoveOnlyRoot <> (contract.Invocation = Take)
                    || (contract.ParameterTypes |> List.exists (validTypes.Contains >> not))
                    || not (validTypes.Contains contract.ResultType)
                    || (contract.FailureType |> Option.exists (validTypes.Contains >> not))
                    || (contract.Scoped && contract.Escaping)
                    || contract.ParameterModes.Length <> contract.ParameterTypes.Length
                | MirBox payload ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validTypes.Contains payload)
                    || payload = builtins.Allocator

                    || containsBox Set.empty payload
                | MirList payload
                | MirOwnedArray payload
                | MirShared payload
                | MirWeak payload
                | MirAtomic payload ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validTypes.Contains payload)
                    || payload = builtins.Allocator
                | MirSmallList(payload, storage, capacity) ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || capacity = 0UL
                    || not (validTypes.Contains payload)
                    || not (fixedArrays.ContainsKey storage)
                    || fixedArrays[storage].ElementTypeId <> payload
                    || fixedArrays[storage].Length <> capacity
                    || payload = builtins.Allocator
                | MirView payload
                | MirMutView payload
                | MirSpan payload
                | MirMutableSpan payload ->
                    not definition.Fields.IsEmpty
                    || not definition.Cases.IsEmpty
                    || not (validTypes.Contains payload)
                    || payload = builtins.Allocator

            if invalidTransferPlacement then
                let retirements =
                    effectiveFunctions
                    |> List.collect (fun function' ->
                        function'.Blocks
                        |> List.collect (fun block ->
                            block.Instructions
                            |> List.indexed
                            |> List.choose (fun (index, instruction) ->
                                match instruction with
                                | MirRetireLocal(local, ownerType) ->
                                    let moved =
                                        block.Instructions
                                        |> List.take index
                                        |> List.choose (function
                                            | MirStoreLocal(_,
                                                            { Kind = MirField({ Kind = MirLoadLocal owner }, field) }) when
                                                owner = local
                                                ->
                                                Some(FieldId.value field)
                                            | _ -> None)

                                    let fields =
                                        Map.tryFind ownerType typeDefinitions
                                        |> Option.map (fun definition ->
                                            definition.Fields |> List.map (fun field -> FieldId.value field.FieldId))

                                    Some(
                                        FunctionId.value function'.FunctionId,
                                        BlockId.value block.Id,
                                        LocalId.value local,
                                        TypeId.value ownerType,
                                        fields,
                                        moved
                                    )
                                | _ -> None)))

                Error $"MIR056 invalid storage transfer placement phase={expectedPhase} retirements={retirements}"
            elif invalidTakeDispositions then
                Error "MIR057 invalid fallible Take disposition"
            elif invalidGenericMetadata then
                Error "MIR030 invalid generic application metadata"
            elif
                (body.ImportedFunctions
                 |> List.exists (fun function' ->
                     function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)))
                || (body.Interfaces
                    |> List.collect _.Methods
                    |> List.exists (fun method' ->
                        method'.NonBlocking <> (method'.Blocking = BlockingPolicy.NonBlocking)))
                || (typeDefinitions
                    |> Map.values
                    |> Seq.exists (fun definition ->
                        match definition.Kind with
                        | MirCallable contract ->
                            contract.NonBlocking <> (contract.Blocking = BlockingPolicy.NonBlocking)
                        | _ -> false))
            then
                Error "MIR059 invalid finite effect or Blocking metadata"
            elif
                effectiveFunctions
                |> List.exists (fun function' ->
                    (function'.Pure && not function'.NoAlloc)
                    || ((function'.Pure || function'.NoAlloc)
                        && not (effectFunctionSafe function'.Pure Set.empty function'.FunctionId))
                    || (function'.NonBlocking
                        && not (functionNonBlocking Set.empty function'.FunctionId))
                    || function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)
                    || not (
                        EffectFacts.within
                            { Domains = function'.Effects
                              Blocking = function'.Blocking }
                            (functionBodyEffectFacts function'.FunctionId)
                    ))
            then
                let function' =
                    effectiveFunctions
                    |> List.find (fun function' ->
                        (function'.Pure && not function'.NoAlloc)
                        || ((function'.Pure || function'.NoAlloc)
                            && not (effectFunctionSafe function'.Pure Set.empty function'.FunctionId))
                        || (function'.NonBlocking
                            && not (functionNonBlocking Set.empty function'.FunctionId))
                        || function'.NonBlocking <> (function'.Blocking = BlockingPolicy.NonBlocking)
                        || not (
                            EffectFacts.within
                                { Domains = function'.Effects
                                  Blocking = function'.Blocking }
                                (functionBodyEffectFacts function'.FunctionId)
                        ))

                Error $"MIR059 function #{FunctionId.value function'.FunctionId} exceeds declared effect ceiling"
            elif invalidDriveExecutionContract then
                Error "MIR084 invalid DriveExecution structural contract"
            elif
                typeDefinitions.Count <> effectiveTypes.Length
                || fixedArrays.Count <> body.FixedArrays.Length
                || (body.FixedArrays
                    |> List.map (fun array -> array.ElementTypeId, array.Length)
                    |> Set.ofList
                    |> Set.count)
                   <> body.FixedArrays.Length
                || (body.FixedArrays
                    |> List.exists (fun array ->
                        array.TypeId = array.ElementTypeId
                        || typeDefinitions.ContainsKey array.TypeId
                        || not (validTypes.Contains array.ElementTypeId)
                        || hasValueCycle Set.empty array.TypeId))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        definition.TypeId = builtins.I32
                        || definition.TypeId = builtins.U8
                        || definition.TypeId = builtins.USize
                        || definition.TypeId = builtins.Bool
                        || definition.TypeId = builtins.Unit
                        || definition.TypeId = builtins.StringView
                        || definition.TypeId = builtins.Allocator
                        || definition.TypeId = builtins.Box
                        || definition.TypeId = builtins.AllocError
                        || definition.TypeId = builtins.View
                        || definition.TypeId = builtins.MutView
                        || definition.TypeId = builtins.Span
                        || definition.TypeId = builtins.MutableSpan
                        || definition.TypeId = builtins.List
                        || definition.TypeId = builtins.SmallList
                        || definition.TypeId = builtins.SmallListIterator
                        || definition.TypeId = builtins.OwnedArray))
                || cases.Count
                   <> (effectiveTypes |> List.sumBy (fun definition -> definition.Cases.Length))
                || fields.Count
                   <> (effectiveTypes
                       |> List.sumBy (fun definition ->
                           definition.Fields.Length
                           + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        let opaqueAllocator =
                            match definition.Kind with
                            | MirOpaque representation -> representation = builtins.Allocator
                            | _ -> false

                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field ->
                            not (validTypes.Contains field.Type)
                            || (field.Type = builtins.Allocator
                                && not opaqueAllocator
                                && not (closureEnvironmentOwners.Contains definition.TypeId)))))
                || (effectiveTypes |> List.exists invalidTypeShape)
                || (effectiveTypes
                    |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
            then
                Error "MIR019 invalid type definitions"
            elif invalidHiddenInterfaceMetadata then
                Error "MIR060 hidden type in interface or conformance metadata"
            elif invalidSourceMetadata.IsSome then
                Error $"MIR064 invalid source map metadata: {invalidSourceMetadata.Value}"
            elif invalidAccessMetadata then
                Error "MIR061 invalid access summary path"
            elif invalidInterfaceMetadata then
                Error "MIR027 invalid interface or conformance identity"
            elif invalidOpaqueMetadata then
                Error "MIR058 invalid opaque static metadata"
            elif invalidOpaquePackOrigins then
                Error "MIR058 invalid opaque static pack origin"
            elif invalidOpaqueTypePositions then
                Error "MIR058 invalid opaque static type position"
            elif invalidErasedMetadata then
                Error "MIR060 invalid erased interface metadata"
            elif invalidErasedPackOrigins then
                Error "MIR060 invalid erased interface pack origin"
            elif invalidErasedTypePositions then
                Error "MIR060 invalid erased interface type position"
            elif
                invalidCleanupRoles
                || signatures.Count <> effectiveFunctions.Length + body.ImportedFunctions.Length
                || bodyIds.Count <> effectiveFunctions.Length
                || (localIds |> Set.ofList |> Set.count) <> localIds.Length
                || (match body.RequireExecutableEntry, body.MainFunctionId with
                    | false, None -> false
                    | false, Some _
                    | true, None -> true
                    | true, Some main ->
                        match Map.tryFind main signatures, Map.tryFind main functionRoles with
                        | Some([], [], result, None), Some [] when result = builtins.I32 -> false
                        | Some([ Look ], [ allocator ], result, None), Some [ StorageDestination ] when
                            allocator = builtins.Allocator && result = builtins.I32
                            ->
                            false
                        | _ -> true)
            then
                Error "MIR009 invalid function identity"
            else
                let cleanupFlowResults =
                    effectiveFunctions
                    |> List.map (fun function' ->
                        verifyCleanupFlow function'
                        |> Result.map (fun protectedAtExit -> function'.FunctionId, protectedAtExit))

                let cleanupFlowProblem =
                    cleanupFlowResults
                    |> List.tryPick (function
                        | Error problem -> Some problem
                        | Ok _ -> None)

                let protectedOwnersByFunction =
                    cleanupFlowResults
                    |> List.choose (function
                        | Ok result -> Some result
                        | Error _ -> None)
                    |> Map.ofList

                let executionByFunction =
                    effectiveFunctions
                    |> List.map (fun function' -> function'.FunctionId, function'.Execution)
                    |> Map.ofList

                let verifyFunction (function': MirFunction) =
                    let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

                    let protectedOwners blockId =
                        protectedOwnersByFunction
                        |> Map.tryFind function'.FunctionId
                        |> Option.bind (Map.tryFind blockId)
                        |> Option.defaultValue Set.empty

                    let rec containsAwait (value: MirValue) =
                        let any values = values |> List.exists containsAwait

                        match value.Kind with
                        | MirAwait _ -> true
                        | MirCall(_, values)
                        | MirInterfaceCall(_, _, _, values, _)
                        | MirSumCase(_, _, values) -> any values
                        | MirClosedThunk(_, captures, _, _, _) -> captures |> List.map snd |> any
                        | MirTransfer(_, _, nested)
                        | MirOpaquePack(_, nested)
                        | MirErasedPack(_, _, nested)
                        | MirPass(_, _, _, _, nested)
                        | MirUnary(_, nested)
                        | MirField(nested, _)
                        | MirCaseTest(nested, _)
                        | MirCasePayload(nested, _, _) -> containsAwait nested
                        | MirBinary(left, _, right) -> containsAwait left || containsAwait right
                        | MirProduct(_, fields) -> fields |> List.exists (snd >> containsAwait)
                        | MirFixedArrayValue values -> any values
                        | MirFixedArrayRepeat(value, _) -> containsAwait value
                        | _ -> false

                    let values =
                        function'.Blocks
                        |> List.collect (fun block ->
                            [ yield!
                                  block.Instructions
                                  |> List.choose (function
                                      | MirStoreLocal(_, value)
                                      | MirStoreField(_, _, value)
                                      | MirEvaluate value -> Some value
                                      | _ -> None)

                              match block.Terminator with
                              | Some(MirReturn value)
                              | Some(MirFail value)
                              | Some(MirTryResult(value, _, _, _, _))
                              | Some(MirBranch(value, _, _)) -> yield value
                              | Some(MirInvoke(_, arguments, _, _))
                              | Some(MirInvokeNoPanic(_, arguments, _))
                              | Some(MirInvokePanic(_, arguments, _, _))
                              | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                              | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                              | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                              | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                              | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
                              | Some(MirBoxCreate(_, _, arguments, _, _))
                              | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> yield! arguments
                              | Some(MirListReserve(left, right, _, _))
                              | Some(MirSystemListReserve(left, right, _, _))
                              | Some(MirSmallListAdd(left, right, _, _))
                              | Some(MirCheckedBinary(left, _, right, _, _, _)) ->
                                  yield left
                                  yield right
                              | Some(MirCheckedRefCount(_, operand, _, _, _)) -> yield operand
                              | Some(MirSmallListSet(first, second, third, _, _)) ->
                                  yield first
                                  yield second
                                  yield third
                              | _ -> () ])

                    let hasAwait = values |> List.exists containsAwait

                    let suspendPoints =
                        function'.Blocks
                        |> List.collect (fun block ->
                            block.Instructions
                            |> List.choose (function
                                | MirSuspendPoint(point, _, locals, _, _, _) -> Some(point, locals)
                                | _ -> None))

                    let validAsyncPhase =
                        (expectedPhase = SemanticGeneric
                         || expectedPhase = Instantiated
                         || function'.Execution <> Selectable)
                        && (expectedPhase = SemanticGeneric
                            || expectedPhase = Instantiated
                            || expectedPhase = Specialized
                            || not hasAwait)
                        && ((expectedPhase = Primitive || expectedPhase = CodegenReady)
                            || suspendPoints.IsEmpty)
                        && (if
                                expectedPhase <> SemanticGeneric
                                && expectedPhase <> Instantiated
                                && function'.Execution = Direct
                            then
                                not hasAwait && suspendPoints.IsEmpty
                            else
                                true)
                        && MirAsync.frameValid expectedPhase executionByFunction function'

                    let borrowedStorageParameters =
                        function'.Parameters
                        |> List.choose (fun parameter ->
                            if parameter.Mode = Take then
                                None
                            else
                                Some parameter.LocalId)
                        |> Set.ofList

                    let provenanceTypes =
                        (function'.Parameters
                         |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                        @ (function'.Blocks
                           |> List.collect (fun block ->
                               block.Instructions
                               |> List.choose (function
                                   | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                                   | _ -> None)))
                        |> Map.ofList

                    let rec containsLoad (value: MirValue) =
                        let any values = values |> List.exists containsLoad

                        match value.Kind with
                        | MirLoadLocal local ->
                            Map.tryFind local provenanceTypes |> Option.exists (isMustDrop Set.empty)
                        | MirCall(_, values)
                        | MirInterfaceCall(_, _, _, values, _)
                        | MirSumCase(_, _, values) -> any values
                        | MirPass(_, _, _, _, value)
                        | MirUnary(_, value)
                        | MirField(value, _)
                        | MirCaseTest(value, _)
                        | MirCasePayload(value, _, _) -> containsLoad value
                        | MirBinary(left, _, right) -> containsLoad left || containsLoad right
                        | MirProduct(_, fields) -> fields |> List.exists (snd >> containsLoad)
                        | MirFixedArrayValue values -> values |> List.exists containsLoad
                        | MirFixedArrayRepeat(value, _) -> containsLoad value
                        | _ -> false

                    let validOwnedLocal local typeId =
                        let stores =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (fun instruction ->
                                    match instruction with
                                    | MirStoreLocal(stored, value) when stored = local -> Some value
                                    | _ -> None))

                        not stores.IsEmpty && stores |> List.forall (fun value -> value.Type = typeId)

                    let validProvenanceInstruction (block: MirBlock) index instruction =
                        match instruction with
                        | MirDeclareLocal(local, false, typeId) when
                            isMustDrop Set.empty typeId && validOwnedLocal local typeId
                            ->
                            true
                        | MirDeclareLocal(local, mutable', typeId) when isMustDrop Set.empty typeId ->
                            match
                                block.Instructions |> List.tryItem (index + 1),
                                block.Instructions |> List.tryItem (index + 2)
                            with
                            | Some(MirStoreLocal(stored, value)),
                              Some(MirRegisterCleanup(_, MirStaticCleanup(owner, ownerType, _)))
                            | Some(MirStoreLocal(stored, value)),
                              Some(MirRegisterCleanup(_, MirIntrinsicCleanup(owner, ownerType, _)))
                            | Some(MirStoreLocal(stored, value)),
                              Some(MirRegisterCleanup(_, MirCallableCleanup(owner, ownerType))) ->
                                stored = local
                                && owner = local
                                && ownerType = typeId
                                && value.Type = typeId
                                && (not (containsLoad value)
                                    || match value.Kind with
                                       | MirCall _
                                       | MirInterfaceCall _ -> validTransferValue true value
                                       | MirUnary(MirListIntoIter, { Kind = MirTransfer(true, _, _) })
                                       | MirUnary(MirSmallListIntoIter, { Kind = MirTransfer(true, _, _) })
                                       | MirUnary(MirSharedRetain, _)
                                       | MirUnary(MirSharedDowngrade, _)
                                       | MirUnary(MirWeakUpgrade, _)
                                       | MirUnary(MirOwnedArrayFromList,
                                                  { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal _ }) }) ->
                                           true
                                       | _ -> false)
                            | Some(MirStoreLocal(stored, value)), _ ->
                                not mutable'
                                && stored = local
                                && value.Type = typeId
                                && validTransferValue true value
                                && (block.Instructions
                                    |> List.skip (index + 2)
                                    |> List.forall (function
                                        | MirRunCleanups _ -> true
                                        | _ -> false))
                                && (match block.Terminator with
                                    | Some(MirReturn { Kind = MirLoadLocal returned }) -> returned = local
                                    | _ -> false)
                            | _ -> false
                        | MirDeclareLocal(_, _, typeId) when isMustDrop Set.empty typeId -> false
                        | _ -> true

                    let validMustDropProvenance =
                        expectedPhase = Primitive
                        || expectedPhase = CodegenReady
                        || (function'.Blocks
                            |> List.forall (fun block ->
                                block.Instructions
                                |> List.indexed
                                |> List.forall (fun (index, instruction) ->
                                    validProvenanceInstruction block index instruction)))

                    let rawProvenance =
                        Provenance.verifyFunction
                            builtins
                            typeDefinitions
                            (body.TypeApplications
                             |> List.map (fun application -> application.TypeId, application)
                             |> Map.ofList)
                            (body.ImportedFunctions
                             |> List.map (fun imported -> imported.FunctionId, imported)
                             |> Map.ofList)
                            function'

                    if not validAsyncPhase then
                        Error "MIR051 invalid async phase metadata"
                    elif rawProvenance |> Result.isError then
                        rawProvenance
                    elif
                        not validMustDropProvenance
                        || parameterLocals.Count <> function'.Parameters.Length
                        || (function'.Parameters
                            |> List.exists (fun parameter ->
                                not (validTypes.Contains parameter.Type)
                                || (parameter.Role <> Ordinary && parameter.Mode <> Look)
                                || (parameter.Type = builtins.Allocator
                                    && (parameter.Role = UsingCapability || parameter.Mode <> Look))
                                || (Map.tryFind parameter.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _ -> parameter.Mode <> Take
                                        | _ -> false))))
                    then
                        Error "MIR025 invalid parameters"
                    elif
                        not (validTypes.Contains function'.ResultType)
                        || function'.ResultType = builtins.Allocator
                    then
                        Error "MIR010 invalid result type"
                    elif
                        function'.IsCleanup
                        && (function'.OwnerTypeId.IsNone
                            || function'.Parameters.Length <> 1
                            || function'.Parameters.Head.Mode <> Take
                            || function'.Parameters.Head.Type <> function'.OwnerTypeId.Value
                            || function'.ResultType <> builtins.Unit
                            || function'.FailureType.IsSome)
                    then
                        Error "MIR053 invalid cleanup function"
                    elif function'.IsCleanup && not (cleanupFunctionSafe Set.empty function'.FunctionId) then
                        Error "MIR054 effectful cleanup function"
                    elif
                        function'.FailureType
                        |> Option.exists (fun typeId ->
                            not (validTypes.Contains typeId)
                            || typeId = builtins.Allocator
                            || (Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false)))
                    then
                        Error "MIR036 invalid failure type"
                    elif function'.Blocks.IsEmpty then
                        Error "MIR011 function has no basic block"
                    else
                        let ids =
                            function'.Blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList

                        let declarations =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (function
                                    | MirDeclareLocal(local, mutable', type') -> Some(local, mutable', type')
                                    | _ -> None))

                        let localEntries =
                            (function'.Parameters
                             |> List.map (fun parameter -> parameter.LocalId, parameter.Mode <> Look, parameter.Type))
                            @ declarations

                        let locals =
                            localEntries |> List.map (fun (local, _, type') -> local, type') |> Map.ofList

                        let mutableLocals =
                            localEntries
                            |> List.choose (fun (local, mutable', _) -> if mutable' then Some local else None)
                            |> Set.ofList

                        if
                            ids.Count <> function'.Blocks.Length
                            || locals.Count <> localEntries.Length
                            || (declarations
                                |> List.exists (fun (_, _, type') ->
                                    not (validTypes.Contains type') || type' = builtins.Allocator))
                        then
                            Error
                                $"MIR012 invalid block/local identity blocks={ids.Count}/{function'.Blocks.Length}; locals={locals.Count}/{localEntries.Length}; invalidDeclarations={declarations
                                                                                                                                                                                      |> List.filter (fun (_, _, type') -> not (validTypes.Contains type') || type' = builtins.Allocator)}"
                        else
                            let boundaryProblem, _ =
                                verifyBoundaryLoans
                                    builtins
                                    constructors
                                    typeApplications
                                    typeDefinitions
                                    fixedArrays
                                    functionsById
                                    (body.ImportedFunctions
                                     |> List.map (fun imported -> imported.FunctionId, imported)
                                     |> Map.ofList)
                                    interfaceMethods
                                    body.Conformances
                                    mutableLocals
                                    function'

                            let mutable problem = boundaryProblem

                            let blocks =
                                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let rec validCleanupValue (value: MirValue) =
                                (value.Type = builtins.I32
                                 || value.Type = builtins.I64
                                 || value.Type = builtins.U8
                                 || value.Type = builtins.U16
                                 || value.Type = builtins.U32
                                 || value.Type = builtins.USize
                                 || value.Type = builtins.Bool)
                                && (match value.Kind with
                                    | MirInt32Constant _
                                    | MirInt64Constant _
                                    | MirUnsignedConstant _
                                    | MirBooleanConstant _
                                    | MirLoadLocal _ -> true
                                    | _ -> false)

                            let validExpandedCleanupInstruction =
                                function
                                | MirEvaluate value ->
                                    match value.Kind with
                                    | MirCall(target, [ argument ]) when
                                        value.Type = builtins.Unit
                                        && ((Map.tryFind target functionsById |> Option.exists _.IsCleanup)
                                            || importedCleanup argument.Type target)
                                        ->
                                        match argument.Kind with
                                        | MirPass(0, Take, true, None, passed) ->
                                            match passed.Kind with
                                            | MirLoadLocal owner when argument.Type = passed.Type ->
                                                Map.tryFind owner locals = Some passed.Type
                                                && ((Map.tryFind target functionsById
                                                     |> Option.exists (fun cleanup ->
                                                         cleanup.IsCleanup
                                                         && cleanup.OwnerTypeId = Some passed.Type
                                                         && cleanup.Parameters.Length = 1
                                                         && cleanup.Parameters.Head.Mode = Take
                                                         && cleanup.Parameters.Head.Type = passed.Type
                                                         && cleanup.ResultType = builtins.Unit
                                                         && cleanup.FailureType.IsNone))
                                                    || importedCleanup passed.Type target)
                                            | _ -> false
                                        | _ -> false
                                    | MirCall(target, arguments) when value.Type = builtins.Unit ->
                                        Map.tryFind target functionsById
                                        |> Option.exists (fun deferred ->
                                            not deferred.IsCleanup
                                            && deferred.ResultType = builtins.Unit
                                            && deferred.FailureType.IsNone
                                            && cleanupFunctionSafe Set.empty target
                                            && deferred.Parameters.Length = arguments.Length
                                            && (List.zip deferred.Parameters arguments
                                                |> List.forall (fun (parameter, argument) ->
                                                    match argument.Kind with
                                                    | MirPass(_, mode, retires, None, { Kind = MirLoadLocal local }) ->
                                                        mode = parameter.Mode
                                                        && retires = (mode = Take)
                                                        && argument.Type = parameter.Type
                                                        && Map.tryFind local locals = Some parameter.Type
                                                    | _ -> false)))
                                    | MirUnary(operation,
                                               { Kind = MirTransfer(true,
                                                                    None,
                                                                    { Kind = MirLoadLocal owner
                                                                      Type = ownerType })
                                                 Type = transferType }) when
                                        value.Type = builtins.Unit
                                        && transferType = ownerType
                                        && Map.tryFind owner locals = Some ownerType
                                        && validIntrinsicCleanup ownerType operation
                                        ->
                                        true
                                    | _ -> false
                                | _ -> false

                            let panicContinuation target =
                                Map.tryFind target blocks
                                |> Option.exists (fun block ->
                                    block.Terminator = Some MirPanic
                                    && (if expectedPhase = Primitive || expectedPhase = CodegenReady then
                                            block.Instructions
                                            |> List.forall (function
                                                | MirStorageReclaim _ -> true
                                                | MirStoreLocal(local, value) ->
                                                    mutableLocals.Contains local
                                                    && Map.tryFind local locals = Some value.Type
                                                    && validCleanupValue value
                                                | MirStoreField(local, _, value) ->
                                                    mutableLocals.Contains local && validCleanupValue value
                                                | instruction -> validExpandedCleanupInstruction instruction)
                                        else
                                            block.Instructions.IsEmpty))

                            let predecessors =
                                function'.Blocks
                                |> List.collect (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(_, _, success, failure))
                                    | Some(MirInterfaceInvoke(_, _, _, _, success, failure, _))
                                    | Some(MirBoxCreate(_, _, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                                    | Some(MirListReserve(_, _, success, failure))
                                    | Some(MirSystemListReserve(_, _, success, failure))
                                    | Some(MirSmallListAdd(_, _, success, failure))
                                    | Some(MirSmallListSet(_, _, _, success, failure))
                                    | Some(MirTryResult(_, _, success, _, failure))
                                    | Some(MirBranch(_, success, failure)) -> [ success, block.Id; failure, block.Id ]
                                    | Some(MirCheckedBinary(_, _, _, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirCheckedRefCount(_, _, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokePanic(_, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeNoPanic(_, _, success)) -> [ success, block.Id ]
                                    | Some(MirInterfaceInvokeNoPanic(_, _, _, _, success, interfaceArguments)) ->
                                        [ success, block.Id ]
                                    | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic, interfaceArguments)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                                        [ success, block.Id; failure, block.Id; panic, block.Id ]
                                    | Some(MirInterfaceInvokeFailurePanic(_,
                                                                          _,
                                                                          _,
                                                                          _,
                                                                          success,
                                                                          failure,
                                                                          panic,
                                                                          interfaceArguments)) ->
                                        [ success, block.Id; failure, block.Id; panic, block.Id ]
                                    | Some(MirCallableInvoke(_, _, success, failure, panic)) ->
                                        [ yield success, block.Id
                                          yield!
                                              failure |> Option.map (fun target -> target, block.Id) |> Option.toList
                                          yield! panic |> Option.map (fun target -> target, block.Id) |> Option.toList ]
                                    | Some(MirGoto target) -> [ target, block.Id ]
                                    | _ -> [])
                                |> List.groupBy fst
                                |> List.map (fun (target, entries) -> target, entries |> List.map snd |> Set.ofList)
                                |> Map.ofList

                            let entryBlock = function'.Blocks.Head.Id
                            let blockIds = function'.Blocks |> List.map _.Id |> Set.ofList
                            let mutable reachableBlocks = Set.singleton entryBlock
                            let mutable reachabilityChanged = true

                            while reachabilityChanged do
                                let next =
                                    blockIds
                                    |> Seq.fold
                                        (fun reachable block ->
                                            let incoming =
                                                Map.tryFind block predecessors |> Option.defaultValue Set.empty

                                            if not (Set.intersect incoming reachableBlocks |> Set.isEmpty) then
                                                Set.add block reachable
                                            else
                                                reachable)
                                        reachableBlocks

                                reachabilityChanged <- next <> reachableBlocks
                                reachableBlocks <- next

                            let mutable dominators =
                                blockIds
                                |> Seq.map (fun block ->
                                    block,
                                    if block = entryBlock then Set.singleton entryBlock
                                    elif reachableBlocks.Contains block then reachableBlocks
                                    else Set.empty)
                                |> Map.ofSeq

                            let mutable dominatorsChanged = true

                            while dominatorsChanged do
                                let next =
                                    blockIds
                                    |> Seq.map (fun block ->
                                        if block = entryBlock then
                                            block, Set.singleton entryBlock
                                        elif not (reachableBlocks.Contains block) then
                                            block, Set.empty
                                        else
                                            let incoming =
                                                Map.tryFind block predecessors |> Option.defaultValue Set.empty

                                            let shared =
                                                match incoming |> Set.toList with
                                                | [] -> Set.empty
                                                | first :: rest ->
                                                    rest
                                                    |> List.fold
                                                        (fun shared predecessor ->
                                                            Set.intersect shared dominators[predecessor])
                                                        dominators[first]

                                            block, Set.add block shared)
                                    |> Map.ofSeq

                                dominatorsChanged <- next <> dominators
                                dominators <- next

                            let dominates source target =
                                reachableBlocks.Contains source
                                && reachableBlocks.Contains target
                                && (Map.tryFind target dominators |> Option.exists (Set.contains source))

                            let dedicatedEdges predecessor success failure =
                                success <> failure
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)

                            let dedicatedEdge predecessor successor =
                                Map.tryFind successor predecessors = Some(Set.singleton predecessor)

                            let dedicatedPanicEdges predecessor success failure panic =
                                success <> failure
                                && success <> panic
                                && failure <> panic
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind panic predecessors = Some(Set.singleton predecessor)

                            let invokeValues =
                                function'.Blocks
                                |> List.choose (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(target, _, success, failure)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInvokeFailurePanic(target, _, success, failure, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInterfaceInvoke(subject,
                                                              interfaceId,
                                                              slot,
                                                              arguments,
                                                              success,
                                                              failure,
                                                              interfaceArguments))
                                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                          interfaceId,
                                                                          slot,
                                                                          arguments,
                                                                          success,
                                                                          failure,
                                                                          _,
                                                                          interfaceArguments)) ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when owner = interfaceId ->
                                            match
                                                interfaceCallSubstitution
                                                    substituteType
                                                    interface'
                                                    method'
                                                    methodArguments
                                                    interfaceArguments
                                                    subject
                                                    (arguments |> List.map _.Type),
                                                method'.FailureType
                                            with
                                            | Some substitution, Some failureType ->
                                                Some(
                                                    block.Id,
                                                    (substituteType substitution method'.ResultType,
                                                     substituteType substitution failureType,
                                                     success,
                                                     failure)
                                                )
                                            | _ -> None
                                        | _ -> None
                                    | Some(MirInvokePanic(target, _, success, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInvokeNoPanic(target, _, success)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInterfaceInvokePanic(subject,
                                                                   interfaceId,
                                                                   slot,
                                                                   arguments,
                                                                   success,
                                                                   _,
                                                                   interfaceArguments)) ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            interfaceCallSubstitution
                                                substituteType
                                                interface'
                                                method'
                                                methodArguments
                                                interfaceArguments
                                                subject
                                                (arguments |> List.map _.Type)
                                            |> Option.map (fun substitution ->
                                                let successType = substituteType substitution method'.ResultType
                                                block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInterfaceInvokeNoPanic(subject,
                                                                     interfaceId,
                                                                     slot,
                                                                     arguments,
                                                                     success,
                                                                     interfaceArguments)) ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            interfaceCallSubstitution
                                                substituteType
                                                interface'
                                                method'
                                                methodArguments
                                                interfaceArguments
                                                subject
                                                (arguments |> List.map _.Type)
                                            |> Option.map (fun substitution ->
                                                let successType = substituteType substitution method'.ResultType
                                                block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirCallableInvoke(callable, _, success, failure, _)) ->
                                        match Map.tryFind callable.Type typeDefinitions with
                                        | Some { Kind = MirCallable contract } ->
                                            match failure, contract.FailureType with
                                            | Some failed, Some failureType ->
                                                Some(block.Id, (contract.ResultType, failureType, success, failed))
                                            | None, None ->
                                                Some(block.Id, (contract.ResultType, builtins.I32, success, success))
                                            | _ -> None
                                        | Some _ -> None
                                        | None -> None
                                    | Some(MirBoxCreate(_, boxType, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, boxType, _, success, failure)) ->
                                        Some(block.Id, (boxType, builtins.AllocError, success, failure))
                                    | Some(MirListReserve(_, _, success, failure))
                                    | Some(MirSystemListReserve(_, _, success, failure)) ->
                                        Some(block.Id, (builtins.Unit, builtins.AllocError, success, failure))
                                    | Some(MirSmallListSet(receiver, _, _, success, failure)) ->
                                        match Map.tryFind receiver.Type typeDefinitions with
                                        | Some { Kind = MirSmallList(payload, _, _) }
                                        | Some { Kind = MirOwnedArray payload } ->
                                            Some(block.Id, (payload, builtins.I32, success, failure))
                                        | _ -> None
                                    | Some(MirCheckedBinary(_, _, _, resultType, success, panic)) ->
                                        Some(block.Id, (resultType, builtins.I32, success, panic))
                                    | Some(MirCheckedRefCount(_, _, resultType, success, panic)) ->
                                        Some(block.Id, (resultType, builtins.I32, success, panic))
                                    | _ -> None)
                                |> Map.ofList

                            let incoming =
                                Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>()

                            let queue = Queue<BlockId>()
                            let reached = HashSet<BlockId>()

                            let storageAvailable available =
                                available
                                |> Set.filter (fun local ->
                                    Map.tryFind local locals
                                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _
                                        | MirList _ -> true
                                        | _ -> false))

                            let mergeIncoming target (assigned, available, facts) =
                                match incoming.TryGetValue target with
                                | true, (knownAssigned, knownAvailable, knownFacts) ->
                                    if storageAvailable knownAvailable <> storageAvailable available then
                                        problem <- Some "MIR043 storage ownership differs across control-flow join"
                                    else
                                        let next =
                                            Set.intersect knownAssigned assigned,
                                            Set.intersect knownAvailable available,
                                            Set.intersect knownFacts facts

                                        if next <> (knownAssigned, knownAvailable, knownFacts) then
                                            incoming[target] <- next
                                            queue.Enqueue target
                                | _ ->
                                    incoming.Add(target, (assigned, available, facts))
                                    queue.Enqueue target

                            let rec hasUnauthenticatedPanicCall (value: MirValue) =
                                let nested values =
                                    values |> List.exists hasUnauthenticatedPanicCall

                                match value.Kind with
                                | MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments) ->
                                    let panics =
                                        match expectedPhase with
                                        | SemanticGeneric -> panicInterfaceMethods.Contains slot
                                        | Instantiated ->
                                            exactConformance subject interfaceId interfaceArguments
                                            |> Option.bind (fun (conformance, _) ->
                                                conformance.MethodBindings
                                                |> List.tryFind (fst >> (=) slot)
                                                |> Option.map snd)
                                            |> Option.exists panicFunctions.Contains
                                        | _ -> false

                                    panics || nested arguments
                                | MirCall(_, arguments)
                                | MirSumCase(_, _, arguments) -> nested arguments
                                | MirTransfer(_, _, operand)
                                | MirOpaquePack(_, operand)
                                | MirErasedPack(_, _, operand)
                                | MirAwait operand
                                | MirPass(_, _, _, _, operand)
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> hasUnauthenticatedPanicCall operand
                                | MirBinary(left, _, right) ->
                                    hasUnauthenticatedPanicCall left || hasUnauthenticatedPanicCall right
                                | MirProduct(_, fields) -> fields |> List.exists (snd >> hasUnauthenticatedPanicCall)
                                | MirFixedArrayValue values -> values |> List.exists hasUnauthenticatedPanicCall
                                | MirFixedArrayRepeat(value, _) -> hasUnauthenticatedPanicCall value
                                | _ -> false

                            let verify currentBlock assigned facts value =
                                if hasUnauthenticatedPanicCall value then
                                    Error "MIR039 panic-capable interface call requires a panic invoke"
                                else
                                    verifyValue
                                        builtins
                                        validTypes
                                        typeDefinitions
                                        typeApplications
                                        fixedArrays
                                        fields
                                        cases
                                        nonPanicSignatures
                                        signatures
                                        concurrencyPrimitives
                                        concurrencySignatures
                                        functionRoles
                                        interfaceMethods
                                        functionApplicationsById
                                        opaqueTypes
                                        opaqueInterfaces
                                        substituteType
                                        (cleanupFunctionSafe Set.empty)
                                        validIntrinsicCleanup
                                        (drainFunctionSafe Set.empty)
                                        callableTargetSafe
                                        (isMustDrop Set.empty)
                                        (ownsStorage Set.empty)
                                        (expectedPhase = CodegenReady)
                                        locals
                                        mutableLocals
                                        assigned
                                        facts
                                        invokeValues
                                        dominates
                                        currentBlock
                                        value

                            let rec mutablePlace (candidate: MirValue) =
                                match candidate.Kind with
                                | MirLoadLocal local -> mutableLocals.Contains local
                                | MirField(receiver, _) -> mutablePlace receiver
                                | _ -> false

                            let mutablePlaceOrScopedCallable candidate =
                                mutablePlace candidate
                                || (match candidate.Kind, Map.tryFind candidate.Type typeDefinitions with
                                    | (MirClosedThunk _ | MirFunctionAddress _), Some { Kind = MirCallable contract } ->
                                        contract.Scoped
                                    | _ -> false)

                            let verifyInvokeArguments
                                (currentBlock: BlockId)
                                (assigned: Set<LocalId>)
                                (facts: Set<MirValue * CaseId>)
                                (roles: ParameterRole list)
                                (modes: PassingMode list)
                                (types: TypeId list)
                                (arguments: MirValue list)
                                =
                                if
                                    roles.Length <> arguments.Length
                                    || modes.Length <> arguments.Length
                                    || types.Length <> arguments.Length
                                then
                                    Error "MIR002 call argument passing mode mismatch"
                                else
                                    arguments
                                    |> List.sortBy (fun argument ->
                                        match argument.Kind with
                                        | MirPass(index, _, _, _, _) -> index
                                        | _ -> -1)
                                    |> List.mapi (fun index argument ->
                                        let expectedMode = modes[index]
                                        let expectedType = types[index]

                                        let compatibleType actualType =
                                            actualType = expectedType
                                            || (roles[index] = StorageDestination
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
                                            verify currentBlock assigned facts passed
                                        | _ -> Error "MIR002 call argument passing mode mismatch")
                                    |> List.tryFind Result.isError
                                    |> Option.defaultValue (Ok())

                            let rec usesLocal local (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal candidate -> candidate = local
                                | MirCall(_, arguments)
                                | MirInterfaceCall(_, _, _, arguments, _)
                                | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                                | MirClosedThunk(_, captures, _, _, _) ->
                                    captures |> List.exists (snd >> usesLocal local)
                                | MirUnary(_, operand)
                                | MirTransfer(_, _, operand)
                                | MirOpaquePack(_, operand)
                                | MirErasedPack(_, _, operand)
                                | MirPass(_, _, _, _, operand)
                                | MirAwait operand
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> usesLocal local operand
                                | MirBinary(left, _, right) -> usesLocal local left || usesLocal local right
                                | MirProduct(_, values) -> values |> List.exists (snd >> usesLocal local)
                                | MirFixedArrayValue values -> values |> List.exists (usesLocal local)
                                | MirFixedArrayRepeat(value, _) -> usesLocal local value
                                | _ -> false

                            let rec isCopy visiting typeId =
                                if
                                    typeId = builtins.I32
                                    || typeId = builtins.I64
                                    || typeId = builtins.U8
                                    || typeId = builtins.U16
                                    || typeId = builtins.U32
                                    || typeId = builtins.USize
                                    || typeId = builtins.Bool
                                    || typeId = builtins.Unit
                                    || typeId = builtins.AllocError
                                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
                                then
                                    true
                                elif Set.contains typeId visiting then
                                    true
                                else
                                    match Map.tryFind typeId typeDefinitions with
                                    | None when fixedArrays.ContainsKey typeId ->
                                        let array = fixedArrays[typeId]
                                        array.Length = 0UL || isCopy (Set.add typeId visiting) array.ElementTypeId
                                    | None -> false
                                    | Some definition ->
                                        match definition.Kind with
                                        | MirBox _
                                        | MirList _ -> false
                                        | MirErasedInterface _ -> false
                                        | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                                        | _ ->
                                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                            |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

                            let isBox typeId =
                                Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false)

                            let callAuthority (arguments: MirValue list) =
                                let rec place projections (value: MirValue) =
                                    match value.Kind with
                                    | MirLoadLocal local ->
                                        Some
                                            { Root = local
                                              Projections = projections }
                                    | MirField(receiver, field) -> place (FieldProjection field :: projections) receiver
                                    | MirErasedPack(_, _, packed) -> place projections packed
                                    | _ -> None

                                let point = PointId.create 0

                                let facts =
                                    arguments
                                    |> List.mapi (fun index argument ->
                                        match argument.Kind with
                                        | MirPass(_, mode, _, _, passed) ->
                                            place [] passed
                                            |> Option.map (fun place ->
                                                LoanId.create (index + 1), mode, passed.Type, place)
                                        | _ -> None)
                                    |> List.choose id

                                let loans =
                                    facts
                                    |> List.choose (fun (loan, mode, typeId, place) ->
                                        if mode = Look && not (isCopy Set.empty typeId) then
                                            Some
                                                { Loan = loan
                                                  Origin = OriginId.create (LoanId.value loan)
                                                  Place = place
                                                  Kind = SharedLoan
                                                  Point = point }
                                        else
                                            None)

                                let reservations =
                                    facts
                                    |> List.choose (fun (loan, mode, _, place) ->
                                        if mode = Change then
                                            Some
                                                { Loan = loan
                                                  Place = place
                                                  ReservedAt = point
                                                  ActivatedAt = Some point
                                                  CompletedAt = None }
                                        else
                                            None)

                                let accesses =
                                    facts
                                    |> List.choose (fun (_, mode, typeId, place) ->
                                        if mode = Take && not (isCopy Set.empty typeId) then
                                            Some
                                                { Point = point
                                                  Place = place
                                                  Kind = MoveAccess }
                                        else
                                            None)

                                let solution =
                                    Relations.solve
                                        { Points = [ point ]
                                          Edges = []
                                          Loans = loans
                                          LoanUses = loans |> List.map (fun loan -> loan.Loan, point)
                                          LoanKills = []
                                          ChangeReservations = reservations
                                          Accesses = accesses
                                          DisjointPlaces = []
                                          DisjointLoans = []
                                          SharedStrongClaims = []
                                          SharedLoanBackings = []
                                          LoanCarriers = []
                                          CrossingEvidence = []
                                          CrossingDemands = []
                                          SuspensionResumePolicy = SameExecutionContextSameNativeThread
                                          SuspensionDemands = []
                                          Backings = []
                                          PlaceBackings = []
                                          Invalidations = []
                                          RegionChildren = []
                                          Marks = []
                                          BackingsAfterMarks = []
                                          Rewinds = [] }

                                if solution.Errors.IsEmpty then
                                    None
                                else
                                    Some "MIR033 conflicting call authority"

                            let singleFieldRoot (value: MirValue) =
                                match value.Kind with
                                | MirField({ Kind = MirLoadLocal owner
                                             Type = ownerType },
                                           field) ->
                                    Map.tryFind ownerType typeDefinitions
                                    |> Option.bind (fun definition ->
                                        definition.Fields
                                        |> List.tryFind (fun owned -> owned.FieldId = field)
                                        |> Option.filter (fun owned ->
                                            definition.Fields
                                            |> List.filter (fun candidate -> candidate.FieldId <> field)
                                            |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                                        |> Option.map (fun _ -> owner))
                                | MirCasePayload({ Kind = MirLoadLocal owner
                                                   Type = ownerType },
                                                 caseId,
                                                 field) ->
                                    Map.tryFind ownerType typeDefinitions
                                    |> Option.bind (fun definition ->
                                        definition.Cases
                                        |> List.tryFind (fun case -> case.CaseId = caseId)
                                        |> Option.filter (fun case ->
                                            (case.Fields |> List.exists (fun candidate -> candidate.FieldId = field))
                                            && (case.Fields
                                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type)))
                                        |> Option.map (fun _ -> owner))
                                | _ -> None

                            let rec mutablePlace (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal local -> mutableLocals.Contains local
                                | MirField(receiver, _) -> mutablePlace receiver
                                | _ -> false

                            let ownershipArguments
                                (ownership: Set<LocalId> -> MirValue -> Result<Set<LocalId>, string>)
                                (available: Set<LocalId>)
                                (values: MirValue list)
                                =
                                match callAuthority values with
                                | Some problem -> Error problem
                                | None ->
                                    values
                                    |> List.fold
                                        (fun state (argument: MirValue) ->
                                            state
                                            |> Result.bind (fun available ->
                                                match argument.Kind with
                                                | MirPass(_, mode, retires, _, passed) ->
                                                    ownership available passed
                                                    |> Result.bind (fun available ->
                                                        let retiringOwner =
                                                            match passed.Kind with
                                                            | MirLoadLocal local -> Some local
                                                            | _ -> singleFieldRoot passed

                                                        match mode, retires, passed.Kind, retiringOwner with
                                                        | Take, true, _, Some local -> Ok(Set.remove local available)
                                                        | Take, false, MirLoadLocal _, _ when
                                                            not (isCopy Set.empty passed.Type)
                                                            ->
                                                            Error "MIR032 implicit Take requires Copy"
                                                        | Take, _, MirField _, _ ->
                                                            Error "MIR032 field Take requires place analysis"
                                                        | Take, true, _, _ ->
                                                            Error "MIR032 retiring Take requires a local"
                                                        | Look, true, _, _
                                                        | Change, true, _, _ ->
                                                            Error "MIR032 non-Take argument retires"
                                                        | _ -> Ok available)
                                                | _ -> Error "MIR032 call argument has no passing form"))
                                        (Ok available)

                            let rec ownership (available: Set<LocalId>) (value: MirValue) =
                                let fold state (values: MirValue list) =
                                    values
                                    |> List.fold
                                        (fun state value ->
                                            state |> Result.bind (fun available -> ownership available value))
                                        state

                                match value.Kind with
                                | MirLoadLocal local when available.Contains local -> Ok available
                                | MirLoadLocal local ->
                                    let typeName =
                                        Map.tryFind value.Type typeDefinitions
                                        |> Option.map _.Name
                                        |> Option.defaultValue (string (TypeId.value value.Type))

                                    Error
                                        $"MIR032 use of retired local {LocalId.value local} ({typeName}) in function {FunctionId.value function'.FunctionId}"
                                | MirTransfer(retires, _, transferred) ->
                                    ownership available transferred
                                    |> Result.bind (fun available ->
                                        match retires, transferred.Kind with
                                        | true, MirLoadLocal local -> Ok(Set.remove local available)
                                        | true, _ ->
                                            singleFieldRoot transferred
                                            |> Option.map (fun owner -> Ok(Set.remove owner available))
                                            |> Option.defaultValue (Error "MIR032 invalid storage transfer")
                                        | false, _ -> Ok available)
                                | MirOpaquePack(_, transferred) -> ownership available transferred
                                | MirErasedPack(_, _, transferred) -> ownership available transferred
                                | MirCall(_, values)
                                | MirInterfaceCall(_, _, _, values, _) -> ownershipArguments ownership available values
                                | MirCallableCall(callable, values) ->
                                    ownershipArguments ownership available (callable :: values)
                                | MirClosedThunk(_, captures, _, _, _) ->
                                    ownershipArguments ownership available (captures |> List.map snd)
                                | MirInvokeSuccess _
                                | MirInvokeFailure _ -> Ok available
                                | MirUnary(MirOwnedArrayFromList, operand) ->
                                    ownershipArguments ownership available [ operand ]
                                | MirPass _ -> Error "MIR032 passing form outside call"
                                | MirUnary(_, operand)
                                | MirAwait operand
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> ownership available operand
                                | MirBinary(left, MirListAddReserved, right) ->
                                    ownership available left
                                    |> Result.bind (fun available -> ownershipArguments ownership available [ right ])
                                | MirBinary(left,
                                            (MirScopeSpawn _ | MirThreadScopeSpawn _),
                                            { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
                                    ownership available left
                                    |> Result.bind (fun available ->
                                        ownershipArguments ownership available (captures |> List.map snd))
                                | MirBinary(left, _, right) ->
                                    ownership available left
                                    |> Result.bind (fun available -> ownership available right)
                                | MirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
                                | MirFixedArrayValue values -> values |> fold (Ok available)
                                | MirFixedArrayRepeat(value, _) -> ownership available value
                                | MirSumCase(_, _, values) -> values |> fold (Ok available)
                                | _ -> Ok available

                            let verifyStorageCreate blockId assigned facts available payloadType boxType arguments =
                                match typeDefinitions[boxType].Kind with
                                | MirBox _
                                | MirShared _ ->
                                    verifyInvokeArguments
                                        blockId
                                        assigned
                                        facts
                                        [ Ordinary; StorageDestination ]
                                        [ Take; Look ]
                                        [ payloadType; builtins.Allocator ]
                                        arguments,
                                    ownership
                                        available
                                        { Kind = MirCall(function'.FunctionId, arguments)
                                          Type = boxType }
                                | MirList _ ->
                                    verifyInvokeArguments
                                        blockId
                                        assigned
                                        facts
                                        [ Ordinary; StorageDestination; Ordinary ]
                                        [ Look; Look; Look ]
                                        [ builtins.USize; builtins.Allocator; builtins.USize ]
                                        arguments,
                                    ownership
                                        available
                                        { Kind = MirCall(function'.FunctionId, arguments)
                                          Type = boxType }
                                | MirOwnedArray _ ->
                                    match arguments with
                                    | [ count
                                        allocator
                                        discharge
                                        ({ Kind = MirCall(target, captures) } as initialize) ] ->
                                        let callback =
                                            Map.tryFind target signatures
                                            |> Option.exists (fun (modes, types, result, failure) ->
                                                let captureModes =
                                                    captures
                                                    |> List.map (fun capture ->
                                                        match capture.Kind with
                                                        | MirPass(_, mode, _, _, _) -> mode
                                                        | _ -> Look)

                                                (modes = captureModes @ [ Take ] || modes = captureModes @ [ Look ])
                                                && types = (captures |> List.map _.Type) @ [ builtins.USize ]
                                                && result = payloadType
                                                && failure.IsNone)

                                        let captures =
                                            captures
                                            |> List.map (fun capture ->
                                                match capture.Kind with
                                                | MirPass(_, _, false, None, nested) ->
                                                    verify blockId assigned facts nested
                                                | _ -> Error "MIR037 invalid OwnedArray.Create capture")
                                            |> List.tryFind Result.isError
                                            |> Option.defaultValue (Ok())

                                        let verified =
                                            verifyInvokeArguments
                                                blockId
                                                assigned
                                                facts
                                                [ Ordinary; StorageDestination; Ordinary ]
                                                [ Look; Look; Look ]
                                                [ builtins.USize; builtins.Allocator; builtins.USize ]
                                                [ count; allocator; discharge ]
                                            |> Result.bind (fun () ->
                                                if callback then
                                                    captures
                                                else
                                                    Error "MIR037 invalid OwnedArray.Create callback")

                                        let owned =
                                            ownershipArguments ownership available [ count; allocator; discharge ]
                                            |> Result.bind (fun available -> ownership available initialize)

                                        verified, owned
                                    | _ ->
                                        Error "MIR037 invalid OwnedArray.Create arguments",
                                        Error "MIR032 invalid OwnedArray.Create ownership"
                                | _ -> invalidOp "unreachable storage owner"

                            let mutable validatingExits = false

                            let simulate propagate (block: MirBlock) initialAssigned initialAvailable initialFacts =
                                let mutable assigned = initialAssigned
                                let mutable available = initialAvailable
                                let mutable facts = initialFacts
                                let materializedBoxInvokes = HashSet<BlockId>()

                                let rec claimBoxInvokes (value: MirValue) =
                                    let all values = values |> List.forall claimBoxInvokes

                                    match value.Kind with
                                    | MirInvokeSuccess predecessor when isBox value.Type ->
                                        materializedBoxInvokes.Add predecessor
                                    | MirPass(_, _, _, _, operand)
                                    | MirUnary(_, operand)
                                    | MirField(operand, _)
                                    | MirCaseTest(operand, _)
                                    | MirCasePayload(operand, _, _) -> claimBoxInvokes operand
                                    | MirCall(_, arguments)
                                    | MirInterfaceCall(_, _, _, arguments, _)
                                    | MirSumCase(_, _, arguments) -> all arguments
                                    | MirBinary(left, _, right) -> claimBoxInvokes left && claimBoxInvokes right
                                    | MirProduct(_, values) -> values |> List.map snd |> all
                                    | MirFixedArrayValue values -> all values
                                    | MirFixedArrayRepeat(value, _) -> claimBoxInvokes value
                                    | _ -> true

                                let rec rootLocal (value: MirValue) =
                                    match value.Kind with
                                    | MirLoadLocal local -> Some local
                                    | MirTransfer(_, _, nested)
                                    | MirOpaquePack(_, nested)
                                    | MirErasedPack(_, _, nested)
                                    | MirPass(_, _, _, _, nested)
                                    | MirField(nested, _)
                                    | MirCasePayload(nested, _, _) -> rootLocal nested
                                    | _ -> None

                                let rec changedRoots (value: MirValue) =
                                    let all values =
                                        values
                                        |> List.fold (fun roots value -> Set.union roots (changedRoots value)) Set.empty

                                    match value.Kind with
                                    | MirPass(_, Change, _, _, changed) ->
                                        rootLocal changed |> Option.map Set.singleton |> Option.defaultValue Set.empty
                                    | MirPass(_, _, _, _, nested)
                                    | MirTransfer(_, _, nested)
                                    | MirOpaquePack(_, nested)
                                    | MirErasedPack(_, _, nested)
                                    | MirUnary(_, nested)
                                    | MirAwait nested
                                    | MirField(nested, _)
                                    | MirCaseTest(nested, _)
                                    | MirCasePayload(nested, _, _) -> changedRoots nested
                                    | MirCall(_, arguments)
                                    | MirInterfaceCall(_, _, _, arguments, _)
                                    | MirSumCase(_, _, arguments) -> all arguments
                                    | MirBinary(left, _, right) -> all [ left; right ]
                                    | MirProduct(_, fields) -> fields |> List.map snd |> all
                                    | MirFixedArrayValue values -> all values
                                    | MirFixedArrayRepeat(nested, _) -> changedRoots nested
                                    | _ -> Set.empty

                                let factsAfterChanges (value: MirValue) facts =
                                    let changed = changedRoots value

                                    if changed.IsEmpty then
                                        facts
                                    else
                                        facts
                                        |> Set.filter (fun (receiver, _) ->
                                            changed |> Set.forall (fun local -> not (usesLocal local receiver)))

                                let rec dependsOnCasePayload receiver caseId (value: MirValue) =
                                    match value.Kind with
                                    | MirCasePayload(parent, selected, _) ->
                                        (parent = receiver && selected = caseId)
                                        || dependsOnCasePayload receiver caseId parent
                                    | MirTransfer(_, _, nested)
                                    | MirOpaquePack(_, nested)
                                    | MirErasedPack(_, _, nested)
                                    | MirPass(_, _, _, _, nested)
                                    | MirField(nested, _) -> dependsOnCasePayload receiver caseId nested
                                    | _ -> false

                                let rec dependsOnOtherCasePayload receiver caseId (value: MirValue) =
                                    match value.Kind with
                                    | MirCasePayload(parent, selected, _) ->
                                        (parent = receiver && selected <> caseId)
                                        || dependsOnOtherCasePayload receiver caseId parent
                                    | MirTransfer(_, _, nested)
                                    | MirOpaquePack(_, nested)
                                    | MirErasedPack(_, _, nested)
                                    | MirPass(_, _, _, _, nested)
                                    | MirField(nested, _) -> dependsOnOtherCasePayload receiver caseId nested
                                    | _ -> false

                                let factsWhenCaseTrue receiver caseId =
                                    facts
                                    |> Set.filter (fun (factReceiver, factCase) ->
                                        (factReceiver <> receiver || factCase = caseId)
                                        && not (dependsOnOtherCasePayload receiver caseId factReceiver))
                                    |> Set.add (receiver, caseId)

                                let factsWhenCaseFalse receiver caseId =
                                    facts
                                    |> Set.filter (fun (factReceiver, factCase) ->
                                        not (
                                            (factReceiver = receiver && factCase = caseId)
                                            || dependsOnCasePayload receiver caseId factReceiver
                                        ))

                                let validAggregateRetirement index local ownerType =
                                    match aggregateRetirementShape block index local ownerType with
                                    | None -> false
                                    | Some(_, projections) ->
                                        let rec authenticatedProjection (value: MirValue) =
                                            match value.Kind with
                                            | MirLoadLocal root -> root = local && value.Type = ownerType
                                            | MirTransfer(true, None, nested)
                                            | MirField(nested, _) -> authenticatedProjection nested
                                            | MirCasePayload(receiver, caseId, _) ->
                                                Set.contains (receiver, caseId) facts
                                                && authenticatedProjection receiver
                                            | _ -> false

                                        let explicitPaths = projections |> List.map fst

                                        let proofPaths =
                                            facts
                                            |> Seq.choose (fun (receiver, caseId) ->
                                                projectionPath local ownerType receiver
                                                |> Option.filter (fun path ->
                                                    caseHasOnlyCopyFields receiver.Type caseId
                                                    && (not (exactCleanupOwners.Contains receiver.Type)
                                                        || (path.IsEmpty
                                                            && function'.IsCleanup
                                                            && function'.OwnerTypeId = Some receiver.Type))))
                                            |> List.ofSeq

                                        let paths = (proofPaths @ explicitPaths) |> List.distinct

                                        let strictPrefix
                                            (prefix: Choice<FieldId, CaseId * FieldId> list)
                                            (path: Choice<FieldId, CaseId * FieldId> list)
                                            =
                                            prefix.Length < path.Length && List.take prefix.Length path = prefix

                                        let cover =
                                            paths
                                            |> List.filter (fun path ->
                                                paths |> List.exists (fun prefix -> strictPrefix prefix path) |> not)

                                        (projections |> List.forall (snd >> authenticatedProjection))
                                        && exactRetirementCover function' true ownerType cover

                                let validRollbackPlace (place: MirRollbackPlace) =
                                    let rec validPath current remaining =
                                        match remaining with
                                        | [] -> current = place.Type
                                        | (owner, field) :: rest when current = owner ->
                                            let fieldOwner =
                                                Map.tryFind owner typeDefinitions
                                                |> Option.bind (fun definition ->
                                                    match definition.Kind with
                                                    | MirStruct
                                                    | MirViewStruct
                                                    | MirTuple _
                                                    | MirOpaque _ -> Some owner
                                                    | MirMutView payload -> Some payload
                                                    | _ -> None)

                                            match fieldOwner, Map.tryFind field fields with
                                            | Some expectedOwner, Some(actualOwner, fieldType) when
                                                actualOwner = expectedOwner
                                                ->
                                                validPath fieldType rest
                                            | _ -> false
                                        | _ -> false

                                    Map.tryFind place.Root locals
                                    |> Option.exists (fun root ->
                                        Set.contains place.Root assigned && validPath root place.FieldPath)

                                for instructionIndex, instruction in block.Instructions |> List.indexed do
                                    if problem.IsNone then
                                        match instruction with
                                        | MirDeclareLocal(local, _, _) ->
                                            assigned <- Set.remove local assigned
                                            available <- Set.remove local available

                                            facts <-
                                                facts
                                                |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                        | MirStoreLocal(local, value) when
                                            value.Type <> builtins.Allocator
                                            && Map.tryFind local locals = Some value.Type
                                            ->
                                            if not (claimBoxInvokes value) then
                                                problem <- Some "MIR046 Box invoke result is already materialized"
                                            elif
                                                isBox value.Type
                                                && (assigned.Contains local
                                                    || (match value.Kind with
                                                        | MirLoadLocal _ -> true
                                                        | _ -> false))
                                            then
                                                problem <- Some "MIR045 Box store requires a fresh owner"
                                            elif assigned.Contains local && not (mutableLocals.Contains local) then
                                                problem <- Some "MIR013 assignment requires mutable local"
                                            else
                                                match
                                                    verify block.Id assigned facts value, ownership available value
                                                with
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                                | Ok(), Ok nextAvailable ->
                                                    assigned <- Set.add local assigned
                                                    available <- Set.add local nextAvailable

                                                    let inheritedFacts =
                                                        match value.Kind with
                                                        | MirTransfer(true, _, { Kind = MirLoadLocal source }) ->
                                                            facts
                                                            |> Seq.choose (fun (receiver, caseId) ->
                                                                replaceLocalRoot source local receiver
                                                                |> Option.map (fun replaced -> replaced, caseId))
                                                            |> Set.ofSeq
                                                        | _ -> Set.empty

                                                    facts <-
                                                        facts
                                                        |> Set.filter (fun (receiver, _) ->
                                                            not (usesLocal local receiver))
                                                        |> Set.union inheritedFacts
                                                        |> factsAfterChanges value
                                        | MirStoreField(local, path, value) ->
                                            let rec validPath current remaining =
                                                match remaining with
                                                | [] -> current = value.Type
                                                | (owner, field) :: rest ->
                                                    if current <> owner then
                                                        false
                                                    else
                                                        let fieldOwner =
                                                            Map.tryFind owner typeDefinitions
                                                            |> Option.bind (fun definition ->
                                                                match definition.Kind with
                                                                | MirStruct
                                                                | MirViewStruct
                                                                | MirTuple _
                                                                | MirOpaque _ -> Some owner
                                                                | MirMutView payload -> Some payload
                                                                | _ -> None)

                                                        match fieldOwner, Map.tryFind field fields with
                                                        | Some expectedOwner, Some(actualOwner, fieldType) when
                                                            actualOwner = expectedOwner
                                                            ->
                                                            validPath fieldType rest
                                                        | _ -> false

                                            if
                                                path.IsEmpty
                                                || not (assigned.Contains local)
                                                || not (available.Contains local)
                                                || (not (mutableLocals.Contains local)
                                                    && (Map.tryFind local locals
                                                        |> Option.bind (fun typeId ->
                                                            Map.tryFind typeId typeDefinitions)
                                                        |> Option.exists (fun definition ->
                                                            match definition.Kind with
                                                            | MirMutView _ -> true
                                                            | _ -> false)
                                                        |> not))
                                                || (Map.tryFind local locals
                                                    |> Option.exists (fun root -> validPath root path)
                                                    |> not)
                                                || value.Type = builtins.Allocator
                                                || not (isCopy Set.empty value.Type)
                                                || isBox value.Type
                                                || isMustDrop Set.empty value.Type
                                            then
                                                problem <- Some "MIR057 invalid field store"
                                            else
                                                match
                                                    verify block.Id assigned facts value, ownership available value
                                                with
                                                | Ok(), Ok nextAvailable ->
                                                    available <- nextAvailable

                                                    facts <-
                                                        facts
                                                        |> Set.filter (fun (receiver, _) ->
                                                            not (usesLocal local receiver))
                                                        |> factsAfterChanges value
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                        | MirEvaluate({ Kind = MirTransfer(true, None, { Kind = MirLoadLocal local }) } as value) when
                                            expectedPhase = CodegenReady
                                            && (aggregateRetirementShape block instructionIndex local value.Type
                                                |> Option.isSome)
                                            && not (validAggregateRetirement instructionIndex local value.Type)
                                            ->
                                            problem <- Some "MIR013 invalid retirement"
                                        | MirEvaluate value when not (claimBoxInvokes value) ->
                                            problem <- Some "MIR046 Box invoke result is already materialized"
                                        | MirEvaluate value when
                                            Map.tryFind value.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirBox _
                                                | MirList _ -> true
                                                | _ -> false)
                                            ->
                                            problem <- Some "MIR044 owned Box value cannot be discarded"
                                        | MirEvaluate value ->
                                            match verify block.Id assigned facts value, ownership available value with
                                            | Ok(), Ok nextAvailable ->
                                                available <- nextAvailable
                                                facts <- factsAfterChanges value facts
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                                            expectedPhase <> Primitive && expectedPhase <> CodegenReady
                                            ->
                                            match Map.tryFind target functionsById with
                                            | Some deferred when
                                                not deferred.IsCleanup
                                                && deferred.ResultType = builtins.Unit
                                                && deferred.FailureType.IsNone
                                                && cleanupFunctionSafe Set.empty target
                                                && deferred.Parameters.Length = captures.Length
                                                && (captures
                                                    |> List.map (fun (local, _, _, _) -> local)
                                                    |> Set.ofList
                                                    |> Set.count) = captures.Length
                                                && List.forall2
                                                    (fun (parameter: MirParameter) (local, mode, typeId, _) ->
                                                        parameter.Mode = mode
                                                        && parameter.Type = typeId
                                                        && Map.tryFind local locals = Some typeId
                                                        && assigned.Contains local
                                                        && available.Contains local
                                                        && (mode <> Change || mutableLocals.Contains local))
                                                    deferred.Parameters
                                                    captures
                                                ->
                                                ()
                                            | _ -> problem <- Some "MIR048 invalid deferred thunk"
                                        | MirRegisterCleanup(_, MirStaticCleanup(local, typeId, target)) when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && isMustDrop Set.empty typeId
                                            && ((Map.tryFind target functionsById
                                                 |> Option.exists (fun cleanup ->
                                                     cleanup.IsCleanup
                                                     && cleanup.OwnerTypeId = Some typeId
                                                     && cleanup.Parameters.Length = 1
                                                     && cleanup.Parameters.Head.Mode = Take
                                                     && cleanup.Parameters.Head.Type = typeId
                                                     && cleanup.ResultType = builtins.Unit
                                                     && cleanup.FailureType.IsNone))
                                                || importedCleanup typeId target)
                                            ->
                                            ()
                                        | MirRegisterCleanup(_, MirIntrinsicCleanup(local, typeId, operation)) when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && isMustDrop Set.empty typeId
                                            && validIntrinsicCleanup typeId operation
                                            ->
                                            ()
                                        | MirRegisterCleanup(_, MirCallableCleanup(local, typeId)) when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && (Map.tryFind typeId typeDefinitions
                                                |> Option.exists (fun definition ->
                                                    match definition.Kind with
                                                    | MirCallable contract -> contract.Invocation = Take
                                                    | _ -> false))
                                            ->
                                            ()
                                        | MirRunCleanups cleanupIds when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && not cleanupIds.IsEmpty
                                            ->
                                            ()
                                        | MirRetireLocal(local, typeId) when
                                            expectedPhase <> CodegenReady
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && validAggregateRetirement instructionIndex local typeId
                                            ->
                                            available <- Set.remove local available
                                        | MirStorageReclaim(local, typeId) when
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && Map.tryFind local locals = Some typeId
                                            && ownsStorage Set.empty typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            ->
                                            available <- Set.remove local available
                                        | MirSuspendPoint(_,
                                                          _,
                                                          liveLocals,
                                                          pendingLiveLocals,
                                                          cancellation,
                                                          invokeCancellation) when
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && List.forall assigned.Contains liveLocals
                                            && List.forall assigned.Contains pendingLiveLocals
                                            && liveLocals.Length = (liveLocals |> List.distinct |> List.length)
                                            && pendingLiveLocals.Length = (pendingLiveLocals
                                                                           |> List.distinct
                                                                           |> List.length)
                                            && (cancellation.Reclaims
                                                |> List.forall (fun place ->
                                                    validRollbackPlace place && ownsStorage Set.empty place.Type))
                                            && (invokeCancellation
                                                |> Option.forall (fun plan ->
                                                    plan.Reclaims
                                                    |> List.forall (fun place ->
                                                        validRollbackPlace place && ownsStorage Set.empty place.Type)))
                                            ->
                                            ()
                                        | MirRegisterCleanup(_, MirStaticCleanup _) ->
                                            problem <- Some "MIR013 invalid static cleanup"
                                        | MirRegisterCleanup(_, MirIntrinsicCleanup _) ->
                                            problem <- Some "MIR013 invalid intrinsic cleanup"
                                        | MirRegisterCleanup(_, MirCallableCleanup _) ->
                                            problem <- Some "MIR013 invalid callable cleanup"
                                        | MirRetireLocal _ -> problem <- Some "MIR013 invalid retirement"
                                        | _ -> problem <- Some "MIR013 invalid local instruction"

                                let terminatorValues =
                                    match block.Terminator with
                                    | Some(MirReturn value)
                                    | Some(MirFail value)
                                    | Some(MirTryResult(value, _, _, _, _))
                                    | Some(MirBranch(value, _, _)) -> [ value ]
                                    | Some(MirInvoke(_, arguments, _, _))
                                    | Some(MirInvokeNoPanic(_, arguments, _))
                                    | Some(MirInvokePanic(_, arguments, _, _))
                                    | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                                    | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
                                    | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
                                    | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
                                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _))
                                    | Some(MirBoxCreate(_, _, arguments, _, _))
                                    | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments
                                    | Some(MirCallableInvoke(callable, arguments, _, _, _)) -> callable :: arguments
                                    | Some(MirListReserve(receiver, additional, _, _))
                                    | Some(MirSystemListReserve(receiver, additional, _, _))
                                    | Some(MirSmallListAdd(receiver, additional, _, _)) -> [ receiver; additional ]
                                    | Some(MirSmallListSet(receiver, index, value, _, _)) -> [ receiver; index; value ]
                                    | _ -> []

                                if problem.IsNone then
                                    if not (terminatorValues |> List.forall claimBoxInvokes) then
                                        problem <- Some "MIR046 Box invoke result is already materialized"

                                let merge target (assigned, available, nextFacts) =
                                    let nextFacts =
                                        terminatorValues
                                        |> List.fold (fun facts value -> factsAfterChanges value facts) nextFacts

                                    mergeIncoming target (assigned, available, nextFacts)

                                if problem.IsNone then
                                    let hasUnreclaimedStorage available =
                                        validatingExits
                                        && (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && (available
                                            |> Set.exists (fun local ->
                                                not (borrowedStorageParameters.Contains local)
                                                && (Map.tryFind local locals
                                                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                                    |> Option.exists (fun definition ->
                                                        match definition.Kind with
                                                        | MirBox _
                                                        | MirList _ -> true
                                                        | _ -> false))))

                                    let hasUnresolvedOwner failureEdge (available: Set<LocalId>) =
                                        let resolvedByCopyOnlyCase local =
                                            let transitiveOnly =
                                                Map.tryFind local locals
                                                |> Option.bind (fun typeId ->
                                                    Map.tryFind typeId typeDefinitions
                                                    |> Option.map (fun definition ->
                                                        not definition.MustDropRoot
                                                        && not (exactCleanupOwners.Contains typeId)))
                                                |> Option.defaultValue false

                                            transitiveOnly
                                            && (facts
                                                |> Set.exists (fun (receiver, caseId) ->
                                                    match receiver.Kind, Map.tryFind caseId cases with
                                                    | MirLoadLocal root, Some(_, case) when root = local ->
                                                        case.Fields
                                                        |> List.forall (fun field -> isCopy Set.empty field.Type)
                                                    | _ -> false))

                                        let hasLocalOwner =
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && (available
                                                |> Set.exists (fun local ->
                                                    not (borrowedStorageParameters.Contains local)
                                                    && not (resolvedByCopyOnlyCase local)
                                                    && (Map.tryFind local locals
                                                        |> Option.exists (isMustDrop Set.empty))))

                                        validatingExits
                                        && not function'.IsCleanup
                                        && ((function'.Parameters
                                             |> List.exists (fun parameter ->
                                                 parameter.Mode = Take
                                                 && (isMustDrop Set.empty parameter.Type
                                                     || (failureEdge
                                                         && function'.FailureType.IsSome
                                                         && not (dispositionCopy Set.empty parameter.Type)))
                                                 && not (resolvedByCopyOnlyCase parameter.LocalId)
                                                 && available.Contains parameter.LocalId))
                                            || hasLocalOwner)

                                    match block.Terminator with
                                    | Some(MirReturn value) when value.Type = function'.ResultType ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable ->
                                            let nextAvailable =
                                                match value.Kind with
                                                | MirLoadLocal local
                                                | MirTransfer(false, None, { Kind = MirLoadLocal local }) ->
                                                    Set.remove local nextAvailable
                                                | _ -> nextAvailable

                                            if hasUnreclaimedStorage nextAvailable then
                                                problem <-
                                                    Some
                                                        $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                                            elif hasUnresolvedOwner false nextAvailable then
                                                problem <- Some "MIR055 MustDrop owner escapes return"
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirFail value) when function'.FailureType = Some value.Type ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable when hasUnreclaimedStorage nextAvailable ->
                                            problem <-
                                                Some
                                                    $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                                        | Ok(), Ok nextAvailable when hasUnresolvedOwner true nextAvailable ->
                                            problem <- Some "MIR057 fallible Take owner escapes failure"
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some MirPanic when hasUnreclaimedStorage available ->
                                        problem <-
                                            Some
                                                $"MIR042 final storage owner was not reclaimed in function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id}"
                                    | Some MirPanic when
                                        hasUnresolvedOwner false (Set.difference available (protectedOwners block.Id))
                                        ->
                                        problem <- Some "MIR055 MustDrop parameter escapes panic"
                                    | Some MirPanic
                                    | Some MirTrap -> ()
                                    | Some(MirInvoke(target, arguments, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    (Map.tryFind target functionRoles |> Option.defaultValue [])
                                                    modes
                                                    types
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR037 invoke requires a failing function"
                                    | Some(MirInterfaceInvoke(subject,
                                                              interfaceId,
                                                              slot,
                                                              arguments,
                                                              success,
                                                              failure,
                                                              interfaceArguments)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && not (panicInterfaceMethods.Contains slot)
                                        ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsSome
                                            ->
                                            match
                                                interfaceCallSubstitution
                                                    substituteType
                                                    interface'
                                                    method'
                                                    methodArguments
                                                    interfaceArguments
                                                    subject
                                                    (arguments |> List.map _.Type)
                                            with
                                            | Some substitution ->
                                                let resultType = substituteType substitution method'.ResultType

                                                let parameterTypes =
                                                    method'.ParameterTypes |> List.map (substituteType substitution)

                                                let callValue =
                                                    { Kind =
                                                        MirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            slot,
                                                            arguments,
                                                            interfaceArguments
                                                        )
                                                      Type = resultType }

                                                match
                                                    verifyInvokeArguments
                                                        block.Id
                                                        assigned
                                                        facts
                                                        method'.ParameterRoles
                                                        method'.ParameterModes
                                                        parameterTypes
                                                        arguments,
                                                    ownership available callValue
                                                with
                                                | Ok(), Ok nextAvailable when propagate ->
                                                    merge success (assigned, nextAvailable, facts)
                                                    merge failure (assigned, nextAvailable, facts)
                                                | Ok(), Ok _ -> ()
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                            | None -> problem <- Some "MIR037 invalid interface invoke signature"
                                        | _ -> problem <- Some "MIR037 interface invoke requires a failing method"
                                    | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure)) when
                                        expectedPhase <> Primitive
                                        && expectedPhase <> CodegenReady
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition ->
                                                definition.Kind = MirBox payloadType
                                                || definition.Kind = MirShared payloadType
                                                || definition.Kind = MirList payloadType
                                                || definition.Kind = MirOwnedArray payloadType))
                                        ->
                                        match
                                            verifyStorageCreate
                                                block.Id
                                                assigned
                                                facts
                                                available
                                                payloadType
                                                boxType
                                                arguments
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) when
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition ->
                                                definition.Kind = MirBox payloadType
                                                || definition.Kind = MirShared payloadType
                                                || definition.Kind = MirList payloadType
                                                || definition.Kind = MirOwnedArray payloadType))
                                        ->
                                        match
                                            verifyStorageCreate
                                                block.Id
                                                assigned
                                                facts
                                                available
                                                payloadType
                                                boxType
                                                arguments
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirListReserve(receiver, additional, success, failure)) when
                                        expectedPhase <> Primitive
                                        && expectedPhase <> CodegenReady
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && additional.Type = builtins.USize
                                        && mutablePlace receiver
                                        && (Map.tryFind receiver.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirList _ -> true
                                                | _ -> false))
                                        ->
                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts additional,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable additional with
                                            | Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSystemListReserve(receiver, additional, success, failure)) when
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && additional.Type = builtins.USize
                                        && mutablePlace receiver
                                        && (Map.tryFind receiver.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirList _ -> true
                                                | _ -> false))
                                        ->
                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts additional,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable additional with
                                            | Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSmallListAdd(receiver, added, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && mutablePlace receiver
                                        && (match Map.tryFind receiver.Type typeDefinitions, added.Kind with
                                            | Some { Kind = MirSmallList(payload, _, _) },
                                              MirPass(0, Take, _, _, passed) ->
                                                added.Type = payload && passed.Type = payload
                                            | _ -> false)
                                        ->
                                        let passed =
                                            match added.Kind with
                                            | MirPass(_, _, _, _, passed) -> passed
                                            | _ -> added

                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts passed,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownershipArguments ownership nextAvailable [ added ] with
                                            | Ok successAvailable when propagate ->
                                                merge success (assigned, successAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSmallListSet(receiver, index, value, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && mutablePlace receiver
                                        && index.Type = builtins.USize
                                        && (match Map.tryFind receiver.Type typeDefinitions, value.Kind with
                                            | Some { Kind = MirSmallList(payload, _, _) },
                                              MirPass(0, Take, _, _, passed)
                                            | Some { Kind = MirOwnedArray payload }, MirPass(0, Take, _, _, passed) ->
                                                value.Type = payload && passed.Type = payload
                                            | _ -> false)
                                        ->
                                        let passed =
                                            match value.Kind with
                                            | MirPass(_, _, _, _, passed) -> passed
                                            | _ -> value

                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts index,
                                            verify block.Id assigned facts passed,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable index with
                                            | Ok nextAvailable ->
                                                match ownershipArguments ownership nextAvailable [ value ] with
                                                | Ok successAvailable when propagate ->
                                                    merge success (assigned, successAvailable, facts)
                                                    merge failure (assigned, nextAvailable, facts)
                                                | Ok _ -> ()
                                                | Error error -> problem <- Some error
                                            | Error error -> problem <- Some error
                                        | Error error, _, _, _
                                        | _, Error error, _, _
                                        | _, _, Error error, _
                                        | _, _, _, Error error -> problem <- Some error
                                    | Some(MirCheckedBinary(left, operation, right, resultType, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicContinuation panic
                                        && requiresCheckedTerminator operation
                                        ->
                                        let checkedValue =
                                            { Kind = MirBinary(left, operation, right)
                                              Type = resultType }

                                        match
                                            verify block.Id assigned facts checkedValue,
                                            ownership available checkedValue
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge panic (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirCheckedRefCount(operation, operand, resultType, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicContinuation panic
                                        && (operation = MirSharedRetain
                                            || operation = MirSharedDowngrade
                                            || operation = MirWeakUpgrade)
                                        ->
                                        let checkedValue =
                                            { Kind = MirUnary(operation, operand)
                                              Type = resultType }

                                        match
                                            verify block.Id assigned facts checkedValue,
                                            ownership available checkedValue
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge panic (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirInvokeNoPanic(target, arguments, success)) when
                                        ids.Contains(BlockId.value success)
                                        && dedicatedEdge block.Id success
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    (Map.tryFind target functionRoles |> Option.defaultValue [])
                                                    modes
                                                    types
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR003 invalid non-panic invoke target or signature"
                                    | Some(MirInterfaceInvokeNoPanic(subject,
                                                                     interfaceId,
                                                                     slot,
                                                                     arguments,
                                                                     success,
                                                                     interfaceArguments)) when
                                        ids.Contains(BlockId.value success)
                                        && dedicatedEdge block.Id success
                                        && not (panicInterfaceMethods.Contains slot)
                                        ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            match
                                                interfaceCallSubstitution
                                                    substituteType
                                                    interface'
                                                    method'
                                                    methodArguments
                                                    interfaceArguments
                                                    subject
                                                    (arguments |> List.map _.Type)
                                            with
                                            | Some substitution ->
                                                let resultType = substituteType substitution method'.ResultType

                                                let parameterTypes =
                                                    method'.ParameterTypes |> List.map (substituteType substitution)

                                                let callValue =
                                                    { Kind =
                                                        MirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            slot,
                                                            arguments,
                                                            interfaceArguments
                                                        )
                                                      Type = resultType }

                                                match
                                                    verifyInvokeArguments
                                                        block.Id
                                                        assigned
                                                        facts
                                                        method'.ParameterRoles
                                                        method'.ParameterModes
                                                        parameterTypes
                                                        arguments,
                                                    ownership available callValue
                                                with
                                                | Ok(), Ok nextAvailable when propagate ->
                                                    merge success (assigned, nextAvailable, facts)
                                                | Ok(), Ok _ -> ()
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                            | None ->
                                                problem <- Some "MIR003 invalid non-panic interface invoke signature"
                                        | _ ->
                                            problem <-
                                                Some "MIR003 non-panic invoke requires an infallible interface method"
                                    | Some(MirInvokePanic(target, arguments, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && (expectedPhase = SemanticGeneric
                                            || expectedPhase = Instantiated
                                            || panicFunctions.Contains target)
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    (Map.tryFind target functionRoles |> Option.defaultValue [])
                                                    modes
                                                    types
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR039 panic invoke requires a panic-capable function"
                                    | Some(MirInterfaceInvokePanic(subject,
                                                                   interfaceId,
                                                                   slot,
                                                                   arguments,
                                                                   success,
                                                                   panic,
                                                                   interfaceArguments)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && (expectedPhase = SemanticGeneric
                                            || expectedPhase = Instantiated
                                            || panicInterfaceMethods.Contains slot)
                                        && panicContinuation panic
                                        ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            match
                                                interfaceCallSubstitution
                                                    substituteType
                                                    interface'
                                                    method'
                                                    methodArguments
                                                    interfaceArguments
                                                    subject
                                                    (arguments |> List.map _.Type)
                                            with
                                            | Some substitution ->
                                                let resultType = substituteType substitution method'.ResultType

                                                let parameterTypes =
                                                    method'.ParameterTypes |> List.map (substituteType substitution)

                                                let callValue =
                                                    { Kind =
                                                        MirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            slot,
                                                            arguments,
                                                            interfaceArguments
                                                        )
                                                      Type = resultType }

                                                match
                                                    verifyInvokeArguments
                                                        block.Id
                                                        assigned
                                                        facts
                                                        method'.ParameterRoles
                                                        method'.ParameterModes
                                                        parameterTypes
                                                        arguments,
                                                    ownership available callValue
                                                with
                                                | Ok(), Ok nextAvailable when propagate ->
                                                    merge success (assigned, nextAvailable, facts)
                                                    merge panic (assigned, nextAvailable, facts)
                                                | Ok(), Ok _ -> ()
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                            | None -> problem <- Some "MIR039 invalid panic interface invoke signature"
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a panic-capable interface method"
                                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                          interfaceId,
                                                                          slot,
                                                                          arguments,
                                                                          success,
                                                                          failure,
                                                                          panic,
                                                                          interfaceArguments)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedPanicEdges block.Id success failure panic
                                        && (expectedPhase = SemanticGeneric
                                            || expectedPhase = Instantiated
                                            || panicInterfaceMethods.Contains slot)
                                        && panicContinuation panic
                                        ->
                                        match selectInterfaceMethod interfaceMethods functionApplicationsById slot with
                                        | Some((owner, interface', method'), methodArguments) when
                                            owner = interfaceId && method'.FailureType.IsSome
                                            ->
                                            match
                                                interfaceCallSubstitution
                                                    substituteType
                                                    interface'
                                                    method'
                                                    methodArguments
                                                    interfaceArguments
                                                    subject
                                                    (arguments |> List.map _.Type)
                                            with
                                            | Some substitution ->
                                                let resultType = substituteType substitution method'.ResultType

                                                let parameterTypes =
                                                    method'.ParameterTypes |> List.map (substituteType substitution)

                                                let callValue =
                                                    { Kind =
                                                        MirInterfaceCall(
                                                            subject,
                                                            interfaceId,
                                                            slot,
                                                            arguments,
                                                            interfaceArguments
                                                        )
                                                      Type = resultType }

                                                match
                                                    verifyInvokeArguments
                                                        block.Id
                                                        assigned
                                                        facts
                                                        method'.ParameterRoles
                                                        method'.ParameterModes
                                                        parameterTypes
                                                        arguments,
                                                    ownership available callValue
                                                with
                                                | Ok(), Ok nextAvailable when propagate ->
                                                    merge success (assigned, nextAvailable, facts)
                                                    merge failure (assigned, nextAvailable, facts)
                                                    merge panic (assigned, nextAvailable, facts)
                                                | Ok(), Ok _ -> ()
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                            | None -> problem <- Some "MIR039 invalid panic interface invoke signature"
                                        | _ ->
                                            problem <-
                                                Some
                                                    "MIR039 panic invoke requires a failing panic-capable interface method"
                                    | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedPanicEdges block.Id success failure panic
                                        && (expectedPhase = SemanticGeneric
                                            || expectedPhase = Instantiated
                                            || panicFunctions.Contains target)
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    (Map.tryFind target functionRoles |> Option.defaultValue [])
                                                    modes
                                                    types
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a failing panic-capable function"
                                    | Some(MirCallableInvoke(callable, arguments, success, failure, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && (failure |> Option.forall (BlockId.value >> ids.Contains))
                                        && (panic |> Option.forall (BlockId.value >> ids.Contains))
                                        && (match failure, panic with
                                            | Some failed, Some panicked ->
                                                dedicatedPanicEdges block.Id success failed panicked
                                                && panicContinuation panicked
                                            | Some failed, None -> dedicatedEdges block.Id success failed
                                            | None, Some panicked ->
                                                dedicatedEdges block.Id success panicked && panicContinuation panicked
                                            | None, None -> false)
                                        ->
                                        match Map.tryFind callable.Type typeDefinitions with
                                        | Some { Kind = MirCallable contract } when
                                            contract.FailureType.IsSome = failure.IsSome
                                            && contract.NoPanic = panic.IsNone
                                            ->
                                            let callValue =
                                                { Kind = MirCallableCall(callable, arguments)
                                                  Type = contract.ResultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    [ Ordinary ]
                                                    [ contract.Invocation ]
                                                    [ callable.Type ]
                                                    [ callable ],
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    (List.replicate contract.ParameterModes.Length Ordinary)
                                                    contract.ParameterModes
                                                    contract.ParameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)

                                                failure
                                                |> Option.iter (fun target ->
                                                    merge target (assigned, nextAvailable, facts))

                                                panic
                                                |> Option.iter (fun target ->
                                                    merge target (assigned, nextAvailable, facts))
                                            | Ok(), Ok(), Ok _ -> ()
                                            | Error value, _, _
                                            | _, Error value, _
                                            | _, _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR079 invalid callable invoke contract"
                                    | Some(MirTryResult(result, okCase, success, errorCase, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        ->
                                        match Map.tryFind okCase cases, Map.tryFind errorCase cases with
                                        | Some(okOwner, ok), Some(errorOwner, error) when
                                            okOwner = result.Type
                                            && errorOwner = result.Type
                                            && okCase <> errorCase
                                            && (match result.Kind with
                                                | MirLoadLocal _ -> true
                                                | _ -> false)
                                            && (Map.tryFind result.Type typeDefinitions
                                                |> Option.exists (fun definition ->
                                                    validResultApplication result.Type
                                                    && definition.Kind = MirUnion
                                                    && ok.Fields.Length = 1
                                                    && error.Fields.Length = 1
                                                    && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                                        [ okCase; errorCase ]))
                                            ->
                                            match verify block.Id assigned facts result, ownership available result with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, Set.add (result, okCase) facts)

                                                merge
                                                    failure
                                                    (assigned, nextAvailable, Set.add (result, errorCase) facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR038 invalid try Result edges"
                                    | Some(MirGoto target) when ids.Contains(BlockId.value target) ->
                                        if propagate then
                                            merge target (assigned, available, facts)
                                    | Some(MirBranch(condition, whenTrue, whenFalse)) when
                                        condition.Type = builtins.Bool
                                        && ids.Contains(BlockId.value whenTrue)
                                        && ids.Contains(BlockId.value whenFalse)
                                        ->
                                        match
                                            verify block.Id assigned facts condition, ownership available condition
                                        with
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                        | Ok(), Ok nextAvailable when propagate ->
                                            match condition.Kind with
                                            | MirCaseTest(receiver, caseId) ->
                                                merge
                                                    whenTrue
                                                    (assigned, nextAvailable, factsWhenCaseTrue receiver caseId)

                                                merge
                                                    whenFalse
                                                    (assigned, nextAvailable, factsWhenCaseFalse receiver caseId)
                                            | _ ->
                                                merge whenTrue (assigned, nextAvailable, facts)
                                                merge whenFalse (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                    | Some MirUnreachable -> ()
                                    | None -> problem <- Some "MIR014 block has no terminator"
                                    | Some(MirInvoke(target, _, _, _)) ->
                                        let targetName =
                                            body.ImportedFunctions
                                            |> List.tryFind (fun function' -> function'.FunctionId = target)
                                            |> Option.map _.Name
                                            |> Option.defaultValue "<local>"

                                        problem <-
                                            Some
                                                $"MIR015 invalid {expectedPhase} failing invoke target {FunctionId.value target} {targetName} panic={panicFunctions.Contains target}"
                                    | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                                        problem <-
                                            Some
                                                $"MIR015 invalid {expectedPhase} failing panic invoke target {FunctionId.value target}: ids={ids.Contains(BlockId.value success)},{ids.Contains(BlockId.value failure)},{ids.Contains(BlockId.value panic)} dedicated={dedicatedPanicEdges block.Id success failure panic} classified={panicFunctions.Contains target} continuation={panicContinuation panic}"
                                    | Some(MirCallableInvoke(callable, _, success, failure, panic)) ->
                                        problem <-
                                            Some
                                                $"MIR079 invalid {expectedPhase} callable invoke: type={TypeId.value callable.Type} known={typeDefinitions.ContainsKey callable.Type} ids={ids.Contains(BlockId.value success)},{failure |> Option.forall (BlockId.value >> ids.Contains)},{panic |> Option.forall (BlockId.value >> ids.Contains)} predecessors={Map.tryFind success predecessors},{failure |> Option.map (fun target -> Map.tryFind target predecessors)},{panic |> Option.map (fun target -> Map.tryFind target predecessors)}"
                                    | _ ->
                                        problem <- Some $"MIR015 invalid {expectedPhase} terminator {block.Terminator}"

                            let parameterAssignments = parameterLocals

                            incoming.Add(
                                function'.Blocks.Head.Id,
                                (parameterAssignments, parameterAssignments, Set.empty)
                            )

                            queue.Enqueue function'.Blocks.Head.Id

                            while queue.Count > 0 && problem.IsNone do
                                let blockId = queue.Dequeue()
                                reached.Add blockId |> ignore
                                let assigned, available, facts = incoming[blockId]
                                simulate true blocks[blockId] assigned available facts

                            if problem.IsNone then
                                validatingExits <- true

                                for block in function'.Blocks do
                                    if problem.IsNone && reached.Contains block.Id then
                                        let assigned, available, facts = incoming[block.Id]
                                        simulate false block assigned available facts

                                validatingExits <- false
                                let allAssigned = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                for block in function'.Blocks do
                                    if problem.IsNone && not (reached.Contains block.Id) then
                                        simulate false block allAssigned allAssigned Set.empty

                            match problem with
                            | Some value -> Error value
                            | None -> Ok()

                cleanupFlowProblem
                |> Option.map Error
                |> Option.defaultWith (fun () ->
                    effectiveFunctions
                    |> List.map verifyFunction
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok()))
                |> Result.map (fun () -> body)

    let private lowerFunction
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (typeApplications: Map<TypeId, HirTypeApplication>)
        (typeApplicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (panicFunctions: Set<FunctionId>)
        (panicInterfaceMethods: Set<FunctionId>)
        (carriesView: TypeId -> bool)
        (body: HirBody)
        =
        let drafts = ResizeArray<BlockDraft>()
        let sourcePoints = ResizeArray<MirSourcePoint>()

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.StringView
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                | Some { Kind = HirBox _ }
                | Some { Kind = HirList _ }
                | Some { Kind = HirOwnedArray _ }
                | Some { Kind = HirMutView _ }
                | Some { Kind = HirMutableSpan _ } -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)
                | None ->
                    Map.tryFind typeId typeApplications
                    |> Option.exists (fun application ->
                        application.Arguments.Length = 1
                        && (application.TemplateTypeId = builtins.View
                            || application.TemplateTypeId = builtins.Span
                            || application.TemplateTypeId = builtins.Ptr
                            || application.TemplateTypeId = builtins.MutPtr
                            || application.TemplateTypeId = builtins.NullablePtr
                            || application.TemplateTypeId = builtins.NullableMutPtr))

        let rec intrinsicCleanup visiting typeId =
            if Set.contains typeId visiting then
                None
            else
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = HirList _ }
                | Some { Kind = HirOwnedArray _ } -> Some MirListDischargeRemaining
                | Some { Kind = HirSmallList _ } -> Some MirSmallListDischargeRemaining
                | Some { Kind = HirShared _ } -> Some MirSharedRelease
                | Some { Kind = HirWeak _ } -> Some MirWeakRelease
                | Some definition when definition.Name = "<SmallList.IntoIter>" -> Some MirSmallListDischargeRemaining
                | _ ->
                    Map.tryFind typeId typeApplications
                    |> Option.bind (fun application ->
                        intrinsicCleanup (Set.add typeId visiting) application.TemplateTypeId)

        let createBlock () =
            let block =
                { Id = BlockId.create drafts.Count
                  Instructions = ResizeArray()
                  Terminator = None }

            drafts.Add block
            block

        let addSourcePoint origin (block: BlockDraft) =
            let index = block.Instructions.Count

            if
                sourcePoints
                |> Seq.exists (fun point -> point.BlockId = block.Id && point.Index = index)
                |> not
            then
                sourcePoints.Add
                    { FunctionId = body.FunctionId
                      BlockId = block.Id
                      Index = index
                      Origin = origin }

        let addSourceInstruction origin (block: BlockDraft) instruction =
            addSourcePoint origin block

            block.Instructions.Add instruction

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let rec stablePlace (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ -> true
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _) -> stablePlace receiver
            | _ -> false

        let rec patternCondition subject pattern =
            match pattern with
            | HirWildcard
            | HirBinding _ -> boolValue true
            | HirInt32Pattern value ->
                { Kind =
                    MirBinary(
                        subject,
                        MirEqual,
                        { Kind = MirInt32Constant value
                          Type = builtins.I32 }
                    )
                  Type = builtins.Bool }
            | HirInt32RangePattern(lower, upper, inclusive) ->
                let constant value =
                    { Kind = MirInt32Constant value
                      Type = builtins.I32 }

                { Kind =
                    MirBinary(
                        { Kind = MirBinary(subject, MirGreaterEqual, constant lower)
                          Type = builtins.Bool },
                        MirAnd,
                        { Kind = MirBinary(subject, (if inclusive then MirLessEqual else MirLess), constant upper)
                          Type = builtins.Bool }
                    )
                  Type = builtins.Bool }
            | HirBooleanPattern value ->
                { Kind = MirBinary(subject, MirEqual, boolValue value)
                  Type = builtins.Bool }
            | HirCasePattern(_, caseId, _) ->
                { Kind = MirCaseTest(subject, caseId)
                  Type = builtins.Bool }
            | HirProductPattern _ -> boolValue true

        let projectedType subjectType fieldType =
            let template =
                match Map.tryFind subjectType typeDefinitions |> Option.map _.Kind with
                | Some(HirView _) -> Some builtins.View
                | Some(HirMutView _) -> Some builtins.MutView
                | _ -> Map.tryFind subjectType typeApplications |> Option.map _.TemplateTypeId

            match template with
            | Some template when template = builtins.View || template = builtins.MutView ->
                Map.tryFind (template, [ fieldType ]) typeApplicationsByKey
                |> Option.map _.TypeId
                |> Option.defaultValue fieldType
            | _ -> fieldType

        let isBorrowingView typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ ->
                Map.tryFind typeId typeApplications
                |> Option.exists (fun application ->
                    application.TemplateTypeId = builtins.View
                    || application.TemplateTypeId = builtins.MutView)

        let rec patternBindings (subject: MirValue) (pattern: HirPattern) =
            match pattern with
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> []
            | HirBinding local -> [ local, subject ]
            | HirCasePattern(_, caseId, payload) ->
                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.collect (fun (field, pattern) ->
                    patternBindings
                        { Kind = MirCasePayload(subject, caseId, field.FieldId)
                          Type = projectedType subject.Type field.Type }
                        pattern)
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.collect (fun (fieldId, pattern) ->
                    patternBindings
                        { Kind = MirField(subject, fieldId)
                          Type = projectedType subject.Type fieldDefinitions[fieldId].Type }
                        pattern)

        let bindPattern consuming retiringAggregate (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            patternBindings subject pattern
            |> List.iter (fun (local, subject) ->
                let transferOwnerType =
                    match subject.Kind with
                    | MirCasePayload(receiver, _, _) -> receiver.Type
                    | _ -> subject.Type

                let value =
                    match consuming, subject.Kind with
                    | true, (MirLoadLocal _ | MirCasePayload _) when
                        not retiringAggregate
                        && not (isBorrowingView transferOwnerType)
                        && not (isCopy Set.empty transferOwnerType)
                        ->
                        { Kind = MirTransfer(true, None, subject)
                          Type = subject.Type }
                    | _ -> subject

                block.Instructions.Add(MirDeclareLocal(local, false, subject.Type))
                block.Instructions.Add(MirStoreLocal(local, value)))

        let rec consumesWholeOwner subjectType pattern =
            match pattern with
            | HirBinding _ -> true
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> isCopy Set.empty subjectType
            | HirProductPattern(_, patternFields) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | _ -> false))
                    && not definition.Fields.IsEmpty
                    ->
                    let byField = patternFields |> Map.ofList

                    byField.Count = patternFields.Length
                    && (definition.Fields
                        |> List.forall (fun field ->
                            let fieldType = projectedType subjectType field.Type

                            match Map.tryFind field.FieldId byField with
                            | Some nested -> consumesWholeOwner fieldType nested
                            | None -> isCopy Set.empty fieldType))
                | _ -> false
            | HirCasePattern(typeId, caseId, payload) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when definition.Kind = HirUnion ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.CaseId = caseId)
                    |> Option.exists (fun case ->
                        (case.Fields
                         |> List.forall (fun field -> isCopy Set.empty (projectedType subjectType field.Type)))
                        || (payload.Length = case.Fields.Length
                            && List.forall2
                                (fun (field: HirFieldDefinition) (nested: HirPattern) ->
                                    consumesWholeOwner (projectedType subjectType field.Type) nested)
                                case.Fields
                                payload))
                | _ -> false

        let decomposesWholeOwner subjectType pattern =
            not (isCopy Set.empty subjectType)
            && (match pattern with
                | HirProductPattern _
                | HirCasePattern _ -> consumesWholeOwner subjectType pattern
                | _ -> false)

        let retirePatternOwner (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            if decomposesWholeOwner subject.Type pattern then
                match subject.Kind with
                | MirLoadLocal local -> block.Instructions.Add(MirRetireLocal(local, subject.Type))
                | _ -> invalidOp "consuming pattern has no local owner"

        let transferOwnedLocal (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ when not (isCopy Set.empty value.Type) ->
                { Kind = MirTransfer(true, None, value)
                  Type = value.Type }
            | MirTransfer(false, origin, ({ Kind = MirLoadLocal _ } as local)) when not (isCopy Set.empty value.Type) ->
                { value with
                    Kind = MirTransfer(true, origin, local) }
            | _ -> value

        let observePatternSubject (block: BlockDraft) local (subject: MirValue) =
            if stablePlace subject then
                subject
            else
                block.Instructions.Add(MirDeclareLocal(local, false, subject.Type))
                block.Instructions.Add(MirStoreLocal(local, transferOwnedLocal subject))

                { Kind = MirLoadLocal local
                  Type = subject.Type }

        let rec branchPattern (block: BlockDraft) (subject: MirValue) pattern success failure =
            match pattern with
            | HirWildcard
            | HirBinding _ -> block.Terminator <- Some(MirGoto success)
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ ->
                block.Terminator <- Some(MirBranch(patternCondition subject pattern, success, failure))
            | HirCasePattern(_, caseId, payload) ->
                let payloadBlock = createBlock ()

                block.Terminator <-
                    Some(
                        MirBranch(
                            { Kind = MirCaseTest(subject, caseId)
                              Type = builtins.Bool },
                            payloadBlock.Id,
                            failure
                        )
                    )

                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.map (fun (field, pattern) ->
                    { Kind = MirCasePayload(subject, caseId, field.FieldId)
                      Type = projectedType subject.Type field.Type },
                    pattern)
                |> branchPatterns payloadBlock success failure
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.map (fun (fieldId, pattern) ->
                    { Kind = MirField(subject, fieldId)
                      Type = projectedType subject.Type fieldDefinitions[fieldId].Type },
                    pattern)
                |> branchPatterns block success failure

        and branchPatterns (block: BlockDraft) success failure patterns =
            match patterns with
            | [] -> block.Terminator <- Some(MirGoto success)
            | [ subject, pattern ] -> branchPattern block subject pattern success failure
            | (subject, pattern) :: rest ->
                let next = createBlock ()
                branchPattern block subject pattern next.Id failure
                branchPatterns next success failure rest

        let mutable capturedFailureTarget: (LocalId * BlockId * TypeId) option = None

        let rec capturedFailures (expression: HirExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments, _) ->
                failureType :: many arguments
            | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
                failureType :: many (callable :: arguments)
            | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
            | HirListReserve(receiver, additional, HirCapture) -> builtins.AllocError :: many [ receiver; additional ]
            | HirListAdd(_, receiver, value, rejectedType, _, _, HirCapture) -> rejectedType :: many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, rejectedType, _, _, HirCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirTransfer(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _)
            | HirAwait(_, operand) -> capturedFailures operand
            | HirBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | HirProduct(_, values) -> values |> List.collect (snd >> capturedFailures)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> capturedFailures value
            | HirMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | HirCatch(_, _, handler, _) -> capturedFailures handler
            | HirAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let mutable patternPreview = Map.empty<LocalId, MirValue>

        let lowerFailureConversion (block: BlockDraft) targetType failed conversion =
            match conversion with
            | HirFailureIdentity -> block, failed
            | HirFailureFrom functionId ->
                let arguments =
                    [ { Kind = MirPass(0, Look, false, None, failed)
                        Type = failed.Type } ]

                if panicFunctions.Contains functionId then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(functionId, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = targetType }
                else
                    block,
                    { Kind = MirCall(functionId, arguments)
                      Type = targetType }

        let rec lowerExpressions block expressions =
            match expressions with
            | [] -> block, []
            | expression :: rest ->
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    block, [ value ]
                else
                    let block, values = lowerExpressions block rest
                    block, value :: values

        and lowerExpression (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let terminatedBefore =
                drafts |> Seq.filter _.Terminator.IsSome |> Seq.map _.Id |> Set.ofSeq

            let lowered = lowerExpressionRaw block expression

            drafts
            |> Seq.filter (fun draft -> draft.Terminator.IsSome && not (terminatedBefore.Contains draft.Id))
            |> Seq.iter (addSourcePoint expression.Origin)

            lowered

        and lowerExpressionRaw (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let result kind =
                block, { Kind = kind; Type = expression.Type }

            let lowerBoxArguments block (arguments: HirExpression list) =
                match arguments with
                | [ count; allocator; discharge; ({ Kind = HirCall(_, None, None, _) } as initialize) ] ->
                    let block, values = lowerExpressions block [ count; allocator; discharge ]

                    if block.Terminator.IsSome then
                        block, values
                    else
                        match initialize.Kind with
                        | HirCall(target, None, None, captures) ->
                            let block, captures = lowerExpressions block captures

                            block,
                            values
                            @ [ { Kind = MirCall(target, captures)
                                  Type = initialize.Type } ]
                        | _ -> invalidOp "verified OwnedArray.Create initializer is not a direct callback"
                | _ -> lowerExpressions block arguments

            match expression.Kind with
            | HirInt32Constant value -> result (MirInt32Constant value)
            | HirInt64Constant value -> result (MirInt64Constant value)
            | HirUnsignedConstant value -> result (MirUnsignedConstant value)
            | HirStringConstant value -> result (MirStringConstant value)
            | HirBooleanConstant value -> result (MirBooleanConstant value)
            | HirUnitConstant -> result MirUnitConstant
            | HirPanic ->
                block.Terminator <- Some MirPanic
                result (MirInt32Constant 0)
            | HirTrap ->
                block.Terminator <- Some MirTrap
                result (MirInt32Constant 0)
            | HirLocal local ->
                patternPreview
                |> Map.tryFind local
                |> Option.map (fun value -> block, value)
                |> Option.defaultWith (fun () -> result (MirLoadLocal local))
            | HirFunctionAddress target -> result (MirFunctionAddress target)
            | HirTransfer(retires, disarm, transferred) ->
                let block, transferred = lowerExpression block transferred

                block,
                { Kind = MirTransfer(retires, disarm, transferred)
                  Type = expression.Type }
            | HirPass(index, mode, retires, disarm, passed) ->
                let block, passed = lowerExpression block passed

                block,
                { Kind = MirPass(index, mode, retires, disarm, passed)
                  Type = expression.Type }
            | HirAwait(_, awaited) ->
                let block, awaited = lowerExpression block awaited

                let suspendInvoke terminator =
                    let success = createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(terminator success.Id)

                    success,
                    { Kind =
                        MirAwait
                            { Kind = MirInvokeSuccess predecessor
                              Type = expression.Type }
                      Type = expression.Type }

                match awaited.Kind with
                | MirCall(target, arguments) ->
                    suspendInvoke (fun success -> MirInvokeNoPanic(target, arguments, success))
                | MirCallableCall(callable, arguments) ->
                    suspendInvoke (fun success -> MirCallableInvoke(callable, arguments, success, None, None))
                | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                    suspendInvoke (fun success ->
                        MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, success, interfaceArguments))
                | _ ->
                    block,
                    { Kind = MirAwait awaited
                      Type = expression.Type }
            | HirClosedThunk(target, captures, resultType, failureType) ->
                let block, values = lowerExpressions block (captures |> List.map snd)

                block,
                { Kind =
                    MirClosedThunk(
                        target,
                        List.zip (captures |> List.map fst) values,
                        resultType,
                        failureType,
                        { Origins = []
                          Actions = []
                          Reclaims = [] }
                    )
                  Type = expression.Type }
            | HirCall(target, None, None, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                elif panicFunctions.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(target, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirCall(target, arguments)
                      Type = expression.Type }
            | HirCallableCall(callable, None, None, arguments) ->
                let block, values = lowerExpressions block (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                elif contract.NoPanic then
                    block,
                    { Kind = MirCallableCall(values.Head, values.Tail)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCallableInvoke(values.Head, values.Tail, successBlock.Id, None, Some panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCallableCall(callable, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, values = lowerExpressions block (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let panicBlock = if contract.NoPanic then None else Some(createBlock ())
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirCallableInvoke(
                                values.Head,
                                values.Tail,
                                successBlock.Id,
                                Some failureBlock.Id,
                                panicBlock |> Option.map _.Id
                            )
                        )

                    panicBlock |> Option.iter (fun panic -> panic.Terminator <- Some MirPanic)

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
                let block, values = lowerExpressions block (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let panicBlock = if contract.NoPanic then None else Some(createBlock ())
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirCallableInvoke(
                                    values.Head,
                                    values.Tail,
                                    successBlock.Id,
                                    Some failureBlock.Id,
                                    panicBlock |> Option.map _.Id
                                )
                            )

                        panicBlock |> Option.iter (fun panic -> panic.Terminator <- Some MirPanic)

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured callable failure has the wrong boundary type"
                    | None -> invalidOp "captured callable failure escaped catch/attempt HIR"
            | HirCallableCall _ -> invalidOp "malformed callable failure metadata"
            | HirBoxCreate(payloadType, HirPropagate conversion, arguments) ->
                let block, arguments = lowerBoxArguments block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = builtins.AllocError }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue builtins.AllocError)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirBoxCreate(payloadType, HirCapture, arguments) ->
                let block, arguments = lowerBoxArguments block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = builtins.AllocError ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id)
                            )

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = builtins.AllocError }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured Box allocation has the wrong boundary type"
                    | None -> invalidOp "captured Box allocation escaped catch/attempt HIR"
            | HirListReserve(receiver, additional, HirPropagate conversion) ->
                let block, values = lowerExpressions block [ receiver; additional ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirListReserve(values[0], values[1], successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = builtins.AllocError }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue builtins.AllocError)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirListReserve(receiver, additional, HirCapture) ->
                let block, values = lowerExpressions block [ receiver; additional ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = builtins.AllocError ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id
                        block.Terminator <- Some(MirListReserve(values[0], values[1], successBlock.Id, failureBlock.Id))

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = builtins.AllocError }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured List reservation has the wrong boundary type"
                    | None -> invalidOp "captured List reservation escaped catch/attempt HIR"
            | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) ->
                let block, values = lowerExpressions block [ receiver; value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver, value = values[0], values[1]

                    block.Terminator <-
                        if smallList then
                            Some(MirSmallListAdd(receiver, value, successBlock.Id, operationFailureBlock.Id))
                        else
                            Some(
                                MirListReserve(
                                    receiver,
                                    { Kind = MirUnsignedConstant 1UL
                                      Type = builtins.USize },
                                    successBlock.Id,
                                    operationFailureBlock.Id
                                )
                            )

                    if not smallList then
                        successBlock.Instructions.Add(
                            MirEvaluate
                                { Kind = MirBinary(receiver, MirListAddReserved, value)
                                  Type = builtins.Unit }
                        )

                    let returnedValue =
                        match value.Kind with
                        | MirPass(_, Take, false, None, passed) -> passed
                        | MirPass(_, Take, retires, cleanup, passed) ->
                            { Kind = MirTransfer(retires, cleanup, passed)
                              Type = passed.Type }
                        | _ -> invalidOp "verified List.Add value has no Take passing form"

                    let rejected =
                        { Kind =
                            MirProduct(
                                rejectedType,
                                [ valueField, returnedValue
                                  errorField,
                                  if smallList then
                                      let errorType = fieldDefinitions[errorField].Type
                                      let full = typeDefinitions[errorType].Cases.Head.CaseId

                                      { Kind = MirSumCase(errorType, full, [])
                                        Type = errorType }
                                  else
                                      { Kind = MirInvokeFailure predecessor
                                        Type = builtins.AllocError } ]
                            )
                          Type = rejectedType }

                    match failure with
                    | HirPropagate conversion ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                operationFailureBlock
                                (body.FailureType |> Option.defaultValue rejectedType)
                                rejected
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | HirCapture ->
                        match capturedFailureTarget with
                        | Some(errorLocal, failureTarget, targetType) when targetType = rejectedType ->
                            operationFailureBlock.Instructions.Add(MirStoreLocal(errorLocal, rejected))
                            operationFailureBlock.Terminator <- Some(MirGoto failureTarget)
                        | Some _ -> invalidOp "captured List.Add has the wrong boundary type"
                        | None -> invalidOp "captured List.Add escaped catch/attempt HIR"

                    successBlock,
                    { Kind =
                        if smallList then
                            MirUnitConstant
                        else
                            MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) ->
                let block, values = lowerExpressions block [ receiver; index; value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver, index, value = values[0], values[1], values[2]

                    block.Terminator <-
                        Some(MirSmallListSet(receiver, index, value, successBlock.Id, operationFailureBlock.Id))

                    let returnedValue =
                        match value.Kind with
                        | MirPass(_, Take, false, None, passed) -> passed
                        | MirPass(_, Take, retires, cleanup, passed) ->
                            { Kind = MirTransfer(retires, cleanup, passed)
                              Type = passed.Type }
                        | _ -> invalidOp "verified SmallList.Set value has no Take passing form"

                    let errorType = fieldDefinitions[errorField].Type
                    let outOfBounds = typeDefinitions[errorType].Cases.Head.CaseId

                    let rejected =
                        { Kind =
                            MirProduct(
                                rejectedType,
                                [ valueField, returnedValue
                                  errorField,
                                  { Kind = MirSumCase(errorType, outOfBounds, [])
                                    Type = errorType } ]
                            )
                          Type = rejectedType }

                    match failure with
                    | HirPropagate conversion ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                operationFailureBlock
                                (body.FailureType |> Option.defaultValue rejectedType)
                                rejected
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | HirCapture ->
                        match capturedFailureTarget with
                        | Some(errorLocal, failureTarget, targetType) when targetType = rejectedType ->
                            operationFailureBlock.Instructions.Add(MirStoreLocal(errorLocal, rejected))
                            operationFailureBlock.Terminator <- Some(MirGoto failureTarget)
                        | Some _ -> invalidOp "captured SmallList.Set has the wrong boundary type"
                        | None -> invalidOp "captured SmallList.Set escaped catch/attempt HIR"

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    if panicFunctions.Contains target then
                        let panicBlock = createBlock ()

                        block.Terminator <-
                            Some(
                                MirInvokeFailurePanic(
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    panicBlock.Id
                                )
                            )

                        panicBlock.Terminator <- Some MirPanic
                    else
                        block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some HirCapture, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        if panicFunctions.Contains target then
                            let panicBlock = createBlock ()

                            block.Terminator <-
                                Some(
                                    MirInvokeFailurePanic(
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        panicBlock.Id
                                    )
                                )

                            panicBlock.Terminator <- Some MirPanic
                        else
                            block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured failure call has the wrong boundary type"
                    | None -> invalidOp "captured failure call escaped catch/attempt HIR"
            | HirCall _ -> invalidOp "malformed HIR call failure metadata"
            | HirInterfaceCall(subject,
                               interfaceId,
                               target,
                               Some failureType,
                               Some(HirPropagate conversion),
                               arguments,
                               interfaceArguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    if panicInterfaceMethods.Contains target then
                        let panicBlock = createBlock ()

                        block.Terminator <-
                            Some(
                                MirInterfaceInvokeFailurePanic(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    panicBlock.Id,
                                    interfaceArguments
                                )
                            )

                        panicBlock.Terminator <- Some MirPanic
                    else
                        block.Terminator <-
                            Some(
                                MirInterfaceInvoke(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    interfaceArguments
                                )
                            )

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirInterfaceCall(subject,
                               interfaceId,
                               target,
                               Some failureType,
                               Some HirCapture,
                               arguments,
                               interfaceArguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        if panicInterfaceMethods.Contains target then
                            let panicBlock = createBlock ()

                            block.Terminator <-
                                Some(
                                    MirInterfaceInvokeFailurePanic(
                                        subject,
                                        interfaceId,
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        panicBlock.Id,
                                        interfaceArguments
                                    )
                                )

                            panicBlock.Terminator <- Some MirPanic
                        else
                            block.Terminator <-
                                Some(
                                    MirInterfaceInvoke(
                                        subject,
                                        interfaceId,
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        interfaceArguments
                                    )
                                )

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured interface failure call has the wrong boundary type"
                    | None -> invalidOp "captured interface failure call escaped catch/attempt HIR"
            | HirInterfaceCall(subject, interfaceId, target, None, None, arguments, interfaceArguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                elif panicInterfaceMethods.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirInterfaceInvokePanic(
                                subject,
                                interfaceId,
                                target,
                                arguments,
                                successBlock.Id,
                                panicBlock.Id,
                                interfaceArguments
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments)
                      Type = expression.Type }
            | HirInterfaceCall _ -> invalidOp "malformed HIR interface call failure metadata"
            | HirOpaquePack(implementer, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirOpaquePack(implementer, transferOwnedLocal value)
                  Type = expression.Type }
            | HirErasedPack(implementer, interfaceId, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirErasedPack(implementer, interfaceId, value)
                  Type = expression.Type }
            | HirUnary(HirNegate, operand) ->
                let block, operand = lowerExpression block operand

                if block.Terminator.IsSome then
                    block,
                    { Kind = MirUnary(MirNegate, operand)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    let zero =
                        { Kind = MirInt32Constant 0
                          Type = expression.Type }

                    block.Terminator <-
                        Some(
                            MirCheckedBinary(
                                zero,
                                MirSubtract,
                                operand,
                                expression.Type,
                                successBlock.Id,
                                panicBlock.Id
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirUnary(HirNot, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNot, operand)
                  Type = expression.Type }
            | HirUnary(HirUSizeFromU8, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirUSizeFromU8, operand)
                  Type = expression.Type }
            | HirUnary((HirUSizeFromU32 | HirU32TruncateUSize | HirU16FromU8 | HirI32TruncateU32 | HirCSizeFromUSize | HirUSizeTruncateI64 | HirNullPointer | HirPointerNullable | HirPointerIsNotNull as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirUSizeFromU32 -> MirUSizeFromU32
                    | HirU32TruncateUSize -> MirU32TruncateUSize
                    | HirU16FromU8 -> MirU16FromU8
                    | HirI32TruncateU32 -> MirI32TruncateU32
                    | HirCSizeFromUSize -> MirCSizeFromUSize
                    | HirUSizeTruncateI64 -> MirUSizeTruncateI64
                    | HirNullPointer -> MirNullPointer
                    | HirPointerNullable -> MirPointerNullable
                    | HirPointerIsNotNull -> MirPointerIsNotNull
                    | _ -> invalidOp "unreachable scalar conversion"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary(HirViewRead, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirViewRead, operand)
                  Type = expression.Type }
            | HirUnary((HirPointerRead | HirPointerTake | HirOwnedArrayAsPointer | HirPointerReinterpret | HirViewFromRaw | HirMutViewFromRaw | HirAssumeNonNull | HirOutTake | HirAssumeInit | HirUninitCreate as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirPointerRead -> MirPointerRead
                    | HirPointerTake -> MirPointerTake
                    | HirOwnedArrayAsPointer -> MirOwnedArrayAsPointer
                    | HirPointerReinterpret -> MirPointerReinterpret
                    | HirViewFromRaw -> MirViewFromRaw
                    | HirMutViewFromRaw -> MirMutViewFromRaw
                    | HirAssumeNonNull -> MirAssumeNonNull
                    | HirOutTake -> MirOutTake
                    | HirAssumeInit -> MirAssumeInit
                    | HirUninitCreate -> MirUninitCreate
                    | _ -> invalidOp "unreachable raw pointer intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary(HirStringByteCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirStringByteCount, operand)
                  Type = expression.Type }
            | HirUnary(HirBoxGet, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBoxGet, operand)
                  Type = expression.Type }
            | HirUnary(HirBoxGetMut, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBoxGetMut, operand)
                  Type = expression.Type }
            | HirUnary((HirSharedGet | HirSharedRetain | HirSharedDowngrade | HirSharedRelease | HirWeakUpgrade | HirWeakRelease as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirSharedGet -> MirSharedGet
                    | HirSharedRetain -> MirSharedRetain
                    | HirSharedDowngrade -> MirSharedDowngrade
                    | HirSharedRelease -> MirSharedRelease
                    | HirWeakUpgrade -> MirWeakUpgrade
                    | HirWeakRelease -> MirWeakRelease
                    | _ -> invalidOp "unreachable shared ownership intrinsic"

                if
                    block.Terminator.IsNone
                    && (operation = MirSharedRetain
                        || operation = MirSharedDowngrade
                        || operation = MirWeakUpgrade)
                then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCheckedRefCount(operation, operand, expression.Type, successBlock.Id, panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirUnary(operation, operand)
                      Type = expression.Type }
            | HirUnary(HirSpanCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanCount, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanCount, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanAsSpan, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanAsSpan, operand)
                  Type = expression.Type }
            | HirUnary(HirSpanAsPointer, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanAsPointer, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanAsPointer, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanAsPointer, operand)
                  Type = expression.Type }
            | HirUnary(HirSpanUtf8View, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanUtf8View, operand)
                  Type = expression.Type }
            | HirUnary(HirStringAsBytes, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirStringAsBytes, operand)
                  Type = expression.Type }
            | HirUnary((HirFixedArrayCount | HirFixedArrayAsSpan | HirFixedArrayAsMutableSpan as operation), operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirFixedArrayCount -> MirFixedArrayCount
                    | HirFixedArrayAsSpan -> MirFixedArrayAsSpan
                    | HirFixedArrayAsMutableSpan -> MirFixedArrayAsMutableSpan
                    | _ -> invalidOp "unreachable fixed-array intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirSpanIter | HirMutableSpanIter | HirMutableSpanMut | HirSpanNext | HirMutableSpanNext as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirSpanIter -> MirSpanIter
                    | HirMutableSpanIter -> MirMutableSpanIter
                    | HirMutableSpanMut -> MirMutableSpanMut
                    | HirSpanNext -> MirSpanNext
                    | HirMutableSpanNext -> MirMutableSpanNext
                    | _ -> invalidOp "unreachable span iterator intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty | HirListAsSpan | HirListAsMutableSpan | HirListIntoIter | HirListNext | HirListDischargeRemaining | HirOwnedArrayFromList | HirSmallListCreate | HirSmallListDischargeRemaining | HirSmallListCount | HirSmallListCapacity | HirSmallListClear | HirSmallListIntoIter | HirSmallListAsSpan | HirSmallListAsMutableSpan as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirListCount -> MirListCount
                    | HirListCapacity -> MirListCapacity
                    | HirListIsEmpty -> MirListIsEmpty
                    | HirListAsSpan -> MirListAsSpan
                    | HirListAsMutableSpan -> MirListAsMutableSpan
                    | HirListIntoIter -> MirListIntoIter
                    | HirListNext -> MirListNext
                    | HirListDischargeRemaining -> MirListDischargeRemaining
                    | HirOwnedArrayFromList -> MirOwnedArrayFromList
                    | HirSmallListCreate -> MirSmallListCreate
                    | HirSmallListDischargeRemaining -> MirSmallListDischargeRemaining
                    | HirSmallListCount -> MirSmallListCount
                    | HirSmallListCapacity -> MirSmallListCapacity
                    | HirSmallListClear -> MirSmallListClear
                    | HirSmallListIntoIter -> MirSmallListIntoIter
                    | HirSmallListAsSpan -> MirSmallListAsSpan
                    | HirSmallListAsMutableSpan -> MirSmallListAsMutableSpan
                    | _ -> invalidOp "unreachable list intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirThreadSpawn _ | HirThreadJoin _ as operation), operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind =
                    MirUnary(
                        (match operation with
                         | HirThreadSpawn target -> MirThreadSpawn target
                         | HirThreadJoin target -> MirThreadJoin target
                         | _ -> invalidOp "unreachable thread intrinsic"),
                        operand
                    )
                  Type = expression.Type }
            | HirAtomicOperation(operation, operands) ->
                let block, operands = lowerExpressions block operands

                block,
                { Kind = MirAtomicOperation(operation, operands)
                  Type = expression.Type }
            | HirBinary(left, operation, right) ->
                let block, left = lowerExpression block left

                let block, right =
                    if block.Terminator.IsSome then
                        block, left
                    else
                        lowerExpression block right

                let operation =
                    match operation with
                    | HirAdd -> MirAdd
                    | HirSubtract -> MirSubtract
                    | HirMultiply -> MirMultiply
                    | HirDivide -> MirDivide
                    | HirRemainder -> MirRemainder
                    | HirEqual -> MirEqual
                    | HirNotEqual -> MirNotEqual
                    | HirLess -> MirLess
                    | HirLessEqual -> MirLessEqual
                    | HirGreater -> MirGreater
                    | HirGreaterEqual -> MirGreaterEqual
                    | HirPointerWrite -> MirPointerWrite
                    | HirPointerOffset -> MirPointerOffset
                    | HirStringGetByteChecked -> MirStringGetByteChecked
                    | HirSpanPrefix -> MirSpanPrefix
                    | HirSpanFromRaw -> MirSpanFromRaw
                    | HirMutableSpanFromRaw -> MirMutableSpanFromRaw
                    | HirSpanGetChecked -> MirSpanGetChecked
                    | HirMutableSpanGetChecked -> MirMutableSpanGetChecked
                    | HirMutableSpanGetMutChecked -> MirMutableSpanGetMutChecked
                    | HirFixedArrayGetChecked -> MirFixedArrayGetChecked
                    | HirFixedArrayGetMutChecked -> MirFixedArrayGetMutChecked
                    | HirFixedArrayIndex -> MirFixedArrayIndex
                    | HirFixedArrayIntoIter -> MirFixedArrayIntoIter
                    | HirListGetChecked -> MirListGetChecked
                    | HirListAddReserved -> MirListAddReserved
                    | HirSmallListRemove -> MirSmallListRemove
                    | HirSmallListDrain -> MirSmallListDrain
                    | HirScopeSpawn target -> MirScopeSpawn target
                    | HirThreadScopeSpawn target -> MirThreadScopeSpawn target

                if block.Terminator.IsSome || not (requiresCheckedTerminator operation) then
                    block,
                    { Kind = MirBinary(left, operation, right)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCheckedBinary(left, operation, right, expression.Type, successBlock.Id, panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirProduct(typeId, fields) ->
                let block, values = lowerExpressions block (fields |> List.map snd)

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let values = values |> List.map transferOwnedLocal

                    block,
                    { Kind = MirProduct(typeId, List.zip (fields |> List.map fst) values)
                      Type = expression.Type }
            | HirFixedArray values ->
                let block, values = lowerExpressions block values

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirFixedArrayValue(values |> List.map transferOwnedLocal)
                      Type = expression.Type }
            | HirFixedArrayRepeat(value, length) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirFixedArrayRepeat(value, length)
                  Type = expression.Type }
            | HirField(receiver, field) ->
                let block, receiver = lowerExpression block receiver

                block,
                { Kind = MirField(receiver, field)
                  Type = expression.Type }
            | HirSumCase(typeId, caseId, payload) ->
                let block, payload = lowerExpressions block payload

                if block.Terminator.IsSome then
                    block,
                    { payload.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirSumCase(typeId, caseId, payload |> List.map transferOwnedLocal)
                      Type = expression.Type }
            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    let subject = observePatternSubject block subjectLocal subject

                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, builtins.Bool))
                    let whenTrue, whenFalse, joinBlock = createBlock (), createBlock (), createBlock ()

                    branchPattern block subject pattern whenTrue.Id whenFalse.Id

                    whenTrue.Instructions.Add(MirStoreLocal(resultLocal, boolValue true))
                    whenTrue.Terminator <- Some(MirGoto joinBlock.Id)
                    whenFalse.Instructions.Add(MirStoreLocal(resultLocal, boolValue false))
                    whenFalse.Terminator <- Some(MirGoto joinBlock.Id)

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = builtins.Bool }
            | HirFail(failureLocal, value, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when
                        failureType = value.Type && targetType = failureType
                        ->
                        block.Instructions.Add(MirStoreLocal(errorLocal, transferOwnedLocal value))
                        block.Terminator <- Some(MirGoto failureTarget)
                        block, { value with Type = expression.Type }
                    | HirPropagate conversion, _ ->
                        let failureEnd, value = lowerFailureConversion block failureType value conversion
                        failureEnd.Instructions.Add(MirDeclareLocal(failureLocal, false, value.Type))
                        failureEnd.Instructions.Add(MirStoreLocal(failureLocal, transferOwnedLocal value))

                        failureEnd.Terminator <-
                            Some(
                                MirFail
                                    { Kind = MirLoadLocal failureLocal
                                      Type = value.Type }
                            )

                        failureEnd, { value with Type = expression.Type }
                    | _ -> invalidOp "captured fail escaped its boundary"
            | HirCatch(value, errorLocal, handler, resultLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "catch HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture
                let mutable hasSuccess = false

                if successEnd.Terminator.IsNone then
                    hasSuccess <- true
                    successEnd.Instructions.Add(MirStoreLocal(resultLocal, transferOwnedLocal succeeded))
                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                let handlerEnd, handled = lowerExpression failureBlock handler

                if handlerEnd.Terminator.IsNone then
                    hasSuccess <- true
                    handlerEnd.Instructions.Add(MirStoreLocal(resultLocal, transferOwnedLocal handled))
                    handlerEnd.Terminator <- Some(MirGoto joinBlock.Id)

                if not hasSuccess then
                    joinBlock.Terminator <- Some MirUnreachable

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "attempt HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture

                if successEnd.Terminator.IsNone then
                    successEnd.Instructions.Add(
                        MirStoreLocal(
                            resultLocal,
                            { Kind = MirSumCase(expression.Type, okCase, [ transferOwnedLocal succeeded ])
                              Type = expression.Type }
                        )
                    )

                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                failureBlock.Instructions.Add(
                    MirStoreLocal(
                        resultLocal,
                        { Kind =
                            MirSumCase(
                                expression.Type,
                                errorCase,
                                [ transferOwnedLocal
                                      { Kind = MirLoadLocal errorLocal
                                        Type = failureType } ]
                            )
                          Type = expression.Type }
                    )
                )

                failureBlock.Terminator <- Some(MirGoto joinBlock.Id)

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, value.Type))
                    block.Instructions.Add(MirStoreLocal(resultLocal, transferOwnedLocal value))

                    let value =
                        { Kind = MirLoadLocal resultLocal
                          Type = value.Type }

                    let successBlock, failureBlock = createBlock (), createBlock ()
                    block.Terminator <- Some(MirTryResult(value, okCase, successBlock.Id, errorCase, failureBlock.Id))

                    let failed =
                        { Kind = MirCasePayload(value, errorCase, errorField)
                          Type = fieldDefinitions[errorField].Type }

                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        failureBlock.Instructions.Add(MirStoreLocal(errorLocal, failed))
                        failureBlock.Terminator <- Some(MirGoto failureTarget)
                    | HirPropagate conversion, _ ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                failureBlock
                                (body.FailureType |> Option.defaultValue failed.Type)
                                failed
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | _ -> invalidOp "captured try escaped its boundary"

                    successBlock,
                    { Kind = MirCasePayload(value, okCase, okField)
                      Type = expression.Type }
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                let deferredTransfer, subjectExpression =
                    match subject.Kind with
                    | HirTransfer(true, cleanup, nested) -> Some cleanup, nested
                    | _ -> None, subject

                let block, observedSubject = lowerExpression block subjectExpression

                if block.Terminator.IsSome then
                    block,
                    { observedSubject with
                        Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(subjectLocal, false, observedSubject.Type))

                    let temporaryOwner =
                        deferredTransfer.IsNone && not (isCopy Set.empty observedSubject.Type)

                    let observedSubject =
                        match deferredTransfer with
                        | Some _ -> observedSubject
                        | None ->
                            block.Instructions.Add(MirStoreLocal(subjectLocal, transferOwnedLocal observedSubject))

                            { Kind = MirLoadLocal subjectLocal
                              Type = observedSubject.Type }

                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                    let joinBlock = createBlock ()
                    let mutable testBlock = block
                    let mutable hasSuccess = false

                    let commitPattern (target: BlockDraft) pattern =
                        let owner =
                            match deferredTransfer with
                            | Some cleanup ->
                                target.Instructions.Add(
                                    MirStoreLocal(
                                        subjectLocal,
                                        { Kind = MirTransfer(true, cleanup, observedSubject)
                                          Type = observedSubject.Type }
                                    )
                                )

                                { Kind = MirLoadLocal subjectLocal
                                  Type = observedSubject.Type }
                            | None -> observedSubject

                        let retireOwner =
                            (deferredTransfer.IsSome || temporaryOwner)
                            && decomposesWholeOwner owner.Type pattern

                        bindPattern true retireOwner target owner pattern

                        if retireOwner then
                            retirePatternOwner target owner pattern

                    let lowerPreview preview target value =
                        let previous = patternPreview

                        patternPreview <-
                            preview
                            |> Map.fold (fun state local projected -> Map.add local projected state) previous

                        try
                            lowerExpression target value
                        finally
                            patternPreview <- previous

                    for arm in arms do
                        let armBlock = createBlock ()
                        let nextTest = createBlock ()
                        let preview = patternBindings observedSubject arm.Pattern |> Map.ofList

                        branchPattern testBlock observedSubject arm.Pattern armBlock.Id nextTest.Id

                        let valueStart =
                            match arm.Condition with
                            | None ->
                                commitPattern armBlock arm.Pattern
                                armBlock
                            | Some conditionExpression ->
                                let valueBlock = createBlock ()

                                match conditionExpression.Kind with
                                | HirIs(subjectExpression, conditionLocal, pattern, _) ->
                                    let conditionEnd, conditionSubject = lowerPreview preview armBlock subjectExpression

                                    if conditionEnd.Terminator.IsNone then
                                        let conditionSubject =
                                            observePatternSubject conditionEnd conditionLocal conditionSubject

                                        branchPattern conditionEnd conditionSubject pattern valueBlock.Id nextTest.Id
                                        commitPattern valueBlock arm.Pattern
                                        bindPattern true false valueBlock conditionSubject pattern
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable
                                | _ ->
                                    let conditionEnd, condition = lowerPreview preview armBlock conditionExpression

                                    if conditionEnd.Terminator.IsNone then
                                        conditionEnd.Terminator <-
                                            Some(MirBranch(condition, valueBlock.Id, nextTest.Id))

                                        commitPattern valueBlock arm.Pattern
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable

                                valueBlock

                        if valueStart.Terminator.IsNone then
                            let valueEnd, value = lowerExpression valueStart arm.Value

                            if valueEnd.Terminator.IsNone then
                                hasSuccess <- true
                                valueEnd.Instructions.Add(MirStoreLocal(resultLocal, transferOwnedLocal value))
                                valueEnd.Terminator <- Some(MirGoto joinBlock.Id)

                        testBlock <- nextTest

                    testBlock.Terminator <- Some MirUnreachable

                    if not hasSuccess then
                        joinBlock.Terminator <- Some MirUnreachable

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = expression.Type }

        let runDefers (block: BlockDraft) targetDepth active =
            let count = max 0 (List.length active - targetDepth)
            let cleanupIds = List.take count active

            if not cleanupIds.IsEmpty then
                block.Instructions.Add(MirRunCleanups cleanupIds)

            List.skip count active

        let rec disarmedCleanups (expression: HirExpression) =
            let many values = values |> List.collect disarmedCleanups

            match expression.Kind with
            | HirTransfer(_, cleanup, nested)
            | HirPass(_, _, _, cleanup, nested) -> (cleanup |> Option.toList) @ disarmedCleanups nested
            | HirAwait(_, nested) -> disarmedCleanups nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirAtomicOperation(_, values)
            | HirFixedArray values
            | HirSumCase(_, _, values) -> many values
            | HirCallableCall(callable, _, _, values) -> many (callable :: values)
            | HirClosedThunk(_, captures, _, _) -> captures |> List.collect (snd >> disarmedCleanups)
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _)
            | HirFixedArrayRepeat(nested, _) -> disarmedCleanups nested
            | HirBinary(left, _, right) -> disarmedCleanups left @ disarmedCleanups right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> disarmedCleanups)
            | HirMatch(subject, _, arms, _) -> disarmedCleanups subject
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> disarmedCleanups value
            | HirCatch(value, _, _, _) -> disarmedCleanups value
            | _ -> []

        let afterExpression active expression =
            let disarmed = disarmedCleanups expression |> Set.ofList
            active |> List.filter (disarmed.Contains >> not)

        let rec containsBreakForCurrentLoop statement =
            match statement with
            | HirBreak _ -> true
            | HirIf(_, yes, no, _) -> (yes @ no) |> List.exists containsBreakForCurrentLoop
            | HirWhile(_, body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> body |> List.exists containsBreakForCurrentLoop
            | HirLoop _ -> false
            | _ -> false

        let rec lowerStatements (current: BlockDraft option) breakTarget continueTarget scopeDepth active statements =
            match current, statements with
            | Some block, [] -> Some block, runDefers block scopeDepth active
            | None, _ -> None, active
            | Some block, statement :: rest ->
                let next, nextActive =
                    match statement with
                    | HirLocalDeclaration(local, mutable', expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirDeclareLocal(local, mutable', value.Type))
                            addSourceInstruction origin block (MirStoreLocal(local, transferOwnedLocal value))
                            Some block, nextActive
                    | HirAssignment(local, expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirStoreLocal(local, transferOwnedLocal value))
                            Some block, nextActive
                    | HirFieldAssignment(target, expression, origin) ->
                        let rec place path (target: HirExpression) =
                            match target.Kind with
                            | HirLocal local -> Some(local, path)
                            | HirField(receiver, field) -> place ((receiver.Type, field) :: path) receiver
                            | _ -> None

                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        match block.Terminator, place [] target with
                        | Some _, _ -> None, nextActive
                        | None, Some(local, path) ->
                            addSourceInstruction origin block (MirStoreField(local, path, value))
                            Some block, nextActive
                        | None, None -> invalidOp "verified HIR field assignment has no local place root"
                    | HirExpressionStatement(expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirEvaluate value)
                            Some block, nextActive
                    | HirReturn(returnLocal, expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsNone then
                            if carriesView value.Type && nextActive.IsEmpty then
                                block.Terminator <- Some(MirReturn value)
                            else
                                addSourceInstruction origin block (MirDeclareLocal(returnLocal, false, value.Type))
                                addSourceInstruction origin block (MirStoreLocal(returnLocal, transferOwnedLocal value))
                                runDefers block 0 nextActive |> ignore

                                block.Terminator <-
                                    Some(
                                        MirReturn
                                            { Kind = MirLoadLocal returnLocal
                                              Type = value.Type }
                                    )

                            addSourcePoint origin block

                        None, active
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        let conditionExpression = condition
                        let conditionActive = afterExpression active conditionExpression

                        let trueBlock, falseBlock, joinBlock =
                            createBlock (), createBlock (), createBlock ()

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression block subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                let subject = observePatternSubject conditionEnd subjectLocal subject

                                branchPattern conditionEnd subject pattern trueBlock.Id falseBlock.Id
                                bindPattern true false trueBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression block conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, trueBlock.Id, falseBlock.Id))

                        if not conditionContinues then
                            trueBlock.Terminator <- Some MirUnreachable
                            falseBlock.Terminator <- Some MirUnreachable
                            joinBlock.Terminator <- Some MirUnreachable
                            None, active
                        else
                            let trueEnd, _ =
                                lowerStatements
                                    (Some trueBlock)
                                    breakTarget
                                    continueTarget
                                    conditionActive.Length
                                    conditionActive
                                    whenTrue

                            let falseEnd, _ =
                                lowerStatements
                                    (Some falseBlock)
                                    breakTarget
                                    continueTarget
                                    conditionActive.Length
                                    conditionActive
                                    whenFalse

                            for ending in [ trueEnd; falseEnd ] do
                                match ending with
                                | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                                | None -> ()

                            if trueEnd.IsNone && falseEnd.IsNone then
                                joinBlock.Terminator <- Some MirUnreachable
                                None, conditionActive
                            else
                                Some joinBlock, conditionActive
                    | HirWhile(condition, body, _) ->
                        let conditionExpression = condition

                        let conditionBlock, bodyBlock, exitBlock =
                            createBlock (), createBlock (), createBlock ()

                        block.Terminator <- Some(MirGoto conditionBlock.Id)

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression conditionBlock subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                let subject = observePatternSubject conditionEnd subjectLocal subject

                                branchPattern conditionEnd subject pattern bodyBlock.Id exitBlock.Id
                                bindPattern true false bodyBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression conditionBlock conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, bodyBlock.Id, exitBlock.Id))

                        if not conditionContinues then
                            bodyBlock.Terminator <- Some MirUnreachable
                            exitBlock.Terminator <- Some MirUnreachable
                            None, active
                        else
                            match
                                lowerStatements
                                    (Some bodyBlock)
                                    (Some(exitBlock.Id, active.Length))
                                    (Some(conditionBlock.Id, active.Length))
                                    active.Length
                                    active
                                    body
                                |> fst
                            with
                            | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                            | None -> ()

                            Some exitBlock, active
                    | HirLoop(body, _) ->
                        let bodyBlock, exitBlock = createBlock (), createBlock ()
                        let exits = body |> List.exists containsBreakForCurrentLoop
                        block.Terminator <- Some(MirGoto bodyBlock.Id)

                        match
                            lowerStatements
                                (Some bodyBlock)
                                (Some(exitBlock.Id, active.Length))
                                (Some(bodyBlock.Id, active.Length))
                                active.Length
                                active
                                body
                            |> fst
                        with
                        | Some ending -> ending.Terminator <- Some(MirGoto bodyBlock.Id)
                        | None -> ()

                        if exits then
                            Some exitBlock, active
                        else
                            exitBlock.Terminator <- Some MirUnreachable
                            None, active
                    | HirBreak _ ->
                        match breakTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirContinue _ ->
                        match continueTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirDefer(cleanupId, target, captures, _) ->
                        block.Instructions.Add(MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)))
                        Some block, cleanupId :: active
                    | HirUse(cleanupId, local, target, expression, _) ->
                        let nextActive = afterExpression active expression
                        let actionBlock, value = lowerExpression block expression

                        if actionBlock.Terminator.IsSome then
                            None, nextActive
                        else
                            actionBlock.Instructions.Add(MirDeclareLocal(local, true, value.Type))
                            actionBlock.Instructions.Add(MirStoreLocal(local, transferOwnedLocal value))

                            let cleanup =
                                match target with
                                | CallableEnvironmentCleanupTarget typeId -> MirCallableCleanup(local, typeId)
                                | StaticCleanupTarget target ->
                                    intrinsicCleanup Set.empty value.Type
                                    |> Option.map (fun operation -> MirIntrinsicCleanup(local, value.Type, operation))
                                    |> Option.defaultValue (MirStaticCleanup(local, value.Type, target))

                            actionBlock.Instructions.Add(MirRegisterCleanup(cleanupId, cleanup))

                            Some actionBlock, cleanupId :: nextActive
                    | HirAwaitFor(statements, _)
                    | HirBlock(statements, _) ->
                        lowerStatements (Some block) breakTarget continueTarget active.Length active statements

                lowerStatements next breakTarget continueTarget scopeDepth nextActive rest

        let entry = createBlock ()
        lowerStatements (Some entry) None None 0 [] body.Statements |> ignore

        { FunctionId = body.FunctionId
          BodyId = body.BodyId
          OwnerTypeId = body.OwnerTypeId
          HasReceiver = body.HasReceiver
          IsCleanup = body.IsCleanup
          UnsafeCallerObligation = body.UnsafeCallerObligation
          Pure = body.Pure
          NoAlloc = body.NoAlloc
          NonBlocking = body.NonBlocking
          Effects = body.Effects
          Blocking = body.Blocking
          CompilerPrimitive = body.CompilerPrimitive
          ConcurrencyPrimitive = body.ConcurrencyPrimitive
          RuntimeLinkRole = body.RuntimeLinkRole
          Execution = body.ActualExecution
          PublishedExecution = body.PublishedExecution
          Frame = None
          Relations = body.Relations
          AccessSummary = body.AccessSummary
          Parameters =
            body.Parameters
            |> List.map (fun parameter ->
                { LocalId = parameter.LocalId
                  Role = parameter.Role
                  Mode = parameter.Mode
                  Type = parameter.Type })
          TakeFailureDispositions = body.TakeFailureDispositions
          ResultType = body.ResultType
          FailureType = body.FailureType
          Blocks =
            drafts
            |> Seq.map (fun (block: BlockDraft) ->
                ({ Id = block.Id
                   Instructions = block.Instructions |> Seq.toList
                   Terminator = block.Terminator }
                : MirBlock))
            |> Seq.toList },
        (sourcePoints |> Seq.toList)

    let lower builtins (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir

        let panicFunctions, _ = Hir.exitFacts verifiedHir

        let panicInterfaceMethods =
            hir.Conformances
            |> List.collect _.MethodBindings
            |> List.choose (fun (slot, target) -> if panicFunctions.Contains target then Some slot else None)
            |> Set.ofList

        let templates =
            hir.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            hir.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            hir.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let aliasParameters =
            hir.TypeAliases
            |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId)
            |> Set.ofList

        let fixedArrays =
            hir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let structuralTypes =
            hir.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec aliasDependent visiting typeId =
            aliasParameters.Contains typeId
            || (not (Set.contains typeId visiting)
                && (let visiting = Set.add typeId visiting
                    let dependent = aliasDependent visiting

                    (Map.tryFind typeId applications
                     |> Option.exists (fun application -> application.Arguments |> List.exists dependent))
                    || (Map.tryFind typeId fixedArrays
                        |> Option.exists (fun array -> dependent array.ElementTypeId))
                    || (Map.tryFind typeId structuralTypes
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirTuple elements -> elements |> List.exists dependent
                            | HirCallable contract ->
                                [ yield! contract.ParameterTypes
                                  yield contract.ResultType
                                  yield! contract.FailureType |> Option.toList ]
                                |> List.exists dependent
                            | _ -> false))))

        let fixedArraysByKey =
            hir.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let callables =
            hir.Types
            |> List.choose (fun (definition: HirTypeDefinition) ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callablesByContract =
            callables
            |> Map.toList
            |> List.map (fun (typeId, contract) -> contract, typeId)
            |> Map.ofList

        let substitute substitution root =
            let resolved = Dictionary<TypeId, TypeId>()
            let active = HashSet<TypeId>()
            let pending = Stack<TypeId * bool>()
            pending.Push(root, false)

            let value typeId =
                match resolved.TryGetValue typeId with
                | true, replacement -> replacement
                | false, _ -> typeId

            while pending.Count > 0 do
                let typeId, expanded = pending.Pop()

                match Map.tryFind typeId substitution with
                | Some replacement -> resolved[typeId] <- replacement
                | None when resolved.ContainsKey typeId -> ()
                | None when expanded ->
                    active.Remove typeId |> ignore

                    match
                        Map.tryFind typeId callables, Map.tryFind typeId applications, Map.tryFind typeId fixedArrays
                    with
                    | Some contract, _, _ ->
                        let replacement: CallableContract =
                            { contract with
                                ParameterTypes = contract.ParameterTypes |> List.map value
                                ResultType = value contract.ResultType
                                FailureType = contract.FailureType |> Option.map value }

                        resolved[typeId] <-
                            if replacement = contract then
                                typeId
                            else
                                Map.tryFind replacement callablesByContract |> Option.defaultValue typeId
                    | None, None, None -> resolved[typeId] <- typeId
                    | None, None, Some array ->
                        let element = value array.ElementTypeId

                        resolved[typeId] <-
                            if element = array.ElementTypeId then
                                typeId
                            else
                                Map.tryFind (element, array.Length) fixedArraysByKey
                                |> Option.defaultValue typeId
                    | None, Some application, _ ->
                        let arguments = application.Arguments |> List.map value

                        resolved[typeId] <-
                            if arguments = application.Arguments then
                                typeId
                            else
                                applicationsByKey
                                |> Map.tryFind (application.TemplateTypeId, arguments)
                                |> Option.map _.TypeId
                                |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match
                        Map.tryFind typeId callables, Map.tryFind typeId applications, Map.tryFind typeId fixedArrays
                    with
                    | Some contract, _, _ ->
                        [ yield! contract.ParameterTypes
                          yield contract.ResultType
                          yield! contract.FailureType |> Option.toList ]
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, Some application, _ ->
                        application.Arguments
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, None, Some array -> pending.Push(array.ElementTypeId, false)
                    | _ -> ()
                | None -> resolved[typeId] <- typeId

            value root

        let materializedApplications =
            hir.TypeApplications
            |> List.filter (fun application -> not (aliasDependent Set.empty application.TypeId))
            |> List.choose (fun application ->
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.map (fun template ->
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let fieldIds = application.FieldIds |> Map.ofList
                    let caseIds = application.CaseIds |> Map.ofList

                    let lowerField (field: HirFieldDefinition) =
                        { field with
                            FieldId = fieldIds[field.FieldId]
                            Type = substitute substitution field.Type }

                    let kind =
                        match template.Definition.Kind with
                        | HirTuple elements -> HirTuple(elements |> List.map (substitute substitution))
                        | HirOpaque payload -> HirOpaque(substitute substitution payload)
                        | HirBox payload -> HirBox(substitute substitution payload)
                        | HirView payload -> HirView(substitute substitution payload)
                        | HirMutView payload -> HirMutView(substitute substitution payload)
                        | HirSpan payload -> HirSpan(substitute substitution payload)
                        | HirMutableSpan payload -> HirMutableSpan(substitute substitution payload)
                        | HirList payload -> HirList(substitute substitution payload)
                        | HirSmallList(payload, storage, capacity) ->
                            HirSmallList(substitute substitution payload, substitute substitution storage, capacity)
                        | HirOwnedArray payload -> HirOwnedArray(substitute substitution payload)
                        | HirShared payload -> HirShared(substitute substitution payload)
                        | HirWeak payload -> HirWeak(substitute substitution payload)
                        | HirAtomic payload -> HirAtomic(substitute substitution payload)
                        | HirRawPointer(pointerKind, payload) ->
                            HirRawPointer(pointerKind, substitute substitution payload)
                        | HirCFunctionPointer(convention, parameters, result) ->
                            HirCFunctionPointer(
                                convention,
                                parameters |> List.map (substitute substitution),
                                substitute substitution result
                            )
                        | HirCallable contract ->
                            HirCallable
                                { contract with
                                    ParameterTypes = contract.ParameterTypes |> List.map (substitute substitution)
                                    ResultType = substitute substitution contract.ResultType
                                    FailureType = contract.FailureType |> Option.map (substitute substitution) }
                        | kind -> kind

                    { template.Definition with
                        TypeId = application.TypeId
                        Kind = kind
                        Fields = template.Definition.Fields |> List.map lowerField
                        Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { case with
                                    CaseId = caseIds[case.CaseId]
                                    Fields = case.Fields |> List.map lowerField }) }))

        let concreteTypes =
            hir.Types
            |> List.filter (fun definition -> not (aliasDependent Set.empty definition.TypeId))

        let allTypes = concreteTypes @ materializedApplications

        let typeDefinitions =
            allTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec carriesView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.Allocator
                || typeId = builtins.AllocError
                || (FfiBinding.tryScalar builtins typeId |> Option.isSome)
            then
                false
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && carriesView (Set.add typeId visiting) array.ElementTypeId
                | None -> true
                | Some definition when
                    definition.Kind = HirViewStruct
                    || (match definition.Kind with
                        | HirView _
                        | HirMutView _
                        | HirSpan _
                        | HirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = HirOpaque representation } -> carriesView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> carriesView (Set.add typeId visiting) field.Type)

        let carriesView = carriesView Set.empty

        let cases =
            allTypes
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let fieldDefinitions =
            allTypes
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field)
            |> Map.ofList

        let lowerField (field: HirFieldDefinition) : MirFieldDefinition =
            { FieldId = field.FieldId
              Name = field.Name
              Type = field.Type }

        let lowerConstant (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number ->
                { Kind = MirInt32Constant number
                  Type = value.Type }
            | HirInt64Constant number ->
                { Kind = MirInt64Constant number
                  Type = value.Type }
            | HirUnsignedConstant number ->
                { Kind = MirUnsignedConstant number
                  Type = value.Type }
            | HirBooleanConstant boolean ->
                { Kind = MirBooleanConstant boolean
                  Type = value.Type }
            | _ -> failwith "verified associated const is not primitive"

        let lowerBody =
            lowerFunction
                builtins
                typeDefinitions
                applications
                applicationsByKey
                fieldDefinitions
                cases
                panicFunctions
                panicInterfaceMethods
                carriesView

        let loweredTemplates =
            hir.FunctionTemplates
            |> List.map (fun template -> template, lowerBody template.Body)

        let loweredBodies = hir.Bodies |> List.map (fun body -> body, lowerBody body)

        let rec localOrigins functionId statement =
            match statement with
            | HirLocalDeclaration(local, _, _, origin)
            | HirUse(_, local, _, _, origin) ->
                [ { FunctionId = functionId
                    LocalId = local
                    Origin = origin } ]
            | HirIf(_, yes, no, _) -> (yes @ no) |> List.collect (localOrigins functionId)
            | HirWhile(_, body, _)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> body |> List.collect (localOrigins functionId)
            | _ -> []

        let sourceBlocks =
            (loweredTemplates |> List.map (fun (_, (function', _)) -> function'))
            @ (loweredBodies |> List.map (fun (_, (function', _)) -> function'))
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.map (fun block -> function'.FunctionId, block.Id, block.Instructions.Length))

        let sourceLocals =
            ((hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies)
            |> List.collect (fun body ->
                (body.Parameters
                 |> List.map (fun parameter -> body.FunctionId, parameter.LocalId))
                @ (body.Statements
                   |> List.collect (localOrigins body.FunctionId)
                   |> List.map (fun origin -> origin.FunctionId, origin.LocalId)))
            |> List.distinct

        let sourcePoints =
            (loweredTemplates |> List.collect (fun (_, (_, points)) -> points))
            @ (loweredBodies |> List.collect (fun (_, (_, points)) -> points))

        let functionOrigins =
            (hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies
            |> List.map (fun body ->
                { FunctionId = body.FunctionId
                  Origin = body.Origin })

        let sourceLocalOrigins =
            ((hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies)
            |> List.collect (fun body ->
                (body.Parameters
                 |> List.map (fun parameter ->
                     { FunctionId = body.FunctionId
                       LocalId = parameter.LocalId
                       Origin = parameter.Origin }))
                @ (body.Statements |> List.collect (localOrigins body.FunctionId)))

        let lowered =
            { Phase = SemanticGeneric
              ModuleName = hir.ModuleName
              MainFunctionId = hir.MainFunctionId
              CExports = hir.CExports
              RequireExecutableEntry = Hir.requiresExecutableEntry verifiedHir
              Types =
                concreteTypes
                |> List.map (fun definition ->
                    { TypeId = definition.TypeId
                      Name = definition.Name
                      Representation = definition.Representation
                      MoveOnlyRoot = definition.MoveOnlyRoot
                      MustDropRoot = definition.MustDropRoot
                      NoSendRoot = definition.NoSendRoot
                      NoSuspendRoot = definition.NoSuspendRoot
                      Kind =
                        match definition.Kind with
                        | HirStruct -> MirStruct
                        | HirViewStruct -> MirViewStruct
                        | HirTuple elements -> MirTuple elements
                        | HirEnum -> MirEnum
                        | HirFlagsEnum -> MirFlagsEnum
                        | HirUnion -> MirUnion
                        | HirOpaque representation -> MirOpaque representation
                        | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                        | HirBox payload -> MirBox payload
                        | HirView payload -> MirView payload
                        | HirMutView payload -> MirMutView payload
                        | HirSpan payload -> MirSpan payload
                        | HirMutableSpan payload -> MirMutableSpan payload
                        | HirList payload -> MirList payload
                        | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                        | HirOwnedArray payload -> MirOwnedArray payload
                        | HirShared payload -> MirShared payload
                        | HirWeak payload -> MirWeak payload
                        | HirAtomic payload -> MirAtomic payload
                        | HirRawPointer(kind, payload) -> MirRawPointer(kind, payload)
                        | HirCFunctionPointer(convention, parameters, result) ->
                            MirCFunctionPointer(convention, parameters, result)
                        | HirCallable contract -> MirCallable contract
                      Fields = definition.Fields |> List.map lowerField
                      Cases =
                        definition.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Name = case.Name
                              Fields = case.Fields |> List.map lowerField }) })
              TypeTemplates =
                hir.TypeTemplates
                |> List.map (fun template ->
                    { Definition =
                        { TypeId = template.Definition.TypeId
                          Name = template.Definition.Name
                          Representation = template.Definition.Representation
                          MoveOnlyRoot = template.Definition.MoveOnlyRoot
                          MustDropRoot = template.Definition.MustDropRoot
                          NoSendRoot = template.Definition.NoSendRoot
                          NoSuspendRoot = template.Definition.NoSuspendRoot
                          Kind =
                            match template.Definition.Kind with
                            | HirStruct -> MirStruct
                            | HirViewStruct -> MirViewStruct
                            | HirTuple elements -> MirTuple elements
                            | HirEnum -> MirEnum
                            | HirFlagsEnum -> MirFlagsEnum
                            | HirUnion -> MirUnion
                            | HirOpaque representation -> MirOpaque representation
                            | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                            | HirBox payload -> MirBox payload
                            | HirView payload -> MirView payload
                            | HirMutView payload -> MirMutView payload
                            | HirSpan payload -> MirSpan payload
                            | HirMutableSpan payload -> MirMutableSpan payload
                            | HirList payload -> MirList payload
                            | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                            | HirOwnedArray payload -> MirOwnedArray payload
                            | HirShared payload -> MirShared payload
                            | HirWeak payload -> MirWeak payload
                            | HirAtomic payload -> MirAtomic payload
                            | HirRawPointer(kind, payload) -> MirRawPointer(kind, payload)
                            | HirCFunctionPointer(convention, parameters, result) ->
                                MirCFunctionPointer(convention, parameters, result)
                            | HirCallable contract -> MirCallable contract
                          Fields = template.Definition.Fields |> List.map lowerField
                          Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { CaseId = case.CaseId
                                  Name = case.Name
                                  Fields = case.Fields |> List.map lowerField }) }
                      Parameters =
                        template.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind }) })
              TypeApplications =
                hir.TypeApplications
                |> List.filter (fun application -> not (aliasDependent Set.empty application.TypeId))
                |> List.map (fun application ->
                    { TypeId = application.TypeId
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = application.Arguments
                      FieldIds = application.FieldIds
                      CaseIds = application.CaseIds
                      Concrete = application.Concrete })
              TypeConstructors =
                hir.TypeConstructors
                |> List.map (fun constructor ->
                    { TypeId = constructor.TypeId
                      TemplateTypeId = constructor.TemplateTypeId
                      Arguments = constructor.Arguments })
              FixedArrays =
                hir.FixedArrays
                |> List.filter (fun array -> not (aliasDependent Set.empty array.ElementTypeId))
                |> List.map (fun array ->
                    { TypeId = array.TypeId
                      ElementTypeId = array.ElementTypeId
                      Length = array.Length })
              FunctionTemplates =
                loweredTemplates
                |> List.map (fun (template, (function', _)) ->
                    { Function = function'
                      Parameters =
                        template.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      GenerativeParameter = template.GenerativeParameter
                      Constraints = template.Constraints })
              FunctionApplications =
                hir.FunctionApplications
                |> List.map (fun application ->
                    { FunctionId = application.FunctionId
                      BodyId = application.BodyId
                      TemplateFunctionId = application.TemplateFunctionId
                      ConcurrencyPrimitive = application.ConcurrencyPrimitive
                      Effects = application.Effects
                      Blocking = application.Blocking
                      Arguments = application.Arguments
                      GenerativeDomain = application.GenerativeDomain
                      LocalIds = application.LocalIds
                      Concrete = application.Concrete })
              ImportedFunctions =
                hir.ImportedFunctions
                |> List.map (fun imported ->
                    { FunctionId = imported.FunctionId
                      Name = imported.Name
                      LinkName = imported.LinkName
                      Ffi = imported.Ffi
                      UnsafeCallerObligation = imported.UnsafeCallerObligation
                      OwnerTypeId = imported.OwnerTypeId
                      ConcurrencyPrimitive = imported.ConcurrencyPrimitive
                      RuntimeLinkRole = imported.RuntimeLinkRole
                      IsCleanup = imported.IsCleanup
                      HasReceiver = imported.HasReceiver
                      ParameterRoles = imported.ParameterRoles
                      ParameterModes = imported.ParameterModes
                      ParameterTypes = imported.ParameterTypes
                      TakeFailureDispositions = imported.TakeFailureDispositions
                      ResultType = imported.ResultType
                      FailureType = imported.FailureType
                      Pure = imported.Pure
                      NoAlloc = imported.NoAlloc
                      NonBlocking = imported.NonBlocking
                      Effects = imported.Effects
                      Blocking = imported.Blocking
                      MayPanic = imported.MayPanic
                      MayTrap = imported.MayTrap
                      Execution = imported.ActualExecution
                      Relations = imported.Relations
                      AccessSummary = imported.AccessSummary })
              Interfaces =
                hir.Interfaces
                |> List.map (fun interface' ->
                    { InterfaceId = interface'.InterfaceId
                      SelfTypeId = interface'.SelfTypeId
                      FailureConversion = interface'.FailureConversion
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
                      AssociatedTypes = interface'.AssociatedTypes
                      AssociatedConsts =
                        interface'.AssociatedConsts
                        |> List.map (fun (typeId, value) -> typeId, (value |> Option.map lowerConstant))
                      AssociatedRelations = interface'.AssociatedRelations
                      Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { FunctionId = method'.FunctionId
                              HasReceiver = method'.HasReceiver
                              Parameters =
                                method'.Parameters
                                |> List.map (fun parameter ->
                                    { TypeId = parameter.TypeId
                                      Kind = parameter.Kind })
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
                              Relations = method'.Relations
                              AccessSummary = method'.AccessSummary
                              RelationApplications = method'.RelationApplications
                              HasDefault = method'.HasDefault }) })
              Conformances =
                hir.Conformances
                |> List.map (fun conformance ->
                    { ConformanceId = conformance.ConformanceId
                      ParentConformanceId = conformance.ParentConformanceId
                      Parameters =
                        conformance.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      TargetTypeId = conformance.TargetTypeId
                      InterfaceId = conformance.InterfaceId
                      InterfaceArguments = conformance.InterfaceArguments
                      AssociatedTypes = conformance.AssociatedTypes
                      AssociatedConsts = conformance.AssociatedConsts |> List.map lowerConstant
                      AssociatedRelations = conformance.AssociatedRelations
                      MethodBindings = conformance.MethodBindings })
              SpecializationSelections = []
              OpaqueInterfaces =
                hir.OpaqueInterfaces
                |> List.map (fun opaque ->
                    { TypeId = opaque.TypeId
                      FunctionId = opaque.FunctionId
                      InterfaceId = opaque.InterfaceId
                      InterfaceArguments = opaque.InterfaceArguments
                      ImplementerTypeId = opaque.ImplementerTypeId })
              ErasedInterfaces =
                hir.ErasedInterfaces
                |> List.map (fun erased ->
                    { TypeId = erased.TypeId
                      InterfaceId = erased.InterfaceId
                      InterfaceArguments = erased.InterfaceArguments })
              SourceMapProof =
                SourceMapProof(sourceBlocks, sourceLocals, sourcePoints, functionOrigins, sourceLocalOrigins)
              SourceBlocks = sourceBlocks
              SourceLocals = sourceLocals
              SourcePoints = sourcePoints
              FunctionOrigins = functionOrigins
              LocalOrigins = sourceLocalOrigins
              Functions = loweredBodies |> List.map (fun (_, (function', _)) -> function') }

        MirBody(builtins, captureEventEffectAuthority builtins lowered, lowered)



    let tryAdmitUnchecked builtins body =
        verifyUnchecked CodegenReady builtins Map.empty Map.empty body
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    let tryAdmitSemanticGenericUnchecked forge (MirBody(builtins, authority, body): MirBody<SemanticGenericState>) =
        let forged = forge body

        verifyEventEffectAuthority authority forged
        |> Result.bind (
            verifyUnchecked SemanticGeneric builtins authority.ConcurrencyPrimitives authority.ConcurrencySignatures
        )
        |> Result.map ignore
