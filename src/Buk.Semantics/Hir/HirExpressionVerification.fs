// What this file is:
// HirExpressionVerification owns typed HIR body admission.
// What it does:
// Checks patterns, expressions, conditions, statements and typed failure barriers.
// Why and how:
// Expression and condition recursion share one implementation; body identity and used unsafe evidence are explicit inputs, never an ambient mutable body cursor.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirExpressionFacts =
    { CrossingState: CrossingState<TypeId> }

// Program-wide body check inputs and invocation-local caches; never retained by VerifiedHir.
// Per-body traversal state (the loop depth) lives in HirExpressionScope.
// Body origin sets freeze the three distinct classifications for this normalized program.
type internal HirBodyVerificationContext =
    { ActiveAssociatedSubstitutions: HirSubstitutionState
      AllocatorConstrainedTypes: Set<TypeId>
      CopyBoundTypes: CopyBounds<TypeId>
      TypeParameters: Set<TypeId>
      ApplicationTemplates: Map<FunctionId, HirFunctionTemplate>
      Applications: Map<TypeId, HirTypeApplication>
      ApplicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>
      AssociatedSlots: Map<TypeId, HirInterface * int>
      BodiesById: Map<FunctionId, HirBody>
      BodyExitSafeCache: IReadOnlyDictionary<bool * bool * FunctionId, bool>
      BodyNonBlockingCache: IReadOnlyDictionary<FunctionId, bool>
      BodyRoles: Map<FunctionId, ParameterRole list>
      BoundaryApplicationTemplates: Map<TypeId, TypeId>
      BorrowedLocals: HirBody -> HirBorrowedLocals
      Builtins: BuiltinTypes
      CallExecutions: Map<FunctionId, ExecutionKind>
      CallRuntimeHostEntries: Map<FunctionId, bool>
      CallSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
      CallUnsafeObligations: Map<FunctionId, bool>
      CallableTypesById: Map<TypeId, CallableContract>
      CallableTypesByShape: HirCallableIdentities
      Cases: Map<CaseId, TypeId * HirCaseDefinition>
      InfallibleBodyCache: IReadOnlyDictionary<FunctionId, bool>
      ConcurrencyPrimitiveRows: Map<FunctionId, ConcurrencyPrimitive>
      Constructors: Map<TypeId, SemanticTypeConstructor>
      CrossingState: CrossingState<TypeId>
      DeclaredTypeDefinitions: Map<TypeId, HirTypeDefinition>
      EffectBodySafeCache: IReadOnlyDictionary<bool * FunctionId, bool>
      ErasedByType: Map<TypeId, HirErasedInterface>
      ExactCleanupOwners: Set<TypeId>
      Fields: Map<FieldId, TypeId * TypeId>
      FixedArrays: Map<TypeId, HirFixedArray>
      FixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>
      FunctionApplicationsById: Map<FunctionId, HirFunctionApplication>
      GenericParameterTypes: Set<TypeId>
      ImportedBodyIds: Set<FunctionId>
      ImportedFunctionsById: Map<FunctionId, HirImportedFunction>
      ImportedGenericBodyIds: Set<FunctionId>
      InterfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>
      LocalGenericBodyIds: Set<FunctionId>
      OpaqueByType: Map<TypeId, HirOpaqueInterface>
      OpaqueAccessRows: Map<FunctionId, HirOpaqueAccess>
      OpaqueOwnerRows: Map<FunctionId, TypeId>
      OpaqueOwnedTypes: Set<TypeId>
      SealedTypes: Set<TypeId>
      SealedOwnedTypes: Set<TypeId>
      PrimitiveRows: Map<FunctionId, CompilerPrimitive>
      Program: HirProgram
      Templates: Map<TypeId, HirTypeTemplate>
      TupleTypesById: Map<TypeId, TypeId list>
      TupleTypesByShape: Map<TypeId list, TypeId>
      TypeDefinitions: Map<TypeId, HirTypeDefinition>
      UserTypes: Set<TypeId>
      ViewTypes: Set<TypeId> }

// T1.9: the body-level bindings of the HIR expression verifier (HirExpressionVerification
// expressionBodyFactsWithFacts), derived once per body.
type internal HirExpressionBodyFacts =
    { ImportedBody: bool
      LocalGenericBody: bool
      OpaqueReceiverMode: TypeId -> OpaqueReceiverMode
      OpaqueAccessAllowed: TypeId -> bool
      ImportedOpaqueOperationAllowed: TypeId -> FieldId -> OpaqueReceiverMode -> BoundaryAccessKind -> bool
      OpaqueFieldAccessAllowed: TypeId -> FieldId -> OpaqueReceiverMode -> BoundaryAccessKind -> bool
      SealedExternal: TypeId -> bool
      TagOnly: TypeId -> bool
      FlagsType: TypeId -> bool
      BodyExitSafe: bool -> bool -> Set<FunctionId> -> FunctionId -> bool
      BodyNonBlocking: Set<FunctionId> -> FunctionId -> bool
      CapturedFailure: HirExpression -> TypeId option
      InfallibleBody: Set<FunctionId> -> FunctionId -> bool
      DispositionCopy: TypeId -> bool
      ObligationClassTakeCapture: HirExpression -> bool
      DrainBodySafe: Set<FunctionId> -> FunctionId -> bool
      EffectBodySafe: bool -> Set<FunctionId> -> FunctionId -> bool
      FunctionEffectFacts: FunctionId -> EffectFacts
      HasConcurrencySignature:
          FunctionId -> ConcurrencyPrimitive -> PassingMode list -> TypeId list -> TypeId -> TypeId option -> bool
      IsAllocatorImplementation: Set<TypeId> -> TypeId -> bool
      IsBox: TypeId -> bool
      BoxJoinAdmitted: HirExpression -> HirExpression list -> bool
      SelectExactConformance: TypeId -> InterfaceId -> TypeId list -> (HirConformance * Map<TypeId, TypeId>) option
      ValidDischargeTarget: TypeId -> InterfaceId -> TypeId -> FunctionId -> bool
      Sendable: Set<TypeId> -> TypeId -> bool
      SubstituteType: Map<TypeId, TypeId> -> TypeId -> TypeId
      ValidConversion: TypeId -> TypeId -> HirFailureConversion -> bool
      ValidOptionApplication: TypeId -> TypeId -> bool
      ValidResultApplication: TypeId -> bool
      ValidSourceConversion: TypeId -> HirFailureConversion -> bool
      ValidType: TypeId -> bool
      ValidUnsafeCall: bool -> HirUnsafeCallTarget -> HirExpression -> bool
      ValidUnsafeEvidence: HirExpression -> UnsafeReconstructionEvidence -> bool
      DeclaredFailureMatches: TypeId option -> TypeId option -> bool
      VerifyPattern: TypeId -> Map<LocalId, TypeId * bool> -> HirPattern -> Result<Map<LocalId, TypeId * bool>, string>
      SingleFieldOwner: HirExpression -> bool
      TakeProjectionAllowed: HirExpression -> Result<unit, string>
      CallableSlotAdmits: TypeId -> TypeId -> bool
      CallableTypeSatisfies: TypeId -> TypeId -> bool
      ClosedThunkFields: (FieldId * HirExpression) list -> bool }

// One body's expression verification scope: the program context, the body, the loop depth
// of the enclosing statement sequence and the body's derived facts.
type internal HirExpressionScope =
    { BodyContext: HirBodyVerificationContext
      VerifyingBody: HirBody option
      LoopDepth: int
      BodyFacts: HirExpressionBodyFacts }

module internal HirExpressionVerification =
    open HirFacts

    // Reading a MustDrop local while acquiring a fresh value does not reuse its owner.
    // Aggregate components and selected arm results compose this same acquisition rule;
    // raw local aliases still fail it. Match subjects and guards do not supply the
    // result owner. Transfer/disarm and argument validity are checked
    // independently by the ownership verifier, not certified by this shape check.
    let rec private freshUseInitializer isCopy containsLocal (value: HirExpression) =
        let fresh (value: HirExpression) =
            isCopy value.Type
            || not (containsLocal value)
            || freshUseInitializer isCopy containsLocal value

        match value.Kind with
        | HirUnary(HirListIntoIter, { Kind = HirTransfer(true, _, _) })
        | HirUnary(HirSmallListIntoIter, { Kind = HirTransfer(true, _, _) })
        | HirUnary(HirBoxIntoInner, { Kind = HirTransfer(true, _, _) })
        | HirUnary(HirOwnedArrayFromList, { Kind = HirPass(_, Take, _, _, _) })
        | HirUnary(HirSharedRetain, _)
        | HirUnary(HirSharedDowngrade, _)
        | HirUnary(HirWeakUpgrade, _)
        | HirCall _
        | HirCallableCall _
        | HirInterfaceCall _
        | HirBoxCreate _
        | HirAwait _
        // A Result re-entry consumes its Result container and yields its Ok payload.
        | HirTryResult _
        | HirBinary({ Kind = HirTransfer(true, _, _) }, HirFixedArrayIntoIter, _) -> true
        | HirProduct(_, fields) -> fields |> List.forall (snd >> fresh)
        | HirTransfer(false, None, value) -> freshUseInitializer isCopy containsLocal value
        | HirSumCase(_, _, values)
        | HirFixedArray values -> values |> List.forall fresh
        | HirFixedArrayRepeat(value, _) -> fresh value
        | HirMatch(_, _, arms, _) -> arms |> List.forall (fun arm -> fresh arm.Value)
        | HirCatch(created, _, handler, _) ->
            freshUseInitializer isCopy containsLocal created
            && (expressionStops handler || fresh handler)
        // A value block yields its tail.
        | HirBlockValue(_, tail) -> fresh tail
        | _ -> false

    // A fresh product's projected write token is consumed by exact-cover
    // materialization in MIR. This proves the source owner independently of
    // the binder; ordinary expression ownership still checks every operand.
    let freshProjection isCopy isWriteToken isMustDrop (value: HirExpression) =
        let rec owner (expression: HirExpression) selected =
            match expression.Kind with
            | HirField(receiver, _) -> owner receiver true
            | _ ->
                selected
                && not (isMustDrop expression.Type)
                && freshUseInitializer isCopy (fun _ -> true) expression

        isWriteToken value.Type && owner value false

    let rec patternHasTake (pattern: HirPattern) =
        match pattern with
        | HirBinding(_, true, _) -> true
        | HirCasePattern(_, _, payload) -> payload |> List.exists patternHasTake
        | HirProductPattern(_, fields) -> fields |> List.exists (snd >> patternHasTake)
        | HirAlternativePattern members -> List.exists patternHasTake members
        | _ -> false

    let private patternExtractsPayloadTake pattern =
        match pattern with
        | HirCasePattern _
        | HirProductPattern _
        | HirAlternativePattern _ -> patternHasTake pattern
        | _ -> false

    let importedBodyWithFacts (context: HirBodyVerificationContext) (verifyingBody: HirBody option) =
        verifyingBody
        |> Option.exists (fun body -> context.ImportedBodyIds.Contains body.FunctionId)

    let localGenericBodyWithFacts (context: HirBodyVerificationContext) (verifyingBody: HirBody option) =
        verifyingBody
        |> Option.exists (fun body -> context.LocalGenericBodyIds.Contains body.FunctionId)

    let importedGenericBodyWithFacts (context: HirBodyVerificationContext) (verifyingBody: HirBody option) =
        verifyingBody
        |> Option.exists (fun body -> context.ImportedGenericBodyIds.Contains body.FunctionId)

    let sealedOwnedWithFacts context importedBody localGenericBody _importedGenericBody typeId =
        context.SealedOwnedTypes.Contains typeId
        || ((importedBody || localGenericBody)
            && (Map.tryFind typeId context.Applications
                |> Option.exists (fun application ->
                    context.SealedOwnedTypes.Contains application.TemplateTypeId
                    || (Map.tryFind application.TemplateTypeId context.Templates
                        |> Option.exists (fun template ->
                            template.Definition.Sealed && template.Definition.ModuleOwned)))))
        || ((importedBody || localGenericBody)
            && (Map.tryFind typeId context.TypeDefinitions
                |> Option.exists (fun definition -> definition.Sealed && definition.ModuleOwned)))

    let rec verifyPatternWithFacts context importedBody importedGenericBody subjectType locals pattern =
        let builtins = context.Builtins
        let cases = context.Cases
        let typeDefinitions = context.TypeDefinitions
        let verifyPattern = verifyPatternWithFacts context importedBody importedGenericBody

        let patternSubjectType, lendField =
            match Map.tryFind subjectType typeDefinitions |> Option.map _.Kind with
            | Some(HirView payload) ->
                payload,
                fun fieldType ->
                    typeDefinitions
                    |> Map.tryPick (fun typeId definition ->
                        if definition.Kind = HirView fieldType then
                            Some typeId
                        else
                            None)
                    |> Option.defaultValue fieldType
            | Some(HirMutView payload) ->
                payload,
                fun fieldType ->
                    typeDefinitions
                    |> Map.tryPick (fun typeId definition ->
                        if definition.Kind = HirMutView fieldType then
                            Some typeId
                        else
                            None)
                    |> Option.defaultValue fieldType
            | _ -> subjectType, id

        let sealedExternal =
            context.SealedTypes.Contains patternSubjectType
            && not (sealedOwnedWithFacts context importedBody false importedGenericBody patternSubjectType)

        if sealedExternal && patternExtractsPayloadTake pattern then
            Error "HIR190 sealed pattern extraction is module-owned"
        else
            match pattern with
            | HirWildcard -> Ok locals
            | HirAlternativePattern(first :: second :: rest) ->
                let rec modes =
                    function
                    | HirBinding(local, take, _) -> [ local, take ]
                    | HirCasePattern(_, _, children) -> List.collect modes children
                    | HirProductPattern(_, fields) -> List.collect (snd >> modes) fields
                    | HirAlternativePattern(first :: _) -> modes first
                    | _ -> []

                verifyPattern subjectType locals first
                |> Result.bind (fun expected ->
                    let expectedModes = modes first |> List.sort

                    (Ok expected, second :: rest)
                    ||> List.fold (fun result member' ->
                        result
                        |> Result.bind (fun _ ->
                            verifyPattern subjectType locals member'
                            |> Result.bind (fun actual ->
                                if actual = expected && (modes member' |> List.sort) = expectedModes then
                                    Ok expected
                                else
                                    Error
                                        "HIR014 alternative patterns disagree on binding identity, type or take mode"))))
            | HirBinding(local, _, _) when not (Map.containsKey local locals) ->
                Ok(Map.add local (subjectType, false) locals)
            | HirScalarPattern(typeId, lower, upper) when
                typeId = subjectType && ScalarPattern.admits builtins typeId lower upper
                ->
                Ok locals
            | HirBooleanPattern _ when subjectType = builtins.Bool -> Ok locals
            | HirCasePattern(typeId, caseId, payload) when typeId = patternSubjectType ->
                match Map.tryFind caseId cases with
                | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                    List.zip case.Fields payload
                    |> List.fold
                        (fun state (field, pattern) ->
                            state
                            |> Result.bind (fun locals -> verifyPattern (lendField field.Type) locals pattern))
                        (Ok locals)
                | _ -> Error "HIR013 invalid case pattern"
            | HirProductPattern(typeId, values) when typeId = patternSubjectType ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct
                     || definition.Kind = HirViewStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | HirOpaque _ -> context.OpaqueOwnedTypes.Contains typeId
                         | _ -> false))
                    && definition.Fields.Length = values.Length
                    ->
                    List.zip definition.Fields values
                    |> List.fold
                        (fun state (field, (fieldId, pattern)) ->
                            if field.FieldId <> fieldId then
                                Error "HIR021 invalid product pattern field"
                            else
                                state
                                |> Result.bind (fun locals -> verifyPattern (lendField field.Type) locals pattern))
                        (Ok locals)
                | _ -> Error "HIR021 invalid product pattern"
            | _ -> Error "HIR014 invalid pattern"


    // A matching signature is not authority to convert a failure. Reconstruct the
    // selected nominal edge, including its ordinary application recipe, then use
    // independently solved body summaries (or admitted imported contracts).
    let private selectedConversionWithFacts (context: HirBodyVerificationContext) source target functionId =
        let normalize =
            HirTypes.substituteWithFacts (
                context.ActiveAssociatedSubstitutions,
                context.Applications,
                context.ApplicationsByKey,
                context.AssociatedSlots,
                context.CallableTypesById,
                context.CallableTypesByShape,
                context.Constructors,
                context.DeclaredTypeDefinitions,
                context.FixedArrays,
                context.FixedArraysByKey,
                context.Program,
                context.TupleTypesById,
                context.TupleTypesByShape
            )

        let selected =
            Map.tryFind FromProtocol context.Program.AuthenticatedProtocols
            |> Option.bind (fun interfaceId ->
                HirTypes.selectExactConformanceWithFacts
                    (context.Applications,
                     context.Constructors,
                     context.FixedArrays,
                     context.Program,
                     context.TypeDefinitions)
                    target
                    interfaceId
                    [ source ])
            |> Option.bind (fun (conformance, substitution) ->
                match conformance.MethodBindings with
                | [ { Target = selected } ] ->
                    let template, arguments =
                        match Map.tryFind selected context.FunctionApplicationsById with
                        | Some application ->
                            application.TemplateFunctionId, application.Arguments |> List.map (normalize substitution)
                        | None ->
                            selected,
                            conformance.Parameters
                            |> List.map (fun parameter -> normalize substitution parameter.TypeId)

                    if arguments.IsEmpty then
                        Some(selected = functionId)
                    else
                        Map.tryFind functionId context.FunctionApplicationsById
                        |> Option.map (fun application ->
                            application.TemplateFunctionId = template && application.Arguments = arguments)
                | _ -> None)
            |> Option.defaultValue false

        let effectsSafe =
            match context.EffectBodySafeCache.TryGetValue((true, functionId)) with
            | true, safe -> safe
            | _ ->
                Map.tryFind functionId context.ImportedFunctionsById
                |> Option.exists (fun imported -> imported.Pure && imported.NoAlloc)

        let exitsSafe =
            match context.BodyExitSafeCache.TryGetValue((true, true, functionId)) with
            | true, safe -> safe
            | _ ->
                Map.tryFind functionId context.ImportedFunctionsById
                |> Option.exists (fun imported -> not imported.MayPanic && not imported.MayTrap)

        selected
        && effectsSafe
        && exitsSafe
        && Map.tryFind functionId context.CallExecutions = Some Direct
        && Map.tryFind functionId context.CallUnsafeObligations = Some false

    let private conversionConstraints (context: HirBodyVerificationContext) (verifyingFunctionId: FunctionId option) =
        verifyingFunctionId
        |> Option.bind (fun functionId -> Map.tryFind functionId context.ApplicationTemplates)
        |> Option.map (fun template -> template.Constraints)
        |> Option.defaultValue []

    let private isNeverType (context: HirBodyVerificationContext) typeId =
        HirTypes.isNeverWithFacts (context.Program, context.TypeDefinitions) typeId

    // Generic Error: From[S] has no stored conformance. The From.From slot plus
    // the enclosing template constraint is the admitted witness.
    let private validConstrainedFromConversion
        (context: HirBodyVerificationContext)
        verifyingFunctionId
        source
        target
        functionId
        =
        match
            Map.tryFind functionId context.InterfaceMethods,
            Map.tryFind FromProtocol context.Program.AuthenticatedProtocols
        with
        | Some(interfaceId, interface', method'), Some fromId when
            interfaceId = fromId
            && interface'.FailureConversion
            && not method'.HasReceiver
            && method'.ParameterModes = [ Take ]
            && method'.FailureType.IsNone
            && method'.Pure
            && method'.NoAlloc
            && method'.Execution = Direct
            && interface'.Parameters.Length = 1
            ->
            let substitution =
                Map.ofList [ interface'.Parameters.Head.TypeId, source; interface'.SelfTypeId, target ]

            let substitute typeId =
                Map.tryFind typeId substitution |> Option.defaultValue typeId

            let parameterTypes = method'.ParameterTypes |> List.map substitute
            let resultType = substitute method'.ResultType

            let proved =
                conversionConstraints context verifyingFunctionId
                |> List.exists (fun constraint' ->
                    constraint'.Subject = target
                    && constraint'.InterfaceId = fromId
                    && constraint'.Arguments = [ source ])

            parameterTypes = [ source ] && resultType = target && proved
        | _ -> false

    // An interface default body binds each associated slot as its own
    // template parameter and publishes a whole parameter/result/failure type
    // that is Self's projection as that slot. Binding reads a sibling member
    // call on the interface's own Self and parameters through that
    // representation (DeclarationCompletion.resolveInterfaceMethod), so the
    // verifier recomputes the call contract the same way. Nested projections
    // keep the interned application, exactly as the default header does.
    let internal ownDefaultContractType
        (context: HirBodyVerificationContext)
        (interface': HirInterface)
        subject
        interfaceArguments
        =
        let own = interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
        let slots = interface'.AssociatedTypes |> List.map fst |> Set.ofList

        fun typeId ->
            if subject :: interfaceArguments <> own then
                typeId
            else
                match Map.tryFind typeId context.Applications with
                | Some application when application.Arguments = own && slots.Contains application.TemplateTypeId ->
                    application.TemplateTypeId
                | _ -> typeId

    let rec validConversionWithFacts
        (context: HirBodyVerificationContext)
        verifyingFunctionId
        source
        target
        conversion
        =

        match conversion with
        | HirFailureIdentity -> source = target || isNeverType context source
        | HirFailureFrom functionId ->
            validConstrainedFromConversion context verifyingFunctionId source target functionId
            || (Map.tryFind functionId context.CallSignatures = Some([ Take ], [ source ], target, None)
                && selectedConversionWithFacts context source target functionId)
        | HirFailureSetConversion(declaredSource, declaredTarget, members) ->
            let setMembers typeId =
                Map.tryFind typeId context.TypeDefinitions
                |> Option.bind (fun definition ->
                    match definition.Kind with
                    | HirFailureSet members -> Some members
                    | _ -> None)

            declaredSource = source
            && declaredTarget = target
            && (members |> List.map fst) = (setMembers source |> Option.defaultValue [ source ])
            && (match setMembers target with
                | Some targetMembers ->
                    members
                    |> List.forall (fun (member', conversion) ->
                        conversion.IsNone && List.contains member' targetMembers)
                | None ->
                    (setMembers source).IsSome
                    && (members
                        |> List.forall (fun (member', conversion) ->
                            validConversionWithFacts
                                context
                                verifyingFunctionId
                                member'
                                target
                                (conversion
                                 |> Option.map HirFailureFrom
                                 |> Option.defaultValue HirFailureIdentity))))


    let validSourceConversionWithFacts (context: HirBodyVerificationContext) verifyingFunctionId source conversion =
        let callSignatures = context.CallSignatures

        match conversion with
        | HirFailureIdentity -> true
        | HirFailureSetConversion(declaredSource, target, _) ->
            declaredSource = source
            && validConversionWithFacts context verifyingFunctionId source target conversion
        | HirFailureFrom functionId ->
            match Map.tryFind functionId callSignatures with
            | Some([ Take ], [ parameter ], target, None) ->
                parameter = source
                && selectedConversionWithFacts context source target functionId
            | _ ->
                match
                    Map.tryFind functionId context.InterfaceMethods,
                    Map.tryFind FromProtocol context.Program.AuthenticatedProtocols
                with
                | Some(interfaceId, interface', method'), Some fromId when
                    interfaceId = fromId
                    && interface'.FailureConversion
                    && not method'.HasReceiver
                    && method'.ParameterModes = [ Take ]
                    && method'.FailureType.IsNone
                    && method'.Pure
                    && method'.NoAlloc
                    && method'.Execution = Direct
                    && interface'.Parameters.Length = 1
                    && method'.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                    ->
                    conversionConstraints context verifyingFunctionId
                    |> List.exists (fun constraint' ->
                        constraint'.InterfaceId = fromId && constraint'.Arguments = [ source ])
                | _ -> false


    let rec capturedFailuresWithFacts (context: HirBodyVerificationContext) (expression: HirExpression) =
        let builtins = context.Builtins
        let capturedFailures = capturedFailuresWithFacts (context)
        let many values = values |> List.collect capturedFailures

        match expression.Kind with
        | HirBlockValue(statements, tail) -> many (List.collect HirExpression.statementRoots statements @ [ tail ])
        | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
        | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments, _) -> failureType :: many arguments
        | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
            failureType :: many (callable :: arguments)
        | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
        | HirListReserve(receiver, additional, HirCapture) -> builtins.AllocError :: many [ receiver; additional ]
        | HirListAdd(_, receiver, value, rejectedType, _, _, HirCapture) -> rejectedType :: many [ receiver; value ]
        | HirSmallListSet(receiver, index, value, rejectedType, _, _, HirCapture) ->
            rejectedType :: many [ receiver; index; value ]
        | HirMutableSpanGetDisjointMutChecked(left, right, errorType, _, _, HirCapture) ->
            errorType :: many [ left; right ]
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
        | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) -> many [ left; right ]
        | HirTransfer(_, _, operand)
        | HirOpaquePack(_, operand)
        | HirErasedPack(_, _, operand)
        | HirPass(_, _, _, _, operand)
        | HirUnary(_, operand)
        | HirField(operand, _)
        | HirIs(operand, _, _, _, _)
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


    let capturedFailureWithFacts (context: HirBodyVerificationContext) expression =
        let capturedFailures = capturedFailuresWithFacts (context)

        match capturedFailures expression with
        | [] -> None
        | members ->
            SemanticTypeCatalog.tryNormalizedFailureType
                context.ActiveAssociatedSubstitutions.Catalog
                (Map.tryFind NeverType context.Program.AuthenticatedTypes)
                members


    let crossingFactTableWithFacts (context: HirBodyVerificationContext) root =
        let builtins = context.Builtins
        let crossingState = context.CrossingState
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        match

            Concurrency.queryCrossingFacts
                crossingState
                (fun typeId ->
                    IntegerConversion.isPrimitiveScalar builtins typeId
                    || FloatOperation.isFloat builtins typeId
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                ((fun typeId ->
                    match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
                    | Some array, _ -> Some(CrossingPayload(false, false, array.ElementTypeId))
                    | None, Some definition ->
                        let noSend, noSuspend = definition.NoSendRoot, definition.NoSuspendRoot
                        let fields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                        match definition.Kind with
                        | HirBox payload
                        | HirList payload
                        | HirOwnedArray payload
                        | HirShared payload
                        | HirWeak payload
                        | HirAtomic payload
                        | HirSmallList(payload, _, _) -> Some(CrossingPayload(noSend, noSuspend, payload))
                        | HirStruct
                        | HirTuple _
                        | HirEnum
                        | HirFlagsEnum
                        | HirUnion
                        | HirFailureSet _
                        | HirOpaque _ when not fields.IsEmpty ->
                            Some(CrossingAggregate(noSend, noSuspend, fields |> List.map _.Type))
                        | HirOpaque representation -> Some(CrossingPayload(noSend, noSuspend, representation))
                        | _ -> Some(CrossingNone(noSend, noSuspend))
                    | _ -> None)
                 >> Ok)
                root
        with
        | Ok facts -> facts
        | Error() -> invalidOp "infallible crossing shape resolver returned a failure"


    let sendableWithFacts (context: HirBodyVerificationContext) _ typeId =
        let crossingFactTable = crossingFactTableWithFacts (context)
        crossingFactTable typeId |> Set.contains SendRequired


    let validUnsafeEvidenceWithFacts
        (verifyingBody: HirBody option)
        (expression: HirExpression)
        (evidence: UnsafeReconstructionEvidence)
        =
        verifyingBody
        |> Option.exists (fun body ->
            let expectedProofClasses =
                if body.UnsafeCallerObligation then
                    Set.ofList [ ProvenanceProof; AlignmentProof; ExtentProof; InitializationProof ]
                else
                    Set.empty

            UnsafeSiteId.matches body.ModuleName body.Name RawViewReconstruction expression.Origin evidence.Site
            && not (System.String.IsNullOrWhiteSpace evidence.Reason)
            && evidence.AssertedProofClasses = expectedProofClasses)


    let validUnsafeCallWithFacts
        (usedUnsafeCalls: HashSet<HirUnsafeCallSite>, verifyingBody: HirBody option)
        required
        target
        (expression: HirExpression)
        =
        let matches =
            verifyingBody
            |> Option.map (fun body ->
                body.UnsafeCalls
                |> List.filter (fun site -> site.Target = target && site.Origin = expression.Origin))
            |> Option.defaultValue []

        if required then
            match matches with
            | [ site ] when not (System.String.IsNullOrWhiteSpace site.Reason) ->
                usedUnsafeCalls.Add site |> ignore
                true
            | _ -> false
        else
            matches.IsEmpty

    let private projectedFieldSlotWithFacts (context: HirBodyVerificationContext) receiverType field =
        let owner =
            Map.tryFind receiverType context.TypeDefinitions
            |> Option.bind (fun definition ->
                match definition.Kind with
                | HirStruct
                | HirViewStruct
                | HirTuple _
                | HirOpaque _ -> Some receiverType
                | HirView payload
                | HirMutView payload -> Some payload
                | _ -> None)

        owner
        |> Option.bind (fun owner ->
            Map.tryFind field context.Fields
            |> Option.bind (fun (fieldOwner, fieldType) -> if fieldOwner = owner then Some(owner, fieldType) else None))


    let rec expressionRoot (expression: HirExpression) =
        let expressionRoot = expressionRoot

        match expression.Kind with
        | HirLocal local -> Some local
        | HirField(receiver, _) -> expressionRoot receiver
        | _ -> None


    let rec retiresLocalWithFacts (context: HirBodyVerificationContext) local (expression: HirExpression) =
        let builtins = context.Builtins
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions

        // Copy under the body's proven bounds (GC4): the binder's and HIR ownership's one fact.
        let dispositionCopy typeId =
            HirTypes.dispositionCopyUnderWithFacts
                (builtins, fixedArrays, typeDefinitions, context.CopyBoundTypes)
                typeId

        let expressionRoot = expressionRoot
        let retiresLocal = retiresLocalWithFacts (context)

        let any values =
            values |> List.exists (retiresLocal local)

        match expression.Kind with
        | HirTransfer(true, _, operand)
        | HirPass(_, Take, true, _, operand) -> expressionRoot operand = Some local
        | HirCall(_, _, _, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _)
        | HirSumCase(_, _, values) -> any values
        | HirTransfer(_, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirPass(_, _, _, _, value)
        | HirUnary(_, value)
        | HirField(value, _)
        | HirIs(value, _, _, _, _) -> retiresLocal local value
        | HirBinary(left, _, right) -> retiresLocal local left || retiresLocal local right
        | HirProduct(_, fields) -> fields |> List.exists (snd >> retiresLocal local)
        | HirFixedArray values -> any values
        | HirFixedArrayRepeat(value, _) -> retiresLocal local value
        | HirMatch(subject, _, arms, _) ->
            retiresLocal local subject
            || (arms
                |> List.exists (fun arm ->
                    arm.Condition |> Option.exists (retiresLocal local)
                    || retiresLocal local arm.Value))
        | HirFail(_, value, _, _)
        | HirAttempt(value, _, _, _, _) -> retiresLocal local value
        | HirTryResult(value, _, _, _, _, _, _, _) ->
            retiresLocal local value
            || (not (dispositionCopy value.Type) && expressionRoot value = Some local)
        | HirCatch(value, _, handler, _) -> retiresLocal local value || retiresLocal local handler
        | HirBlockValue(statements, tail) ->
            (statements |> List.collect HirExpression.statementRoots |> any)
            || retiresLocal local tail
        | _ -> false


    // The cleanup-action predicate (HirCallContracts.cleanupActionSafe) over this body's facts:
    // a defer action or `@cleanup` body is infallible, noalloc, no_panic and no_trap.
    let cleanupActionSafeWithFacts (context: HirBodyVerificationContext) functionId =
        let infallible =
            HirCallContracts.infallibleBodyWithFacts (
                context.ActiveAssociatedSubstitutions,
                context.ApplicationTemplates,
                context.Applications,
                context.ApplicationsByKey,
                context.AssociatedSlots,
                context.BodiesById,
                context.Builtins,
                context.CallableTypesById,
                context.CallableTypesByShape,
                context.InfallibleBodyCache,
                context.Constructors,
                context.DeclaredTypeDefinitions,
                context.Fields,
                context.FixedArrays,
                context.FixedArraysByKey,
                context.FunctionApplicationsById,
                context.ImportedFunctionsById,
                context.Program,
                context.TupleTypesById,
                context.TupleTypesByShape,
                context.TypeDefinitions
            )

        let effectSafe =
            HirCallContracts.effectBodySafeWithFacts (
                context.ActiveAssociatedSubstitutions,
                context.ApplicationTemplates,
                context.Applications,
                context.ApplicationsByKey,
                context.AssociatedSlots,
                context.BodiesById,
                context.Builtins,
                context.CallableTypesById,
                context.CallableTypesByShape,
                context.Constructors,
                context.DeclaredTypeDefinitions,
                context.EffectBodySafeCache,
                context.Fields,
                context.FixedArrays,
                context.FixedArraysByKey,
                context.FunctionApplicationsById,
                context.ImportedFunctionsById,
                context.InterfaceMethods,
                context.Program,
                context.TupleTypesById,
                context.TupleTypesByShape,
                context.TypeDefinitions
            )

        let exitSafe =
            HirCallContracts.bodyExitSafeWithFacts (
                context.ActiveAssociatedSubstitutions,
                context.ApplicationTemplates,
                context.Applications,
                context.ApplicationsByKey,
                context.AssociatedSlots,
                context.BodiesById,
                context.BodyExitSafeCache,
                context.Builtins,
                context.CallableTypesById,
                context.CallableTypesByShape,
                context.Constructors,
                context.DeclaredTypeDefinitions,
                context.Fields,
                context.FixedArrays,
                context.FixedArraysByKey,
                context.FunctionApplicationsById,
                context.ImportedFunctionsById,
                context.InterfaceMethods,
                context.Program,
                context.TupleTypesById,
                context.TupleTypesByShape,
                context.TypeDefinitions
            )

        HirCallContracts.cleanupActionSafe infallible effectSafe exitSafe functionId

    // T1.9: every binding of the expression verifier that depends only on the body (the
    // program context, the verifying body and its one set of used unsafe calls), derived once
    // per body instead of once per expression node. Bindings that read an expression's locals
    // (mutablePlace, verifyObserved, verifyPassed) or the loop depth stay per expression.
    let private expressionBodyFactsWithFacts
        (context: HirBodyVerificationContext, usedUnsafeCalls: HashSet<HirUnsafeCallSite>, verifyingBody: HirBody option) : HirExpressionBodyFacts =
        let associatedSlots = context.AssociatedSlots
        let activeAssociatedSubstitutions = context.ActiveAssociatedSubstitutions
        let allocatorConstrainedTypes = context.AllocatorConstrainedTypes
        let applicationTemplates = context.ApplicationTemplates
        let applications = context.Applications
        let applicationsByKey = context.ApplicationsByKey
        let bodiesById = context.BodiesById
        let bodyExitSafeCache = context.BodyExitSafeCache
        let bodyNonBlockingCache = context.BodyNonBlockingCache
        let boundaryApplicationTemplates = context.BoundaryApplicationTemplates
        let builtins = context.Builtins
        let callSignatures = context.CallSignatures
        let callableTypesById = context.CallableTypesById
        let callableTypesByShape = context.CallableTypesByShape
        let concurrencyPrimitiveRows = context.ConcurrencyPrimitiveRows
        let constructors = context.Constructors
        let declaredTypeDefinitions = context.DeclaredTypeDefinitions
        let effectBodySafeCache = context.EffectBodySafeCache
        let fields = context.Fields
        let fixedArrays = context.FixedArrays
        let fixedArraysByKey = context.FixedArraysByKey
        let functionApplicationsById = context.FunctionApplicationsById
        let importedFunctionsById = context.ImportedFunctionsById
        let interfaceMethods = context.InterfaceMethods
        let program = context.Program
        let templates = context.Templates
        let tupleTypesById = context.TupleTypesById
        let tupleTypesByShape = context.TupleTypesByShape
        let typeDefinitions = context.TypeDefinitions
        let userTypes = context.UserTypes

        let importedBody = importedBodyWithFacts context verifyingBody
        let localGenericBody = localGenericBodyWithFacts context verifyingBody
        let importedGenericBody = importedGenericBodyWithFacts context verifyingBody

        let opaqueAccess =
            verifyingBody
            |> Option.bind (fun body ->
                Map.tryFind body.FunctionId context.OpaqueAccessRows
                |> Option.orElseWith (fun () ->
                    Map.tryFind body.FunctionId functionApplicationsById
                    |> Option.bind (fun application ->
                        Map.tryFind application.TemplateFunctionId context.OpaqueAccessRows)))
            |> Option.defaultValue
                { Construction = Set.empty
                  Fields = Set.empty
                  Operations = Set.empty }

        let opaqueReceiverMode typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = HirView _ } -> OpaqueView
            | Some { Kind = HirMutView _ } -> OpaqueMutView
            | _ -> OpaqueDirect

        let opaqueAccessAllowed typeId =
            context.OpaqueOwnedTypes.Contains typeId
            || opaqueAccess.Construction.Contains typeId
            || (importedBody
                && (Map.tryFind typeId context.Applications
                    |> Option.exists (fun application -> opaqueAccess.Construction.Contains application.TemplateTypeId)))

        let importedOpaqueOperationAllowed owner field mode required =
            HirTypes.opaqueOperationAllowedWithFacts context.Applications opaqueAccess owner field mode required

        let opaqueFieldAccessAllowed owner field mode required =
            context.OpaqueOwnedTypes.Contains owner
            || (opaqueAccess.Fields.Contains(owner, field)
                && (not importedBody || importedOpaqueOperationAllowed owner field mode required))
            || (importedBody
                && (Map.tryFind owner context.Applications
                    |> Option.exists (fun application ->
                        opaqueAccess.Fields
                        |> Set.exists (fun (sourceOwner, sourceField) ->
                            sourceOwner = application.TemplateTypeId
                            && (sourceField = field
                                || application.FieldIds
                                   |> List.exists (fun (candidate, concrete) ->
                                       candidate = sourceField && concrete = field)))
                        && importedOpaqueOperationAllowed owner field mode required)))

        let sealedExternal typeId =
            context.SealedTypes.Contains typeId
            && not (sealedOwnedWithFacts context importedBody localGenericBody importedGenericBody typeId)
            && not (
                importedBody
                && (opaqueAccess.Construction.Contains typeId
                    || (Map.tryFind typeId context.Applications
                        |> Option.exists (fun application ->
                            opaqueAccess.Construction.Contains application.TemplateTypeId)))
            )

        let rec nominalDefinition visiting typeId =
            if Set.contains typeId visiting then
                None
            else
                let visiting = Set.add typeId visiting

                match Map.tryFind typeId typeDefinitions with
                | Some definition -> Some definition
                | None ->
                    match Map.tryFind typeId declaredTypeDefinitions with
                    | Some definition -> Some definition
                    | None ->
                        match Map.tryFind typeId templates with
                        | Some template -> Some template.Definition
                        | None ->
                            match Map.tryFind typeId applications with
                            | Some application -> nominalDefinition visiting application.TemplateTypeId
                            | None ->
                                match Map.tryFind typeId boundaryApplicationTemplates with
                                | Some templateId -> nominalDefinition visiting templateId
                                | None -> None

        let tagOnly typeId =
            match nominalDefinition Set.empty typeId with
            | Some definition ->
                match definition.Kind with
                | HirEnum
                | HirFlagsEnum -> definition.Cases |> List.forall (fun case -> case.Fields.IsEmpty)
                | _ -> false
            | None -> false

        let flagsType typeId =
            match nominalDefinition Set.empty typeId with
            | Some definition -> definition.Kind = HirFlagsEnum && definition.FiniteScalar.IsSome
            | None -> false

        let bodyExitSafe =
            HirCallContracts.bodyExitSafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                bodyExitSafeCache,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let bodyNonBlocking =
            HirCallContracts.bodyNonBlockingWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                bodyNonBlockingCache,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let capturedFailure = capturedFailureWithFacts (context)

        let infallibleBody =
            HirCallContracts.infallibleBodyWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                context.InfallibleBodyCache,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        // Copy under the body's proven bounds (GC4): the binder's and HIR ownership's one fact.
        let dispositionCopy typeId =
            HirTypes.dispositionCopyUnderWithFacts
                (builtins, fixedArrays, typeDefinitions, context.CopyBoundTypes)
                typeId

        // The HIR twin of SEM418 (CE4, CE8): a Take capture whose type carries a cleanup
        // obligation (a MustDrop root, an obligation carrier, a `must_drop` callable) needs a
        // `must_drop` callable type. A type parameter counts at its instantiation, as in the
        // binder, so this never rejects what binding admitted.
        let obligationClassTakeCapture (capture: HirExpression) =
            match capture.Kind with
            | HirPass(_, Take, _, _, _) ->
                HirTypes.isMustDropWithFacts (builtins, fixedArrays, typeDefinitions) capture.Type
            | _ -> false

        let drainBodySafe =
            HirCallContracts.drainBodySafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                bodyExitSafeCache,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let effectBodySafe =
            HirCallContracts.effectBodySafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                effectBodySafeCache,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let functionEffectFacts =
            HirCallContracts.functionEffectFactsWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let hasConcurrencySignature =
            HirCallContracts.hasConcurrencySignatureWithFacts (callSignatures, concurrencyPrimitiveRows)

        let isAllocatorImplementation =
            HirTypes.isAllocatorImplementationWithFacts (
                allocatorConstrainedTypes,
                boundaryApplicationTemplates,
                builtins,
                typeDefinitions
            )

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)

        // A Box-valued match or catch keeps one owner only when every other arm
        // stops: the binder admits exactly that shape (SEM152), for example
        // `List[T].Create(n) catch { _ => panic, }`.
        let boxJoinAdmitted (expression: HirExpression) (others: HirExpression list) =
            not (isBox expression.Type)
            || others |> List.forall (HirFacts.expressionStopsWithFacts (isNeverType context))

        let selectExactConformance =
            HirTypes.selectExactConformanceWithFacts (applications, constructors, fixedArrays, program, typeDefinitions)

        let validDischargeMethod interfaceId (interface': HirInterface) (method': HirInterfaceMethod) =
            interface'.InterfaceId = interfaceId
            && interface'.Parameters.Length = 1
            && method'.Parameters.IsEmpty
            && not method'.HasReceiver
            && method'.ParameterRoles = [ Ordinary ]
            && method'.ParameterModes = [ Take ]
            && method'.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
            && method'.ResultType = builtins.Unit
            && method'.FailureType.IsNone
            && method'.NoAlloc
            && method'.NoPanic
            && method'.NoTrap
            && method'.Execution = Direct

        let validDischargeTarget subject interfaceId payload target =
            let direct =
                Map.tryFind target interfaceMethods
                |> Option.exists (fun (owner, interface', method') ->
                    owner = interfaceId && validDischargeMethod interfaceId interface' method')

            let conformance =
                selectExactConformance subject interfaceId [ payload ]
                |> Option.bind (fun (conformance, _) ->
                    conformance.MethodBindings
                    |> List.tryFind (fun binding -> binding.Target = target)
                    |> Option.bind (fun binding ->
                        program.Interfaces
                        |> List.tryFind (fun interface' -> interface'.InterfaceId = interfaceId)
                        |> Option.bind (fun interface' ->
                            interface'.Methods
                            |> List.tryFind (fun method' -> method'.FunctionId = binding.Slot)
                            |> Option.map (validDischargeMethod interfaceId interface'))))

            direct || conformance |> Option.defaultValue false

        let sendable = sendableWithFacts (context)

        let substitute =
            HirTypes.substituteWithFacts (
                activeAssociatedSubstitutions,
                applications,
                applicationsByKey,
                associatedSlots,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                program,
                tupleTypesById,
                tupleTypesByShape
            )

        let verifyingFunctionId = verifyingBody |> Option.map _.FunctionId
        let validConversion = validConversionWithFacts (context) verifyingFunctionId

        let validOptionApplication =
            HirTypes.validOptionApplicationWithFacts (applications, program, typeDefinitions)


        let validResultApplication =
            HirTypes.validResultApplicationWithFacts (applications, program, templates)

        let validSourceConversion =
            validSourceConversionWithFacts (context) verifyingFunctionId

        let validType = HirTypes.validTypeWithFacts (builtins, userTypes)
        let validUnsafeCall = validUnsafeCallWithFacts (usedUnsafeCalls, verifyingBody)
        let validUnsafeEvidence = validUnsafeEvidenceWithFacts (verifyingBody)

        // `fails Never` is uninhabited. Binding stores no edge; the declared
        // signature may still name Never. Example: Iterator.Next after Error
        // merges to Never is an infallible call.
        let declaredFailureMatches (actual: TypeId option) (declared: TypeId option) =
            declared = actual
            || (actual.IsNone && declared |> Option.exists (isNeverType context))

        let verifyPattern = verifyPatternWithFacts context importedBody importedGenericBody

        let singleFieldOwner (candidate: HirExpression) =
            match candidate.Kind with
            | HirField({ Kind = HirLocal _; Type = owner }, field) ->
                Map.tryFind owner typeDefinitions
                |> Option.exists (fun definition ->
                    definition.Fields
                    |> List.tryFind (fun owned -> owned.FieldId = field)
                    |> Option.exists (fun _ ->
                        definition.Fields
                        |> List.filter (fun candidate -> candidate.FieldId <> field)
                        |> List.forall (fun candidate -> dispositionCopy candidate.Type)))
            | _ -> false

        let rec takeProjectionAllowed (candidate: HirExpression) =
            match candidate.Kind with
            | HirTransfer(_, _, nested) -> takeProjectionAllowed nested
            | HirField(receiver, field) ->
                let owner =
                    match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                    | Some(HirView payload)
                    | Some(HirMutView payload) -> payload
                    | _ -> receiver.Type

                match Map.tryFind owner typeDefinitions with
                | Some { Kind = HirOpaque _ } when
                    not (opaqueFieldAccessAllowed owner field (opaqueReceiverMode receiver.Type) AccessTake)
                    ->
                    Error "HIR018 invalid opaque field authority"
                | Some definition when
                    definition.Sealed
                    && sealedExternal owner
                    && not (
                        importedBody
                        && importedOpaqueOperationAllowed owner field (opaqueReceiverMode receiver.Type) AccessTake
                    )
                    ->
                    Error "HIR190 sealed payload extraction is module-owned"
                | _ -> takeProjectionAllowed receiver
            | _ -> Ok()

        let callableSlotAdmits requiredType actualType =
            match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
            | Some { Kind = HirCallable required }, Some { Kind = HirCallable actual } ->
                CallableContract.argumentAdmits
                    (Map.tryFind NeverType program.AuthenticatedTypes)
                    (HirTypeDefinition.borrowClassifier
                        builtins.StringView
                        context.TypeParameters
                        typeDefinitions
                        fixedArrays)
                    true
                    required
                    actual
            | _ -> true

        let borrowClassifier =
            HirTypeDefinition.borrowClassifier builtins.StringView context.TypeParameters typeDefinitions fixedArrays

        let callableTypeSatisfies requiredType actualType =
            match Map.tryFind requiredType typeDefinitions, Map.tryFind actualType typeDefinitions with
            | Some { Kind = HirCallable required }, Some { Kind = HirCallable actual } ->
                CallableContract.satisfies
                    (Map.tryFind NeverType program.AuthenticatedTypes)
                    (borrowClassifier)
                    required
                    actual
            | _ -> false

        let closedThunkFields (captures: (FieldId * HirExpression) list) =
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
                            definition.Kind = HirStruct
                            && definition.Cases.IsEmpty
                            && (definition.Fields |> List.map (fun field -> field.FieldId, field.Type)) = (captures
                                                                                                           |> List.map
                                                                                                               (fun
                                                                                                                   (field,
                                                                                                                    capture) ->
                                                                                                                   field,
                                                                                                                   capture.Type))))

        { ImportedBody = importedBody
          LocalGenericBody = localGenericBody
          OpaqueReceiverMode = opaqueReceiverMode
          OpaqueAccessAllowed = opaqueAccessAllowed
          ImportedOpaqueOperationAllowed = importedOpaqueOperationAllowed
          OpaqueFieldAccessAllowed = opaqueFieldAccessAllowed
          SealedExternal = sealedExternal
          TagOnly = tagOnly
          FlagsType = flagsType
          BodyExitSafe = bodyExitSafe
          BodyNonBlocking = bodyNonBlocking
          CapturedFailure = capturedFailure
          InfallibleBody = infallibleBody
          DispositionCopy = dispositionCopy
          ObligationClassTakeCapture = obligationClassTakeCapture
          DrainBodySafe = drainBodySafe
          EffectBodySafe = effectBodySafe
          FunctionEffectFacts = functionEffectFacts
          HasConcurrencySignature = hasConcurrencySignature
          IsAllocatorImplementation = isAllocatorImplementation
          IsBox = isBox
          BoxJoinAdmitted = boxJoinAdmitted
          SelectExactConformance = selectExactConformance
          ValidDischargeTarget = validDischargeTarget
          Sendable = sendable
          SubstituteType = substitute
          ValidConversion = validConversion
          ValidOptionApplication = validOptionApplication
          ValidResultApplication = validResultApplication
          ValidSourceConversion = validSourceConversion
          ValidType = validType
          ValidUnsafeCall = validUnsafeCall
          ValidUnsafeEvidence = validUnsafeEvidence
          DeclaredFailureMatches = declaredFailureMatches
          VerifyPattern = verifyPattern
          SingleFieldOwner = singleFieldOwner
          TakeProjectionAllowed = takeProjectionAllowed
          CallableSlotAdmits = callableSlotAdmits
          CallableTypeSatisfies = callableTypeSatisfies
          ClosedThunkFields = closedThunkFields }

    /// The expression verification scope of one body, built once per body. `usedUnsafeCalls`
    /// collects the unsafe call sites the body's expressions use.
    let expressionScope context usedUnsafeCalls verifyingBody : HirExpressionScope =
        { BodyContext = context
          VerifyingBody = verifyingBody
          LoopDepth = 0
          BodyFacts = expressionBodyFactsWithFacts (context, usedUnsafeCalls, verifyingBody) }

    let rec verifyExpressionWithFacts
        (expressionScope: HirExpressionScope)
        (locals: Map<LocalId, TypeId * bool>)
        (expression: HirExpression)
        =
        let context = expressionScope.BodyContext
        let verifyingBody = expressionScope.VerifyingBody
        let facts = expressionScope.BodyFacts
        let applications = context.Applications
        let applicationsByKey = context.ApplicationsByKey
        let bodyRoles = context.BodyRoles
        let builtins = context.Builtins
        let callExecutions = context.CallExecutions
        let callRuntimeHostEntries = context.CallRuntimeHostEntries
        let callSignatures = context.CallSignatures
        let callUnsafeObligations = context.CallUnsafeObligations
        let cases = context.Cases
        let concurrencyPrimitiveRows = context.ConcurrencyPrimitiveRows
        let erasedByType = context.ErasedByType
        let fields = context.Fields
        let fixedArrays = context.FixedArrays
        let functionApplicationsById = context.FunctionApplicationsById
        let interfaceMethods = context.InterfaceMethods
        let opaqueByType = context.OpaqueByType
        let primitiveRows = context.PrimitiveRows
        let program = context.Program
        let typeDefinitions = context.TypeDefinitions

        let importedBody = facts.ImportedBody
        let localGenericBody = facts.LocalGenericBody
        let opaqueReceiverMode = facts.OpaqueReceiverMode
        let opaqueAccessAllowed = facts.OpaqueAccessAllowed
        let importedOpaqueOperationAllowed = facts.ImportedOpaqueOperationAllowed
        let opaqueFieldAccessAllowed = facts.OpaqueFieldAccessAllowed
        let sealedExternal = facts.SealedExternal
        let tagOnly = facts.TagOnly
        let flagsType = facts.FlagsType
        let bodyExitSafe = facts.BodyExitSafe
        let bodyNonBlocking = facts.BodyNonBlocking
        let capturedFailure = facts.CapturedFailure
        let infallibleBody = facts.InfallibleBody
        let dispositionCopy = facts.DispositionCopy
        let obligationClassTakeCapture = facts.ObligationClassTakeCapture
        let drainBodySafe = facts.DrainBodySafe
        let effectBodySafe = facts.EffectBodySafe
        let functionEffectFacts = facts.FunctionEffectFacts
        let hasConcurrencySignature = facts.HasConcurrencySignature
        let isAllocatorImplementation = facts.IsAllocatorImplementation
        let isBox = facts.IsBox
        let boxJoinAdmitted = facts.BoxJoinAdmitted
        let selectExactConformance = facts.SelectExactConformance
        let validDischargeTarget = facts.ValidDischargeTarget
        let sendable = facts.Sendable
        let substitute = facts.SubstituteType
        let validConversion = facts.ValidConversion
        let validOptionApplication = facts.ValidOptionApplication
        let validResultApplication = facts.ValidResultApplication
        let validSourceConversion = facts.ValidSourceConversion
        let validType = facts.ValidType
        let validUnsafeCall = facts.ValidUnsafeCall
        let validUnsafeEvidence = facts.ValidUnsafeEvidence
        let declaredFailureMatches = facts.DeclaredFailureMatches
        let verifyPattern = facts.VerifyPattern
        let singleFieldOwner = facts.SingleFieldOwner
        let takeProjectionAllowed = facts.TakeProjectionAllowed
        let callableSlotAdmits = facts.CallableSlotAdmits
        let callableTypeSatisfies = facts.CallableTypeSatisfies
        let closedThunkFields = facts.ClosedThunkFields
        let callableExecutionSatisfies = HirCallContracts.callableExecutionSatisfies
        let validOrigin = HirCallContracts.validOrigin

        let verifyCondition = verifyConditionWithFacts expressionScope

        let verifyExpression = verifyExpressionWithFacts expressionScope

        let rec placeRoot (candidate: HirExpression) =
            match candidate.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _)
            | HirBinary(receiver, HirFixedArrayIndex, _)
            | HirUnary(HirViewRead, receiver) -> placeRoot receiver
            | _ -> None

        let rec mutablePlace (candidate: HirExpression) =
            match candidate.Kind with
            | HirField(receiver, _) ->
                match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                | Some(HirMutView _) -> true
                | Some(HirView _) -> false
                | _ -> mutablePlace receiver
            | HirUnary(HirViewRead, operand) ->
                Map.tryFind operand.Type typeDefinitions
                |> Option.exists (fun definition -> definition.Kind = HirMutView candidate.Type)
            | HirUnary((HirFixedArrayAsMutableSpan | HirListAsMutableSpan | HirSmallListAsMutableSpan), operand) ->
                mutablePlace operand
            | _ ->
                placeRoot candidate
                |> Option.exists (fun local -> Map.tryFind local locals |> Option.exists snd)

        let mutablePlaceOrScopedCallable candidate =
            mutablePlace candidate
            || (match candidate.Kind, Map.tryFind candidate.Type typeDefinitions with
                | (HirClosedThunk _ | HirFunctionAddress _), Some { Kind = HirCallable contract } -> contract.Scoped
                | _ -> false)

        // A storage owner behind a View (a shared view, or the MutView of a BA10 exclusive
        // field alias) is used in place: its read-only queries and span constructions, and
        // (through a MutView, which mutablePlace requires) its mutations, take the owner the
        // view refers to as their receiver, as a Look or Change argument does. No owner
        // value is read out of the view.
        let verifyObserved (observed: HirExpression) =
            match observed.Kind with
            | HirUnary(HirViewRead, view) ->
                match Map.tryFind view.Type typeDefinitions with
                | Some { Kind = HirView payload }
                | Some { Kind = HirMutView payload } when payload = observed.Type -> verifyExpression locals view
                | _ -> verifyExpression locals observed
            | _ -> verifyExpression locals observed

        let verifyPassed mode expectedType (passed: HirExpression) =
            let checkedSlot slot =
                if slot |> Option.exists (callableSlotAdmits expectedType >> not) then
                    Error "HIR010 invalid callable Change slot refinement"
                else
                    verifyExpression locals passed

            match mode, passed.Kind with
            | Take, _ ->
                takeProjectionAllowed passed
                |> Result.bind (fun () -> verifyExpression locals passed)
            | Change, HirLocal local -> checkedSlot (Map.tryFind local locals |> Option.map fst)
            | Change, HirField(_, field) -> checkedSlot (Map.tryFind field fields |> Option.map snd)
            | Change, HirUnary(HirViewRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirMutView payload } when not (callableSlotAdmits expectedType payload) ->
                    Error "HIR010 invalid callable Change slot refinement"
                | Some { Kind = HirMutView payload } when payload = expectedType -> verifyExpression locals operand
                | _ -> verifyExpression locals passed
            | Look, HirUnary(HirViewRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirView payload }
                | Some { Kind = HirMutView payload } when payload = expectedType -> verifyExpression locals operand
                | _ -> verifyExpression locals passed
            | _ -> verifyExpression locals passed

        if not (validType expression.Type) then
            Error "HIR001 invalid or unsupported type identity"
        elif not (validOrigin expression.Origin) then
            Error "HIR002 invalid source origin"
        else
            match expression.Kind with
            | HirAssociatedConstant selection when
                let owner =
                    verifyingBody
                    |> Option.bind (fun body -> Map.tryFind body.FunctionId context.ApplicationTemplates)

                let parameters = owner |> Option.map _.Parameters |> Option.defaultValue []

                let constraints =
                    owner
                    |> Option.map _.Constraints
                    |> Option.defaultValue []
                    |> List.map (fun value ->
                        ({ Subject = value.Subject
                           InterfaceId = value.InterfaceId
                           Arguments = value.Arguments }
                        : HirConstraint))

                HirTypes.validConstantSelection
                    context.ActiveAssociatedSubstitutions
                    parameters
                    constraints
                    selection
                    expression.Type
                ->
                Ok()
            | HirConstantParameter parameter when
                verifyingBody
                |> Option.bind (fun body -> Map.tryFind body.FunctionId context.ApplicationTemplates)
                |> Option.exists (fun template ->
                    template.Parameters
                    |> List.exists (fun candidate ->
                        candidate.TypeId = parameter && candidate.Kind = ConstKind expression.Type))
                ->
                Ok()
            | HirInt32Constant _ when expression.Type = builtins.I32 -> Ok()
            | HirFloatConstant bits when
                expression.Type = builtins.F64
                || (expression.Type = builtins.F32 && bits <= uint64 System.UInt32.MaxValue)
                ->
                Ok()
            | HirInt64Constant number when IntegerConversion.signedConstantFits builtins expression.Type number -> Ok()
            | HirUnsignedConstant number when IntegerConversion.unsignedConstantFits builtins expression.Type number ->
                Ok()
            | HirStringConstant bytes when expression.Type = builtins.StringView && ImmutableBytes.isValid bytes -> Ok()
            | HirBooleanConstant _ when expression.Type = builtins.Bool -> Ok()
            | HirUnitConstant when expression.Type = builtins.Unit -> Ok()
            | HirScratchAllocator(_, KnownExtent _) when expression.Type = builtins.Allocator -> Ok()
            // The dependent identity is authenticated by the owning generic-body
            // constant recipe and rechecked as exact usize during materialization.
            | HirScratchAllocator(_, DependentExtent _) when expression.Type = builtins.Allocator -> Ok()
            | HirPanic
            | HirTrap -> Ok()
            | HirLocal local when
                Map.tryFind local locals
                |> Option.exists (fun (actualType, _) ->
                    actualType = expression.Type || callableTypeSatisfies expression.Type actualType)
                ->
                Ok()
            | HirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                // This address is the static rejection policy, not an erased
                // receiver or a callable environment. Authenticate its exact slot.
                match arguments with
                | [ payload ] when
                    expression.Type = builtins.USize
                    && validType subject
                    && validType payload
                    && validDischargeTarget subject interfaceId payload target
                    ->
                    Ok()
                | _ -> Error "HIR078 invalid selected Discharge address"
            | HirFunctionAddress target when
                Map.tryFind target callUnsafeObligations
                |> Option.exists (fun required -> not (validUnsafeCall required (HirUnsafeFunction target) expression))
                ->
                Error "HIR080 unsafe call evidence does not match its target"
            | HirFunctionAddress target when
                Map.containsKey target callSignatures
                && (Map.tryFind target callUnsafeObligations
                    |> Option.exists (fun required -> validUnsafeCall required (HirUnsafeFunction target) expression))
                ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirCFunctionPointer(_, parameters, result) } when
                    Map.tryFind target callSignatures = Some(
                        List.replicate parameters.Length Look,
                        parameters,
                        result,
                        None
                    )
                    ->
                    Ok()
                | Some { Kind = HirCallable contract } when
                    Map.tryFind target callSignatures = Some(
                        contract.ParameterModes,
                        contract.ParameterTypes,
                        contract.ResultType,
                        contract.FailureType
                    )
                    && Map.tryFind target callUnsafeObligations = Some contract.UnsafeCallerObligation
                    && Map.tryFind target callRuntimeHostEntries = Some contract.EntersRuntimeHost
                    && (Map.tryFind target callExecutions
                        |> Option.exists (callableExecutionSatisfies contract.Execution))
                    && (not contract.NoAlloc || effectBodySafe false Set.empty target)
                    && (not contract.NonBlocking || bodyNonBlocking Set.empty target)
                    && EffectFacts.within
                        { Domains = contract.Effects
                          Blocking = contract.Blocking }
                        (functionEffectFacts target)
                    && (not contract.NoPanic || bodyExitSafe true false Set.empty target)
                    && (not contract.NoTrap || bodyExitSafe false true Set.empty target)
                    ->
                    // Its relation and access refinement is P6's, on MIR (SEM359).
                    Ok()
                | _ when expression.Type = builtins.USize -> Ok()
                | _ -> Error "HIR060 invalid function-pointer address"
            | HirClosedThunk(target, captures, resultType, failureType) ->
                match Map.tryFind expression.Type typeDefinitions, Map.tryFind target callSignatures with
                | Some { Kind = HirCallable contract }, _ when
                    not contract.MustDrop
                    && captures |> List.exists (snd >> obligationClassTakeCapture)
                    ->
                    Error "HIR079 unmarked callable closure takes an obligation-carrying capture"
                | Some { Kind = HirCallable contract }, Some(parameterModes, parameterTypes, result, failure) when
                    resultType = contract.ResultType
                    && failureType = contract.FailureType
                    && result = resultType
                    && failure = failureType
                    && Map.tryFind target callUnsafeObligations = Some contract.UnsafeCallerObligation
                    && Map.tryFind target callRuntimeHostEntries = Some contract.EntersRuntimeHost
                    && (Map.tryFind target callExecutions
                        |> Option.exists (callableExecutionSatisfies contract.Execution))
                    && (not contract.NoAlloc || effectBodySafe false Set.empty target)
                    && (not contract.NonBlocking || bodyNonBlocking Set.empty target)
                    && EffectFacts.within
                        { Domains = contract.Effects
                          Blocking = contract.Blocking }
                        (functionEffectFacts target)
                    && (not contract.NoPanic || bodyExitSafe true false Set.empty target)
                    && (not contract.NoTrap || bodyExitSafe false true Set.empty target)
                    && closedThunkFields captures
                    && parameterModes = ((captures
                                          |> List.map (
                                              snd
                                              >> fun capture ->
                                                  match capture.Kind with
                                                  | HirPass(_, mode, _, _, _) -> mode
                                                  | _ -> Look
                                          ))
                                         @ contract.ParameterModes)
                    && parameterTypes = (captures |> List.map (snd >> _.Type)) @ contract.ParameterTypes
                    ->
                    // Its relation and access refinement is P6's, on MIR (SEM359).
                    captures
                    |> List.mapi (fun index (field, capture) ->
                        match Map.tryFind field fields, capture.Kind with
                        | Some(_, fieldType), HirPass(parameterIndex, mode, retires, _, passed) when
                            parameterIndex = index
                            && fieldType = capture.Type
                            && passed.Type = capture.Type
                            && (CallableContract.invocationAdmits contract.Invocation mode
                                || (mode = Take && not retires && dispositionCopy capture.Type))
                            && (mode = Take || not retires)
                            && (mode <> Change || mutablePlaceOrScopedCallable passed)
                            ->
                            verifyPassed mode capture.Type passed
                        | _ -> Error "HIR079 invalid callable capture")
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                | _ -> Error "HIR079 invalid callable closure"
            | HirTransfer(retires, cleanup, operand) when operand.Type = expression.Type ->
                match retires, cleanup, operand.Kind with
                | true, _, HirLocal _ when not (dispositionCopy expression.Type) -> verifyExpression locals operand
                | true, _, _ when singleFieldOwner operand ->
                    takeProjectionAllowed operand
                    |> Result.bind (fun () -> verifyExpression locals operand)
                | false, None, _ -> verifyExpression locals operand
                | _ -> Error "HIR048 invalid storage transfer"
            | HirCall(target, _, _, _) when
                Map.tryFind target callUnsafeObligations
                |> Option.exists (fun required -> not (validUnsafeCall required (HirUnsafeFunction target) expression))
                ->
                Error "HIR080 unsafe call evidence does not match its target"
            | HirCall(target, failureType, failure, arguments) ->
                match Map.tryFind target callSignatures, Map.tryFind target bodyRoles with
                | Some(parameterModes, parameterTypes, resultType, declaredFailure), Some parameterRoles when
                    (Map.tryFind target callUnsafeObligations
                     |> Option.exists (fun required -> validUnsafeCall required (HirUnsafeFunction target) expression))
                    // The binder's callable coercion retypes a callable result to the
                    // contract it flows into, as it does a local.
                    && (resultType = expression.Type || callableTypeSatisfies expression.Type resultType)
                    && declaredFailureMatches failureType declaredFailure
                    && (match failureType, failure with
                        | None, None -> true
                        | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                        | Some _, Some HirCapture -> true
                        | _ -> false)
                    && parameterModes.Length = arguments.Length
                    && parameterTypes.Length = arguments.Length
                    && parameterRoles.Length = arguments.Length
                    ->
                    arguments
                    |> List.sortBy (fun argument ->
                        match argument.Kind with
                        | HirPass(index, _, _, _, _) -> index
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
                        | HirPass(parameterIndex, mode, retires, _, passed) when
                            parameterIndex = index
                            && mode = expectedMode
                            && (mode = Take || not retires)
                            && compatibleType argument.Type
                            && compatibleType passed.Type
                            && (not retires
                                || (match passed.Kind with
                                    | HirLocal _ -> true
                                    | _ -> singleFieldOwner passed))
                            && (mode <> Change || mutablePlaceOrScopedCallable passed)
                            ->
                            verifyPassed mode expectedType passed
                        | _ ->
                            Error
                                $"HIR026 invalid call passing mode index={index} expected={expectedMode}/{TypeId.value expectedType} actual={argument.Kind}/{TypeId.value argument.Type}")
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                | _ -> Error "HIR026 invalid call signature"
            | HirCallableCall(callable, _, _, _) when
                Map.tryFind callable.Type typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | HirCallable contract ->
                        not (
                            validUnsafeCall
                                contract.UnsafeCallerObligation
                                (HirUnsafeCallable callable.Type)
                                expression
                        )
                    | _ -> false)
                ->
                Error "HIR080 unsafe call evidence does not match its target"
            | HirCallableCall(callable, failureType, failure, arguments) ->
                match Map.tryFind callable.Type typeDefinitions with
                | Some { Kind = HirCallable contract } when
                    validUnsafeCall contract.UnsafeCallerObligation (HirUnsafeCallable callable.Type) expression
                    && (expression.Type = contract.ResultType
                        || callableTypeSatisfies expression.Type contract.ResultType)
                    && declaredFailureMatches failureType contract.FailureType
                    && (match failureType, failure with
                        | None, None -> true
                        | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                        | Some _, Some HirCapture -> true
                        | _ -> false)
                    && arguments.Length = contract.ParameterTypes.Length
                    ->
                    (match callable.Kind with
                     | HirPass(0, mode, retires, _, passed) when
                         mode = contract.Invocation
                         && callable.Type = passed.Type
                         && (mode = Take || not retires)
                         && (mode <> Change || mutablePlaceOrScopedCallable passed)
                         ->
                         verifyPassed mode callable.Type passed
                     | _ -> Error "HIR079 invalid callable receiver")
                    |> Result.bind (fun () ->
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | HirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            match argument.Kind with
                            | HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && mode = contract.ParameterModes[index]
                                && argument.Type = contract.ParameterTypes[index]
                                && passed.Type = contract.ParameterTypes[index]
                                && (mode = Take || not retires)
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode contract.ParameterTypes[index] passed
                            | _ -> Error "HIR079 invalid callable argument")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | _ -> Error "HIR079 invalid callable invocation"
            | HirBoxCreate(payloadType, failure, arguments) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some definition when
                    (definition.Kind = HirBox payloadType || definition.Kind = HirShared payloadType)
                    && arguments.Length = 2
                    ->
                    let validFailure =
                        match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                    match arguments with
                    | [ payload; allocator ] when validFailure ->
                        match payload.Kind, allocator.Kind with
                        | HirPass(0, Take, retires, _, passed), HirPass(1, Look, false, _, selected) when
                            payload.Type = payloadType
                            && passed.Type = payloadType
                            && isAllocatorImplementation Set.empty allocator.Type
                            && isAllocatorImplementation Set.empty selected.Type
                            && (not retires
                                || (match passed.Kind with
                                    | HirLocal _ -> true
                                    | _ -> false))
                            ->
                            verifyExpression locals passed
                            |> Result.bind (fun () -> verifyExpression locals selected)
                        | _ -> Error "HIR041 invalid Box.Create arguments"
                    | _ -> Error "HIR041 invalid Box.Create arguments"
                | Some definition when definition.Kind = HirList payloadType && arguments.Length = 3 ->
                    let validFailure =
                        match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                    match arguments with
                    | [ capacity; allocator; discharge ] when validFailure ->
                        match capacity.Kind, allocator.Kind, discharge.Kind with
                        | HirPass(0, Look, false, _, selectedCapacity),
                          HirPass(1, Look, false, _, selectedAllocator),
                          HirPass(2, Look, false, _, selectedDischarge) when
                            capacity.Type = builtins.USize
                            && selectedCapacity.Type = builtins.USize
                            && isAllocatorImplementation Set.empty allocator.Type
                            && isAllocatorImplementation Set.empty selectedAllocator.Type
                            && discharge.Type = builtins.USize
                            && selectedDischarge.Type = builtins.USize
                            ->
                            verifyExpression locals selectedCapacity
                            |> Result.bind (fun () -> verifyExpression locals selectedAllocator)
                            |> Result.bind (fun () -> verifyExpression locals selectedDischarge)
                        | _ -> Error "HIR041 invalid List.Create arguments"
                    | _ -> Error "HIR041 invalid List.Create arguments"
                | Some definition when definition.Kind = HirOwnedArray payloadType && arguments.Length = 4 ->
                    let validFailure =
                        match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion

                    match arguments with
                    | [ count; allocator; discharge; initialize ] when validFailure ->
                        match count.Kind, allocator.Kind, discharge.Kind, initialize.Kind with
                        | HirPass(0, Look, false, _, selectedCount),
                          HirPass(1, Look, false, _, selectedAllocator),
                          HirPass(2, Look, false, _, selectedDischarge),
                          HirCall(target, None, None, captures) ->
                            let expectedModes =
                                (captures
                                 |> List.map (fun capture ->
                                     match capture.Kind with
                                     | HirPass(_, mode, _, _, _) -> mode
                                     | _ -> Look))
                                @ [ Take ]

                            let expectedTypes = (captures |> List.map _.Type) @ [ builtins.USize ]
                            let signature = Map.tryFind target callSignatures

                            let captured =
                                captures
                                |> List.mapi (fun position capture ->
                                    match capture.Kind with
                                    | HirPass(index, mode, false, None, value) when
                                        (mode <> Take || dispositionCopy capture.Type)
                                        && index = position
                                        && capture.Type = value.Type
                                        && (mode <> Change || mutablePlace value)
                                        ->
                                        Some value
                                    | _ -> None)
                                |> List.choose id

                            if
                                count.Type = builtins.USize
                                && selectedCount.Type = builtins.USize
                                && isAllocatorImplementation Set.empty allocator.Type
                                && isAllocatorImplementation Set.empty selectedAllocator.Type
                                && discharge.Type = builtins.USize
                                && selectedDischarge.Type = builtins.USize
                                && initialize.Type = payloadType
                                && captured.Length = captures.Length
                                && (signature
                                    |> Option.exists (fun (modes, types, result, failure) ->
                                        (modes = expectedModes
                                         || modes = (List.take captures.Length expectedModes @ [ Look ]))
                                        && types = expectedTypes
                                        && result = payloadType
                                        && failure.IsNone))
                            then
                                [ selectedCount; selectedAllocator; selectedDischarge ] @ captured
                                |> List.map (verifyExpression locals)
                                |> List.tryFind Result.isError
                                |> Option.defaultValue (Ok())
                            else
                                Error "HIR041 invalid OwnedArray.Create callback"
                        | _ -> Error "HIR041 invalid OwnedArray.Create arguments"
                    | _ -> Error "HIR041 invalid OwnedArray.Create arguments"
                | _ -> Error "HIR041 invalid Box.Create type"
            | HirListReserve(receiver, additional, failure) when
                expression.Type = builtins.Unit
                && additional.Type = builtins.USize
                && (match Map.tryFind receiver.Type typeDefinitions with
                    | Some { Kind = HirList _ } -> true
                    | _ -> false)
                && mutablePlace receiver
                && (match failure with
                    | HirCapture -> true
                    | HirPropagate conversion -> validSourceConversion builtins.AllocError conversion)
                ->
                verifyObserved receiver
                |> Result.bind (fun () -> verifyExpression locals additional)
            | HirListReserve _ -> Error "HIR041 invalid List.Reserve"
            | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) when
                expression.Type = builtins.Unit
                && (match Map.tryFind receiver.Type typeDefinitions with
                    | Some { Kind = HirList payloadType }
                    | Some { Kind = HirSmallList(payloadType, _, _) } ->
                        match value.Kind, Map.tryFind rejectedType typeDefinitions with
                        | HirPass(0, Take, retires, _, passed), Some { Fields = [ returned; error ] } ->
                            let errorType = error.Type

                            let validError =
                                match Map.tryFind receiver.Type typeDefinitions with
                                | Some { Kind = HirList _ } when not smallList -> errorType = builtins.AllocError
                                | Some { Kind = HirSmallList _ } when smallList ->
                                    Map.tryFind CapacityErrorType program.AuthenticatedTypes = Some errorType
                                    && (Map.tryFind errorType typeDefinitions
                                        |> Option.exists (fun definition ->
                                            definition.Kind = HirEnum
                                            && definition.Cases.Length = 1
                                            && definition.Cases.Head.Fields.IsEmpty))
                                | _ -> false

                            value.Type = payloadType
                            && passed.Type = payloadType
                            && (not retires
                                || (match passed.Kind with
                                    | HirLocal _ -> true
                                    | _ -> false))
                            && returned.FieldId = valueField
                            && returned.Type = payloadType
                            && error.FieldId = errorField
                            && validError
                        | _ -> false
                    | _ -> false)
                && mutablePlace receiver
                && (match failure with
                    | HirCapture -> true
                    | HirPropagate conversion -> validSourceConversion rejectedType conversion)
                ->
                verifyObserved receiver
                |> Result.bind (fun () ->
                    match value.Kind with
                    | HirPass(_, _, _, _, passed) -> verifyExpression locals passed
                    | _ -> Error "HIR041 invalid List.Add value")
            | HirListAdd _ -> Error "HIR041 invalid List.Add"
            | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) when
                index.Type = builtins.USize
                && (match Map.tryFind receiver.Type typeDefinitions with
                    | Some { Kind = HirSmallList(payloadType, _, _) }
                    | Some { Kind = HirOwnedArray payloadType } when expression.Type = payloadType ->
                        match value.Kind, Map.tryFind rejectedType typeDefinitions with
                        | HirPass(0, Take, retires, _, passed), Some { Fields = [ returned; error ] } ->
                            let errorType = error.Type

                            value.Type = payloadType
                            && passed.Type = payloadType
                            && (not retires
                                || (match passed.Kind with
                                    | HirLocal _ -> true
                                    | _ -> false))
                            && returned.FieldId = valueField
                            && returned.Type = payloadType
                            && error.FieldId = errorField
                            && Map.tryFind BoundsErrorType program.AuthenticatedTypes = Some errorType
                            && (Map.tryFind errorType typeDefinitions
                                |> Option.exists (fun definition ->
                                    definition.Kind = HirEnum
                                    && definition.Cases.Length = 1
                                    && definition.Cases.Head.Fields.IsEmpty))
                        | _ -> false
                    | _ -> false)
                && mutablePlace receiver
                && (match failure with
                    | HirCapture -> true
                    | HirPropagate conversion -> validSourceConversion rejectedType conversion)
                ->
                verifyObserved receiver
                |> Result.bind (fun () -> verifyExpression locals index)
                |> Result.bind (fun () ->
                    match value.Kind with
                    | HirPass(_, _, _, _, passed) -> verifyExpression locals passed
                    | _ -> Error "HIR059 invalid collection Set value")
            | HirSmallListSet _ -> Error "HIR059 invalid collection Set"
            | HirMutableSpanGetDisjointMutChecked(left, right, errorType, outOfBounds, duplicate, failure) ->
                let validError =
                    Map.tryFind DisjointIndexErrorType program.AuthenticatedTypes = Some errorType
                    && (Map.tryFind errorType typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Kind = HirEnum
                            && definition.Cases
                               |> List.filter (fun case' -> case'.Fields.IsEmpty)
                               |> List.map _.CaseId
                               |> Set.ofList
                               |> (=) (set [ outOfBounds; duplicate ])))

                let validResult =
                    match Map.tryFind expression.Type fixedArrays, Map.tryFind right.Type fixedArrays with
                    | Some result, Some indices when
                        result.Length = indices.Length
                        && indices.ElementTypeId = builtins.USize
                        && validError
                        ->
                        match Map.tryFind result.ElementTypeId typeDefinitions with
                        | Some { Kind = HirMutView payload } ->
                            Map.tryFind left.Type typeDefinitions
                            |> Option.exists (fun definition -> definition.Kind = HirMutableSpan payload)
                            && mutablePlace left
                        | _ -> false
                    | _ -> false

                let validFailure =
                    match failure with
                    | HirCapture -> true
                    | HirPropagate conversion -> validSourceConversion errorType conversion

                if validResult && validFailure then
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                else
                    Error "HIR055 invalid MutableSpan.GetDisjointMut failure contract"
            | HirOpaquePack(implementer, value) ->
                match Map.tryFind expression.Type opaqueByType with
                | Some opaque when opaque.ImplementerTypeId = implementer && value.Type = implementer ->
                    verifyExpression locals value
                | _ -> Error "HIR050 invalid opaque static pack"
            | HirErasedPack(implementer, interfaceId, ({ Kind = HirLocal _ } as value)) ->
                match Map.tryFind expression.Type erasedByType with
                | Some erased when
                    erased.InterfaceId = interfaceId
                    && value.Type = implementer
                    && (program.Conformances
                        |> List.exists (fun conformance ->
                            conformance.TargetTypeId = implementer
                            && conformance.InterfaceId = interfaceId
                            && conformance.InterfaceArguments = erased.InterfaceArguments))
                    ->
                    verifyExpression locals value
                | _ -> Error "HIR052 invalid erased interface pack"
            | HirErasedPack _ -> Error "HIR052 invalid erased interface pack"
            | HirInterfaceCall(subject, interfaceId, target, failureType, failure, arguments, interfaceArguments) when
                validType subject
                && (Map.tryFind subject opaqueByType
                    |> Option.forall (fun opaque -> opaque.InterfaceId = interfaceId))
                && (Map.tryFind subject erasedByType
                    |> Option.forall (fun erased -> erased.InterfaceId = interfaceId))
                ->
                let selectedMethod =
                    match Map.tryFind target interfaceMethods with
                    | Some selected -> Some(selected, [])
                    | None ->
                        Map.tryFind target functionApplicationsById
                        |> Option.bind (fun application ->
                            Map.tryFind application.TemplateFunctionId interfaceMethods
                            |> Option.bind (fun ((_, _, method') as selected) ->
                                if method'.Parameters.Length = application.Arguments.Length then
                                    Some(selected, application.Arguments)
                                else
                                    None))

                match selectedMethod with
                | Some((owner, interface', method'), methodArguments) when
                    owner = interfaceId
                    && interface'.Parameters.Length = interfaceArguments.Length
                    && List.forall validType interfaceArguments
                    ->
                    let substitution =
                        (List.zip interface'.Parameters interfaceArguments
                         |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                        @ (List.zip method'.Parameters methodArguments
                           |> List.map (fun (parameter, argument) -> parameter.TypeId, argument))
                        |> Map.ofList
                        |> Map.add interface'.SelfTypeId subject

                    let substitution =
                        let concrete = selectExactConformance subject interfaceId interfaceArguments

                        (substitution, interface'.AssociatedTypes |> List.indexed)
                        ||> List.fold (fun bindings (index, (slot, _)) ->
                            let selected =
                                concrete
                                |> Option.bind (fun (conformance, typeBindings) ->
                                    conformance.AssociatedTypes
                                    |> List.tryItem index
                                    |> Option.map (substitute typeBindings))
                                |> Option.orElseWith (fun () ->
                                    applicationsByKey
                                    |> Map.tryFind (slot, subject :: interfaceArguments)
                                    |> Option.map _.TypeId)

                            selected
                            |> Option.map (fun typeId -> Map.add slot typeId bindings)
                            |> Option.defaultValue bindings)

                    let substitute =
                        substitute substitution
                        >> ownDefaultContractType context interface' subject interfaceArguments

                    let parameterTypes = method'.ParameterTypes |> List.map substitute
                    let resultType = substitute method'.ResultType
                    let declaredFailure = method'.FailureType |> Option.map substitute

                    let validFailure =
                        match failureType, failure with
                        | None, None -> true
                        | Some source, Some(HirPropagate conversion) -> validSourceConversion source conversion
                        | Some _, Some HirCapture -> true
                        | _ -> false

                    if
                        (resultType <> expression.Type
                         && not (callableTypeSatisfies expression.Type resultType))
                        || not (declaredFailureMatches failureType declaredFailure)
                        || not validFailure
                        || method'.ParameterModes.Length <> arguments.Length
                        || parameterTypes.Length <> arguments.Length
                    then
                        Error "HIR024 invalid interface call signature"
                    else
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | HirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = method'.ParameterModes[index]
                            let expectedType = parameterTypes[index]

                            match argument.Kind with
                            | HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && mode = expectedMode
                                && (mode = Take || not retires)
                                && argument.Type = expectedType
                                && passed.Type = expectedType
                                && (not retires
                                    || (match passed.Kind with
                                        | HirLocal _ -> true
                                        | _ -> singleFieldOwner passed))
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode expectedType passed
                            | _ ->
                                Error
                                    $"HIR024 invalid interface call passing mode (index={index}, expected={expectedMode}/{TypeId.value expectedType}, argument={argument.Kind}/{TypeId.value argument.Type})")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                | _ -> Error "HIR024 invalid interface call signature"
            | HirUnary(HirNegate, operand) when
                IntegerConversion.admitted builtins expression.Type |> Option.exists snd
                && operand.Type = expression.Type
                ->
                verifyExpression locals operand
            | HirUnary(HirBitNot, operand) when
                ((IntegerConversion.admitted builtins expression.Type).IsSome
                 || flagsType operand.Type)
                && operand.Type = expression.Type
                ->
                verifyExpression locals operand
            | HirUnary(HirNot, operand) when expression.Type = builtins.Bool && operand.Type = builtins.Bool ->
                verifyCondition locals expression |> Result.map ignore
            | HirUnary(HirIntegerConvert mode, operand) when
                FiniteScalarConversion.admits
                    builtins
                    mode
                    operand.Type
                    expression.Type
                    (Map.tryFind operand.Type typeDefinitions |> Option.bind _.FiniteScalar)
                    (Map.tryFind expression.Type typeDefinitions
                     |> Option.exists (fun definition -> definition.Kind = HirFlagsEnum))
                    (Map.tryFind expression.Type typeDefinitions |> Option.bind _.FiniteScalar)
                ->
                verifyExpression locals operand
            | HirUnary(HirNullPointer, operand) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirRawPointer((NullableReadPointer | NullableMutablePointer), _) } when
                    operand.Type = builtins.Unit
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid null pointer construction"
            | HirUnary(HirPointerNullable, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirRawPointer(ReadPointer, source) },
                  Some { Kind = HirRawPointer(NullableReadPointer, target) }
                | Some { Kind = HirRawPointer(MutablePointer, source) },
                  Some { Kind = HirRawPointer(NullableMutablePointer, target) } when source = target ->
                    verifyExpression locals operand
                | _ -> Error "HIR061 invalid nullable pointer conversion"
            | HirUnary(HirPointerIsNotNull, operand) when expression.Type = builtins.Bool ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirRawPointer((NullableReadPointer | NullableMutablePointer), _) } ->
                    verifyExpression locals operand
                | _ -> Error "HIR062 invalid nullable pointer test"
            | HirUnary(HirBorrowPlace, operand) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirView payload } when payload = operand.Type -> verifyPassed Look operand.Type operand
                | _ -> Error "HIR054 invalid shared place capture"
            | HirUnary(HirViewRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirView payload }
                | Some { Kind = HirMutView payload } when expression.Type = payload && dispositionCopy payload ->
                    verifyExpression locals operand
                | _ -> Error "HIR054 invalid Copy read through View"
            | HirUnary(HirPointerRead, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirRawPointer((ReadPointer | MutablePointer), payload) } when
                    expression.Type = payload && dispositionCopy payload
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid raw pointer read"
            | HirUnary(HirPointerTake, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirRawPointer(MutablePointer, payload) } when expression.Type = payload ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid raw pointer take"
            | HirUnary(HirOwnedArrayAsPointer, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirOwnedArray payload }, Some { Kind = HirRawPointer(MutablePointer, pointed) } when
                    payload = pointed
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid OwnedArray stable pointer"
            | HirUnary(HirPointerReinterpret, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirRawPointer(sourceKind, _) }, Some { Kind = HirRawPointer(resultKind, _) } when
                    sourceKind = resultKind
                    && (sourceKind = ReadPointer
                        || sourceKind = MutablePointer
                        || sourceKind = NullableReadPointer
                        || sourceKind = NullableMutablePointer)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid raw pointer reinterpretation"
            | HirUnary((HirViewFromRaw evidence | HirMutViewFromRaw evidence as operation), operand) when
                validUnsafeEvidence expression evidence
                ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some source, Some result when
                    (match operation, source.Kind, result.Kind with
                     | HirViewFromRaw _, HirRawPointer(ReadPointer, payload), HirView viewed
                     | HirMutViewFromRaw _, HirRawPointer(MutablePointer, payload), HirMutView viewed ->
                         payload = viewed
                     | _ -> false)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR083 invalid raw view reconstruction"
            | HirUnary((HirViewFromRaw _ | HirMutViewFromRaw _), _) ->
                Error "HIR083 unsafe evidence does not authenticate this raw view reconstruction site"
            | HirUnary(HirAssumeNonNull, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirRawPointer(NullableReadPointer, payload) },
                  Some { Kind = HirRawPointer(ReadPointer, result) }
                | Some { Kind = HirRawPointer(NullableMutablePointer, payload) },
                  Some { Kind = HirRawPointer(MutablePointer, result) } when payload = result ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid nullable pointer assumption"
            | HirUnary((HirOutTake | HirAssumeInit as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirRawPointer((OutValue | OutPointer), payload) } when
                    operation = HirOutTake && expression.Type = payload
                    ->
                    verifyExpression locals operand
                | Some { Kind = HirRawPointer(Uninitialized, payload) } when
                    operation = HirAssumeInit && expression.Type = payload
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid output initialization transition"
            | HirUnary(HirUninitCreate, operand) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirRawPointer((OutValue | Uninitialized), _) } when operand.Type = builtins.Unit ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid uninitialized storage creation"
            | HirUnary(HirStringByteCount, operand) when
                expression.Type = builtins.USize && operand.Type = builtins.StringView
                ->
                verifyExpression locals operand
            | HirUnary(HirBoxGet, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirBox payload }, Some { Kind = HirView viewed } when payload = viewed ->
                    verifyObserved operand
                | _ -> Error "HIR054 invalid Box.Get address construction"
            | HirUnary(HirBoxGetMut, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirBox payload }, Some { Kind = HirMutView viewed } when payload = viewed ->
                    verifyExpression locals operand
                | _ -> Error "HIR054 invalid Box.GetMut address construction"
            // IntoInner consumes a retiring transfer of the Box and yields its payload.
            | HirUnary(HirBoxIntoInner, operand) ->
                match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                | Some { Kind = HirBox payload }, HirTransfer(true, _, _) when payload = expression.Type ->
                    verifyExpression locals operand
                | Some { Kind = HirBox payload }, HirTransfer(false, None, source) when
                    payload = expression.Type
                    && freshUseInitializer dispositionCopy (fun _ -> true) source
                    ->
                    verifyExpression locals source
                | _ -> Error "HIR054 invalid Box.IntoInner"
            | HirUnary(HirSharedGet, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirShared payload }, Some { Kind = HirView viewed } when payload = viewed ->
                    verifyExpression locals operand
                | _ -> Error "HIR061 invalid Shared.Get address construction"
            | HirUnary((HirSharedRetain | HirSharedDowngrade as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirShared payload }, Some result when
                    (operation = HirSharedRetain && result.Kind = HirShared payload)
                    || (operation = HirSharedDowngrade && result.Kind = HirWeak payload)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR061 invalid Shared ownership operation"
            | HirUnary((HirSharedRelease | HirWeakRelease), operand) when expression.Type = builtins.Unit ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirShared _ }
                | Some { Kind = HirWeak _ } -> verifyExpression locals operand
                | _ -> Error "HIR061 invalid shared owner release"
            | HirUnary(HirWeakUpgrade, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirWeak payload }, Some result when
                    result.Cases
                    |> List.tryItem 1
                    |> Option.bind (_.Fields >> List.tryHead)
                    |> Option.bind (fun field -> Map.tryFind field.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        definition.Kind = HirShared payload
                        && validOptionApplication definition.TypeId expression.Type)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR061 invalid Weak.Upgrade result"
            | HirUnary((HirSpanCount | HirMutableSpanCount as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some definition when
                    expression.Type = builtins.USize
                    && (match operation, definition.Kind with
                        | HirSpanCount, HirSpan _
                        | HirMutableSpanCount, HirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR055 invalid Span.Count"
            | HirUnary(HirFixedArrayCount, operand) ->
                match Map.tryFind operand.Type fixedArrays with
                | Some _ when expression.Type = builtins.USize -> verifyObserved operand
                | _ -> Error "HIR058 invalid fixed-array Count"
            | HirUnary((HirFixedArrayAsSpan | HirFixedArrayAsMutableSpan as operation), operand) ->
                match
                    Map.tryFind operand.Type fixedArrays, Map.tryFind expression.Type typeDefinitions, operand.Kind
                with
                | Some array, Some result, _ when
                    (operation = HirFixedArrayAsSpan
                     && result.Kind = HirSpan array.ElementTypeId
                     && placeRoot operand |> Option.isSome)
                    || (operation = HirFixedArrayAsMutableSpan
                        && result.Kind = HirMutableSpan array.ElementTypeId
                        && mutablePlace operand)
                    ->
                    verifyObserved operand
                | _ -> Error "HIR058 invalid fixed-array span construction"
            | HirUnary(HirMutableSpanAsSpan, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirMutableSpan payload }, Some { Kind = HirSpan viewed } when payload = viewed ->
                    verifyExpression locals operand
                | _ -> Error "HIR055 invalid MutableSpan.AsSpan"
            | HirUnary((HirSpanAsPointer | HirMutableSpanAsPointer as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some source, Some result when
                    (match operation, source.Kind, result.Kind with
                     | HirSpanAsPointer, HirSpan payload, HirRawPointer(ReadPointer, pointed)
                     | HirMutableSpanAsPointer, HirMutableSpan payload, HirRawPointer(MutablePointer, pointed) ->
                         payload = pointed
                     | _ -> false)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR060 invalid Span.AsPointer"
            | HirUnary(HirSpanUtf8View, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirSpan payload } when payload = builtins.U8 && expression.Type = builtins.StringView ->
                    verifyExpression locals operand
                | _ -> Error "HIR059 invalid authenticated UTF-8 view"
            | HirUnary(HirStringAsBytes, operand) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirSpan payload } when operand.Type = builtins.StringView && payload = builtins.U8 ->
                    verifyExpression locals operand
                | _ -> Error "HIR057 invalid StringView.AsBytes"
            | HirUnary((HirSpanIter | HirMutableSpanIter | HirMutableSpanMut as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some source, Some result when
                    (match operation, source.Kind, result.Kind with
                     | HirSpanIter, HirSpan payload, HirSpan viewed
                     | HirMutableSpanIter, HirMutableSpan payload, HirSpan viewed
                     | HirMutableSpanMut, HirMutableSpan payload, HirMutableSpan viewed -> payload = viewed
                     | _ -> false)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR055 invalid Span iterator construction"
            | HirUnary((HirSpanNext | HirMutableSpanNext as operation), operand) ->
                let expectedPayload =
                    match Map.tryFind operand.Type typeDefinitions, operation with
                    | Some { Kind = HirSpan payload }, HirSpanNext ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                        |> Option.map _.TypeId
                    | Some { Kind = HirMutableSpan payload }, HirMutableSpanNext ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                        |> Option.map _.TypeId
                    | _ -> None

                match expectedPayload, Map.tryFind expression.Type typeDefinitions with
                | Some payload, Some _ when validOptionApplication payload expression.Type ->
                    verifyExpression locals operand
                | _ -> Error "HIR055 invalid Span iterator Next"
            | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirList _ } when
                    ((operation = HirListIsEmpty && expression.Type = builtins.Bool)
                     || (operation <> HirListIsEmpty && expression.Type = builtins.USize))
                    ->
                    verifyObserved operand
                | Some { Kind = HirOwnedArray _ } when
                    operation <> HirListCapacity
                    && ((operation = HirListIsEmpty && expression.Type = builtins.Bool)
                        || (operation = HirListCount && expression.Type = builtins.USize))
                    ->
                    verifyObserved operand
                | _ -> Error "HIR056 invalid List query"
            | HirUnary((HirListAsSpan | HirListAsMutableSpan as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirList payload }, Some result when
                    (operation = HirListAsSpan && result.Kind = HirSpan payload)
                    || (operation = HirListAsMutableSpan && result.Kind = HirMutableSpan payload)
                    ->
                    if operation = HirListAsSpan then
                        verifyObserved operand
                    else
                        verifyExpression locals operand
                | Some { Kind = HirOwnedArray payload }, Some result when
                    (operation = HirListAsSpan && result.Kind = HirSpan payload)
                    || (operation = HirListAsMutableSpan && result.Kind = HirMutableSpan payload)
                    ->
                    if operation = HirListAsSpan then
                        verifyObserved operand
                    else
                        verifyExpression locals operand
                | _ -> Error "HIR056 invalid List span construction"
            | HirUnary(HirListIntoIter, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirList payload }, Some { Kind = HirList result } when payload = result ->
                    verifyExpression locals operand
                | Some { Kind = HirOwnedArray payload }, Some { Kind = HirOwnedArray result } when payload = result ->
                    verifyExpression locals operand
                | _ -> Error "HIR056 invalid List.IntoIter"
            | HirUnary(HirListNext, operand) ->
                match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                | Some { Kind = HirList payload }, HirLocal local when
                    Map.tryFind local locals |> Option.exists snd
                    && validOptionApplication payload expression.Type
                    ->
                    verifyExpression locals operand
                | Some { Kind = HirOwnedArray payload }, HirLocal local when
                    Map.tryFind local locals |> Option.exists snd
                    && validOptionApplication payload expression.Type
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR056 invalid List iterator Next"
            | HirUnary(HirOwnedArrayFromList, operand) ->
                match
                    Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions, operand.Kind
                with
                | Some { Kind = HirList payload },
                  Some { Kind = HirOwnedArray result },
                  HirPass(0, Take, retires, _, passed) when
                    payload = result
                    && passed.Type = operand.Type
                    // Only a temporary moves in without retiring a binding.
                    && (retires
                        || (match passed.Kind with
                            | HirLocal _ -> false
                            | _ -> true))
                    ->
                    verifyExpression locals passed
                | _ -> Error "HIR056 invalid OwnedArray.FromList"
            | HirUnary(HirSmallListCreate, operand) ->
                match Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirSmallList(payload, _, _) } when
                    operand.Type = builtins.USize
                    && (match operand.Kind with
                        | HirFunctionAddress target ->
                            Map.tryFind target callSignatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = [ Take ]
                                && types = [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && HirCallContracts.cleanupActionSafe infallibleBody effectBodySafe bodyExitSafe target)
                        | HirInterfaceMethodAddress(subject, interfaceId, target, [ argument ]) ->
                            argument = payload && validDischargeTarget subject interfaceId payload target
                        | _ -> false)
                    ->
                    verifyExpression locals operand
                | Some { Kind = HirSmallList _ } when
                    operand.Type = builtins.USize
                    && (match operand.Kind with
                        | HirUnsignedConstant 0UL -> true
                        | _ -> false)
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR058 invalid SmallList.Create"
            | HirUnary(HirSmallListDischargeRemaining, operand) ->
                let owner =
                    match operand.Kind with
                    | HirTransfer(true, _, nested) -> nested
                    | _ -> operand

                match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                | Some { Kind = HirSmallList _ }, HirLocal _
                | Some { Kind = HirSmallListIterator _ }, HirLocal _ when expression.Type = builtins.Unit ->
                    verifyExpression locals operand
                | _ -> Error "HIR058 invalid SmallList.DischargeRemaining"
            | HirUnary(HirListDischargeRemaining, operand) ->
                let owner =
                    match operand.Kind with
                    | HirTransfer(true, _, nested) -> nested
                    | _ -> operand

                match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                | Some { Kind = HirList _ }, HirLocal _
                | Some { Kind = HirOwnedArray _ }, HirLocal _ when expression.Type = builtins.Unit ->
                    verifyExpression locals operand
                | _ -> Error "HIR058 invalid collection DischargeRemaining"
            | HirUnary((HirSmallListCount | HirSmallListCapacity as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirSmallList _ } when expression.Type = builtins.USize -> verifyObserved operand
                | _ -> Error $"HIR058 invalid SmallList query {operation}"
            | HirUnary(HirSmallListClear, operand) ->
                match Map.tryFind operand.Type typeDefinitions with
                | Some { Kind = HirSmallList _ } when expression.Type = builtins.Unit && mutablePlace operand ->
                    verifyExpression locals operand
                | _ -> Error "HIR058 invalid SmallList.Clear"
            | HirUnary(HirSmallListIntoIter, operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirSmallList _ }, Some { Kind = HirSmallListIterator representation } when
                    representation = operand.Type
                    ->
                    verifyExpression locals operand
                | _ -> Error "HIR058 invalid SmallList.IntoIter"
            | HirUnary((HirSmallListAsSpan | HirSmallListAsMutableSpan as operation), operand) ->
                match Map.tryFind operand.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirSmallList(payload, _, _) }, Some result when
                    (operation = HirSmallListAsSpan && result.Kind = HirSpan payload)
                    || (operation = HirSmallListAsMutableSpan
                        && result.Kind = HirMutableSpan payload
                        && mutablePlace operand)
                    ->
                    verifyObserved operand
                | _ -> Error "HIR058 invalid SmallList span construction"
            | HirBinary(storage, HirRetainedCallbackStart primitiveTarget, operand) ->
                let validSpawn =
                    hasConcurrencySignature
                        primitiveTarget
                        RetainedCallbackStart
                        [ Take; Look ]
                        [ operand.Type; storage.Type ]
                        expression.Type
                        None

                match operand.Kind with
                | HirTransfer(true, _, { Kind = HirLocal _ }) when
                    validSpawn && isAllocatorImplementation Set.empty storage.Type
                    ->
                    verifyExpression locals storage
                    |> Result.bind (fun () -> verifyExpression locals operand)
                | HirClosedThunk(target, captures, resultType, failureType) when
                    validSpawn
                    && isAllocatorImplementation Set.empty storage.Type
                    && sendable Set.empty resultType
                    && (failureType |> Option.forall (sendable Set.empty))
                    && (Map.tryFind operand.Type typeDefinitions
                        |> Option.exists (fun callable ->
                            match callable.Kind with
                            | HirCallable contract ->
                                contract.Invocation = Take
                                && contract.ParameterModes.IsEmpty
                                && contract.ParameterTypes.IsEmpty
                                && contract.ResultType = resultType
                                && contract.FailureType = Some(failureType |> Option.defaultValue builtins.Unit)
                            | _ -> false))
                    && closedThunkFields captures
                    && (Map.tryFind target callSignatures
                        |> Option.exists (fun (modes, types, result, failure) ->
                            modes = List.replicate captures.Length Take
                            && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                            && result = resultType
                            && failure = failureType))
                    ->
                    verifyExpression locals storage
                    |> Result.bind (fun () ->
                        captures
                        |> List.mapi (fun index (_, capture) ->
                            match capture.Kind with
                            | HirPass(parameterIndex, Take, retires, cleanup, passed) when
                                parameterIndex = index
                                && passed.Type = capture.Type
                                && sendable Set.empty capture.Type
                                && (retires || (cleanup.IsNone && dispositionCopy capture.Type))
                                ->
                                verifyPassed Take capture.Type passed
                            | _ -> Error "HIR078 invalid Thread.Spawn capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | _ -> Error "HIR078 invalid Thread.Spawn"
            | HirUnary(((HirProcessArgumentCount target | HirProcessArgument target) as operation), operand) ->
                let primitive, modes, types, input =
                    match operation with
                    | HirProcessArgumentCount _ -> ProcessArgumentCount, [], [], builtins.Unit
                    | _ -> ProcessArgument, [ Look ], [ builtins.USize ], builtins.USize

                if
                    operand.Type = input
                    && Map.tryFind target primitiveRows = Some primitive
                    && Map.tryFind target callSignatures = Some(modes, types, expression.Type, None)
                then
                    verifyExpression locals operand
                else
                    Error "HIR078 invalid startup argument primitive"
            | HirUnary(HirRetainedCallbackFinish primitiveTarget, operand) ->
                if
                    hasConcurrencySignature
                        primitiveTarget
                        RetainedCallbackFinish
                        [ Take ]
                        [ operand.Type ]
                        expression.Type
                        None
                    && (match operand.Kind with
                        | HirTransfer(true, _, _)
                        | HirPass(_, Take, true, _, _) -> true
                        | _ -> false)
                then
                    verifyExpression locals operand
                else
                    Error "HIR078 invalid ThreadHandle.Join"
            | HirBinary(left, HirStructuredChildStart primitiveTarget, right) ->
                let validPrimitive =
                    match
                        Map.tryFind primitiveTarget concurrencyPrimitiveRows, Map.tryFind primitiveTarget callSignatures
                    with
                    | Some StructuredChildStart, Some([ Change; Take ], [ scopeType; workType ], resultType, None) ->
                        scopeType = left.Type
                        && resultType = expression.Type
                        && (match Map.tryFind workType typeDefinitions with
                            | Some { Kind = HirCallable contract } ->
                                contract.Scoped
                                && contract.Invocation = Take
                                && contract.ParameterModes.IsEmpty
                                && contract.ParameterTypes.IsEmpty
                                && contract.ResultType = builtins.Unit
                                && (match right.Kind with
                                    | HirClosedThunk(_, _, actualResult, actualFailure) ->
                                        actualResult = contract.ResultType && actualFailure = contract.FailureType
                                    | _ -> right.Type = workType)
                            | _ -> false)
                    | _ -> false

                match Map.tryFind left.Type applications, Map.tryFind expression.Type applications, right.Kind with
                | Some scope, Some spawn, HirTransfer(true, _, { Kind = HirLocal _ }) when
                    validPrimitive
                    && scope.Arguments.Length = 1
                    && spawn.Arguments = scope.Arguments
                    && mutablePlace left
                    && (Map.tryFind right.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                contract.Scoped
                                && contract.Invocation = Take
                                && contract.ParameterModes.IsEmpty
                                && contract.ParameterTypes.IsEmpty
                                && contract.ResultType = builtins.Unit
                                && contract.FailureType = Some scope.Arguments.Head
                            | _ -> false))
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | Some scope, Some spawn, HirClosedThunk(target, captures, resultType, failureType) when
                    validPrimitive
                    && scope.Arguments.Length = 1
                    && spawn.Arguments = scope.Arguments
                    && resultType = builtins.Unit
                    && failureType = Some scope.Arguments.Head
                    && sendable Set.empty scope.Arguments.Head
                    && mutablePlace left
                    && (Map.tryFind right.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                contract.Scoped
                                && contract.Invocation = Take
                                && contract.ParameterModes.IsEmpty
                                && contract.ParameterTypes.IsEmpty
                                && contract.ResultType = builtins.Unit
                                && contract.FailureType = failureType
                            | _ -> false))
                    && (Map.tryFind target callSignatures
                        |> Option.exists (fun (modes, types, result, failure) ->
                            modes = (captures
                                     |> List.map (fun (_, capture) ->
                                         match capture.Kind with
                                         | HirPass(_, mode, _, _, _) -> mode
                                         | _ -> Look))
                            && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                            && result = resultType
                            && failure = failureType))
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () ->
                        captures
                        |> List.mapi (fun index (_, capture) ->
                            match capture.Kind with
                            | HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && (mode = Take || not retires)
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode capture.Type passed
                            | _ -> Error "HIR058 invalid structured child capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | _ -> Error "HIR058 invalid structured child start"
            | HirBinary(left, HirScopeSpawn primitiveTarget, right) ->
                let validRuntimeScope =
                    hasConcurrencySignature
                        primitiveTarget
                        RuntimeScopeSpawn
                        [ Change; Take ]
                        [ left.Type; right.Type ]
                        expression.Type
                        None

                match Map.tryFind left.Type applications, Map.tryFind expression.Type applications, right.Kind with
                | Some scope, Some spawn, HirClosedThunk(target, captures, resultType, failureType) when
                    scope.Arguments.Length = 1
                    && spawn.Arguments = [ resultType; scope.Arguments.Head; right.Type ]
                    && sendable Set.empty resultType
                    && (failureType |> Option.forall (sendable Set.empty))
                    && validRuntimeScope
                    // Closed work stores concrete captures in a struct. Execution
                    // belongs to its authenticated thunk, not that environment.
                    && Map.tryFind target callExecutions = Some Direct
                    && mutablePlace left
                    && (failureType.IsNone || failureType = Some scope.Arguments.Head)
                    && (Map.tryFind right.Type typeDefinitions
                        |> Option.exists (fun environment ->
                            environment.Fields
                            |> List.map (fun field -> field.FieldId, field.Type)
                            |> (=) (captures |> List.map (fun (field, capture) -> field, capture.Type))))
                    && (Map.tryFind target callSignatures
                        |> Option.exists (fun (modes, types, result, failure) ->
                            modes = (captures
                                     |> List.map (fun (_, capture) ->
                                         match capture.Kind with
                                         | HirPass(_, mode, _, _, _) -> mode
                                         | _ -> Look))
                            && types = (captures |> List.map (fun (_, capture) -> capture.Type))
                            && result = resultType
                            && failure = failureType))
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () ->
                        captures
                        |> List.mapi (fun index (_, capture) ->
                            match capture.Kind with
                            | HirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && (mode = Take || not retires)
                                && (not retires
                                    || match passed.Kind with
                                       | HirLocal _ -> true
                                       | _ -> singleFieldOwner passed)
                                && (mode <> Change || mutablePlaceOrScopedCallable passed)
                                ->
                                verifyPassed mode capture.Type passed
                            | _ -> Error "HIR058 invalid Scope.Spawn capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | _ -> Error "HIR058 invalid Scope.Spawn"
            | HirBinary(left, HirSmallListDrain, right) ->
                match Map.tryFind left.Type typeDefinitions, right.Kind with
                | Some { Kind = HirSmallList(payload, _, _) }, HirCall(target, None, None, captures) when
                    expression.Type = builtins.Unit
                    && right.Type = builtins.Unit
                    && mutablePlace left
                    && (Map.tryFind target callSignatures
                        |> Option.exists (fun (modes, types, result, failure) ->
                            modes = (captures
                                     |> List.map (fun capture ->
                                         match capture.Kind with
                                         | HirPass(_, mode, _, _, _) -> mode
                                         | _ -> Look))
                                    @ [ Take ]
                            && types = (captures |> List.map _.Type) @ [ payload ]
                            && result = builtins.Unit
                            && failure.IsNone
                            && drainBodySafe Set.empty target))
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () ->
                        captures
                        |> List.mapi (fun position capture ->
                            match capture.Kind with
                            | HirPass(index, mode, false, None, value) when
                                index = position
                                && capture.Type = value.Type
                                && (mode <> Change || mutablePlace value)
                                && (mode <> Take || dispositionCopy capture.Type)
                                ->
                                verifyExpression locals value
                            | _ -> Error "HIR058 invalid SmallList.Drain capture")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok()))
                | _ -> Error "HIR058 invalid SmallList.Drain"
            | HirBinary(left, HirSmallListRemove, right) ->
                let payload =
                    match Map.tryFind left.Type typeDefinitions with
                    | Some { Kind = HirSmallList(payload, _, _) } -> Some payload
                    | Some { Kind = HirSmallListIterator representation } ->
                        match Map.tryFind representation typeDefinitions with
                        | Some { Kind = HirSmallList(payload, _, _) } -> Some payload
                        | _ -> None
                    | _ -> None

                match payload with
                | Some payload when
                    right.Type = builtins.USize
                    && mutablePlace left
                    && validOptionApplication payload expression.Type
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR058 invalid SmallList.Remove"
            | HirBinary(left, HirStringGetByteChecked, right) ->
                if
                    left.Type = builtins.StringView
                    && right.Type = builtins.USize
                    && validOptionApplication builtins.U8 expression.Type
                then
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                else
                    Error "HIR057 invalid StringView checked byte access"
            | HirBinary(left, (HirSpanFromRaw evidence | HirMutableSpanFromRaw evidence as operation), right) when
                validUnsafeEvidence expression evidence
                ->
                match Map.tryFind left.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some source, Some result when
                    right.Type = builtins.USize
                    && (match operation, source.Kind, result.Kind with
                        | HirSpanFromRaw _, HirRawPointer(ReadPointer, payload), HirSpan viewed
                        | HirMutableSpanFromRaw _, HirRawPointer(MutablePointer, payload), HirMutableSpan viewed ->
                            payload = viewed
                        | _ -> false)
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR083 invalid raw span reconstruction"
            | HirBinary(_, (HirSpanFromRaw _ | HirMutableSpanFromRaw _), _) ->
                Error "HIR083 unsafe evidence does not authenticate this raw span reconstruction site"
            | HirBinary(left, (HirSpanPrefix | HirSpanSuffix), right) ->
                match Map.tryFind left.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirSpan payload }, Some { Kind = HirSpan result }
                | Some { Kind = HirMutableSpan payload }, Some { Kind = HirMutableSpan result } when
                    payload = result && right.Type = builtins.USize
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR055 invalid Span partition"
            | HirBinary(left, (HirSpanSlice | HirMutableSpanSlice as operation), right) ->
                let applicationPayload identity typeId =
                    match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                    | Some template, Some application when
                        application.TemplateTypeId = template && application.Arguments.Length = 1
                        ->
                        Some application.Arguments.Head
                    | _ -> None

                let admitted =
                    match
                        operation,
                        Map.tryFind left.Type typeDefinitions |> Option.map _.Kind,
                        Map.tryFind expression.Type typeDefinitions |> Option.map _.Kind,
                        applicationPayload RangeType right.Type
                    with
                    | HirSpanSlice, Some(HirSpan payload), Some(HirSpan result), Some boundPayload
                    | HirMutableSpanSlice, Some(HirMutableSpan payload), Some(HirMutableSpan result), Some boundPayload ->
                        payload = result && boundPayload = builtins.USize
                    | _ -> false

                if admitted then
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                else
                    Error "HIR055 invalid span slice"
            | HirBinary(left, HirMutableSpanSplitAt, right) ->
                match Map.tryFind left.Type typeDefinitions, Map.tryFind expression.Type typeDefinitions with
                | Some { Kind = HirMutableSpan _ }, Some { Kind = HirTuple [ first; second ] } when
                    first = left.Type
                    && second = left.Type
                    && right.Type = builtins.USize
                    && (match left.Kind with
                        | HirLocal _ -> true
                        | _ -> mutablePlace left)
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR055 invalid MutableSpan.SplitAtMut"
            | HirBinary(left, HirMutableSpanGetDisjointMut, right) ->
                match Map.tryFind expression.Type fixedArrays, Map.tryFind right.Type fixedArrays with
                | Some result, Some indices when
                    result.Length = indices.Length && indices.ElementTypeId = builtins.USize
                    ->
                    match Map.tryFind result.ElementTypeId typeDefinitions with
                    | Some { Kind = HirMutView payload } ->
                        let validSource =
                            match left.Kind with
                            | HirTransfer(true, _, source) ->
                                Map.tryFind source.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = HirMutableSpan payload)
                            | _ ->
                                Map.tryFind left.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = HirMutableSpan payload)
                                && mutablePlace left

                        if validSource then
                            verifyExpression locals left
                            |> Result.bind (fun () -> verifyExpression locals right)
                        else
                            Error "HIR055 invalid MutableSpan.GetDisjointMut"
                    | _ -> Error "HIR055 invalid MutableSpan.GetDisjointMut"
                | _ -> Error "HIR055 invalid MutableSpan.GetDisjointMut"
            | HirBinary(left, HirFixedArrayIndex, right) ->
                let receiverKind = Map.tryFind left.Type typeDefinitions |> Option.map _.Kind

                let arrayType =
                    match receiverKind with
                    | Some(HirView payload | HirMutView payload) -> payload
                    | _ -> left.Type

                let element =
                    match Map.tryFind arrayType typeDefinitions |> Option.map _.Kind with
                    | Some(HirSpan payload) -> Some(payload, false)
                    | Some(HirMutableSpan payload) -> Some(payload, true)
                    | _ ->
                        Map.tryFind arrayType fixedArrays
                        |> Option.map (fun array ->
                            array.ElementTypeId,
                            (receiverKind = Some(HirMutView arrayType)
                             || (receiverKind <> Some(HirView arrayType) && mutablePlace left)))

                match element with
                | Some(payload, writable) when right.Type = builtins.USize ->
                    let validResult =
                        if
                            Map.tryFind expression.Type typeDefinitions
                            |> Option.exists (fun definition -> definition.Kind = HirMutView payload)
                        then
                            writable
                        elif
                            Map.tryFind expression.Type typeDefinitions
                            |> Option.exists (fun definition -> definition.Kind = HirView payload)
                        then
                            // MIR materializes a computed array in its statement frame
                            // before authenticating this shared element place.
                            true
                        else
                            dispositionCopy payload && expression.Type = payload

                    if validResult then
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    else
                        Error "HIR058 invalid element index result"
                | _ -> Error "HIR058 invalid element index"
            | HirBinary(left, HirFixedArrayIntoIter, right) ->
                match Map.tryFind left.Type fixedArrays, Map.tryFind expression.Type typeDefinitions with
                | Some array, Some { Kind = HirSmallListIterator representation } ->
                    match Map.tryFind representation typeDefinitions with
                    | Some { Kind = HirSmallList(payload, storage, capacity) } when
                        payload = array.ElementTypeId
                        && storage = array.TypeId
                        && capacity = array.Length
                        && right.Type = builtins.USize
                        ->
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                    | _ -> Error "HIR058 invalid fixed-array IntoIter representation"
                | _ -> Error "HIR058 invalid fixed-array IntoIter"
            | HirBinary(left, operation, right) when
                operation = HirSpanGetChecked
                || operation = HirMutableSpanGetChecked
                || operation = HirMutableSpanGetMutChecked
                || operation = HirFixedArrayGetChecked
                || operation = HirFixedArrayGetMutChecked
                || operation = HirListGetChecked
                ->
                let expectedPayload =
                    match Map.tryFind left.Type typeDefinitions, operation with
                    | Some { Kind = HirSpan payload }, HirSpanGetChecked
                    | Some { Kind = HirMutableSpan payload }, HirMutableSpanGetChecked ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                        |> Option.map _.TypeId
                    | Some { Kind = HirList payload }, HirListGetChecked ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                        |> Option.map _.TypeId
                    | Some { Kind = HirOwnedArray payload }, HirListGetChecked ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                        |> Option.map _.TypeId
                    | Some { Kind = HirMutableSpan payload }, HirMutableSpanGetMutChecked ->
                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                        |> Option.map _.TypeId
                    | None, HirFixedArrayGetChecked when fixedArrays.ContainsKey left.Type ->
                        let payload = fixedArrays[left.Type].ElementTypeId

                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirView payload)
                        |> Option.map _.TypeId
                    | None, HirFixedArrayGetMutChecked when fixedArrays.ContainsKey left.Type ->
                        let payload = fixedArrays[left.Type].ElementTypeId

                        typeDefinitions
                        |> Map.values
                        |> Seq.tryFind (fun definition -> definition.Kind = HirMutView payload)
                        |> Option.map _.TypeId
                    | _ -> None

                match expectedPayload with
                | Some payload when
                    right.Type = builtins.USize
                    && validOptionApplication payload expression.Type
                    && (operation <> HirFixedArrayGetMutChecked
                        || (placeRoot left
                            |> Option.bind (fun local -> Map.tryFind local locals)
                            |> Option.exists snd))
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR055 invalid Span checked access"
            | HirBinary(left, HirListAddReserved, right) ->
                match Map.tryFind left.Type typeDefinitions, right.Kind with
                | Some { Kind = HirList payload }, HirPass(0, Take, _, _, passed) when
                    right.Type = payload
                    && passed.Type = payload
                    && expression.Type = builtins.Unit
                    && (placeRoot left
                        |> Option.bind (fun local -> Map.tryFind local locals)
                        |> Option.exists snd)
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals passed)
                | _ -> Error "HIR056 invalid List.AddReserved"
            | HirBinary(left, ((HirViewSet | HirViewReplace) as operation), right) ->
                match Map.tryFind left.Type typeDefinitions, right.Kind with
                | Some { Kind = HirMutView payload }, HirPass(0, Take, retires, _, passed) when
                    right.Type = payload
                    && passed.Type = payload
                    && (not retires
                        || (match passed.Kind with
                            | HirLocal _ -> true
                            | _ -> singleFieldOwner passed))
                    && ((operation = HirViewReplace && expression.Type = payload)
                        || (operation = HirViewSet
                            && expression.Type = builtins.Unit
                            && HirTypes.canImplicitlyRetireWithFacts
                                (builtins, fixedArrays, typeDefinitions)
                                dispositionCopy
                                payload))
                    ->
                    // A token held behind the MutView of a BA10 exclusive alias (a token
                    // bound through a nested pattern over a field) is written in place: the
                    // update reads no token value out of the view (FR1 C9).
                    verifyObserved left |> Result.bind (fun () -> verifyPassed Take payload passed)
                | _ -> Error "HIR060 invalid authenticated view update"
            | HirBinary(left, HirPointerWrite, right) ->
                match Map.tryFind left.Type typeDefinitions with
                | Some { Kind = HirRawPointer(MutablePointer, payload) } when
                    right.Type = payload && expression.Type = builtins.Unit
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR060 invalid raw pointer write"
            | HirBinary(left, HirPointerOffset, right) ->
                match Map.tryFind left.Type typeDefinitions with
                | Some { Kind = HirRawPointer((ReadPointer | MutablePointer), _) } when
                    right.Type = builtins.USize && expression.Type = left.Type
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR060 invalid raw pointer offset"
            | HirBinary(_, (HirAnd | HirOr), _) -> verifyCondition locals expression |> Result.map ignore
            | HirBinary(left, HirRangeContains, right) ->
                let applicationPayload identity typeId =
                    match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                    | Some template, Some application when
                        application.TemplateTypeId = template && application.Arguments.Length = 1
                        ->
                        Some application.Arguments.Head
                    | _ -> None

                let payload =
                    applicationPayload RangeType left.Type
                    |> Option.orElseWith (fun () -> applicationPayload RangeInclusiveType left.Type)

                match payload with
                | Some payload when
                    (IntegerConversion.admitted builtins payload).IsSome
                    && right.Type = payload
                    && expression.Type = builtins.Bool
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR080 invalid range Contains"
            | HirBinary(left, HirRangeIterStepBy, right) ->
                let applicationPayload identity typeId =
                    match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                    | Some template, Some application when
                        application.TemplateTypeId = template && application.Arguments.Length = 1
                        ->
                        Some application.Arguments.Head
                    | _ -> None

                match applicationPayload RangeIterType left.Type with
                | Some payload when
                    (IntegerConversion.admitted builtins payload).IsSome
                    && right.Type = builtins.USize
                    && expression.Type = left.Type
                    ->
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                | _ -> Error "HIR080 invalid range StepBy"
            | HirBinary(left, operation, right) ->
                let integer typeId =
                    (IntegerConversion.admitted builtins typeId).IsSome

                let arithmetic =
                    match operation with
                    | HirAdd
                    | HirSubtract
                    | HirMultiply
                    | HirDivide
                    | HirRemainder
                    | HirBitAnd
                    | HirBitOr
                    | HirBitXor -> true
                    | _ -> false

                let shift = operation = HirShiftLeft || operation = HirShiftRight

                if shift then
                    if
                        not (integer left.Type)
                        || right.Type <> builtins.U32
                        || expression.Type <> left.Type
                    then
                        Error "HIR007 invalid binary operation"
                    else
                        verifyExpression locals left
                        |> Result.bind (fun () -> verifyExpression locals right)
                elif
                    (operation = HirBitAnd || operation = HirBitOr || operation = HirBitXor)
                    && left.Type = right.Type
                    && expression.Type = left.Type
                    && flagsType left.Type
                then
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                elif
                    (operation = HirEqual || operation = HirNotEqual)
                    && left.Type = right.Type
                    && expression.Type = builtins.Bool
                    && tagOnly left.Type
                then
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
                elif
                    left.Type <> right.Type
                    || (arithmetic && (not (integer left.Type) || expression.Type <> left.Type))
                    || (not arithmetic
                        && (expression.Type <> builtins.Bool
                            || (not (integer left.Type)
                                && not (FloatOperation.isFloat builtins left.Type)
                                && left.Type <> builtins.Bool
                                && left.Type <> builtins.Rune)))
                then
                    Error "HIR007 invalid binary operation"
                else
                    verifyExpression locals left
                    |> Result.bind (fun () -> verifyExpression locals right)
            | HirProduct(typeId, _) when
                Map.tryFind RangeIterType program.AuthenticatedTypes
                |> Option.exists (fun template ->
                    Map.tryFind typeId applications
                    |> Option.exists (fun application ->
                        application.TemplateTypeId = template && application.Arguments.Length = 1))
                ->
                Error "HIR009 invalid product type"
            | HirProduct(typeId, values) when typeId = expression.Type ->
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = HirOpaque _ } when not (opaqueAccessAllowed typeId) ->
                    Error "HIR009 opaque product construction is module-owned"
                | Some _ when sealedExternal typeId -> Error "HIR190 sealed product construction is module-owned"
                | Some definition when
                    (definition.Kind = HirStruct
                     || definition.Kind = HirViewStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | _ -> false)
                     || (match definition.Kind with
                         | HirOpaque _ -> true
                         | _ -> false))
                    && definition.Fields.Length = values.Length
                    && (values |> List.map fst |> Set.ofList).Count = values.Length
                    ->
                    // HIR retains source evaluation order. Authenticate the
                    // complete field set by identity, not declaration position.
                    let fields =
                        definition.Fields
                        |> List.map (fun field -> field.FieldId, field.Type)
                        |> Map.ofList

                    values
                    |> List.map (fun (fieldId, value) ->
                        if Map.tryFind fieldId fields = Some value.Type then
                            verifyExpression locals value
                        else
                            Error "HIR008 invalid product field")
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                | _ -> Error "HIR009 invalid product type"
            | HirFixedArray values ->
                match Map.tryFind expression.Type fixedArrays with
                | Some array when
                    array.Length = KnownExtent(uint64 values.Length)
                    && values |> List.forall (fun value -> value.Type = array.ElementTypeId)
                    ->
                    values
                    |> List.map (verifyExpression locals)
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                | _ -> Error "HIR058 invalid fixed-array literal"
            | HirFixedArrayRepeat(value, length) ->
                match Map.tryFind expression.Type fixedArrays with
                | Some array when
                    array.Length = length
                    && value.Type = array.ElementTypeId
                    && dispositionCopy value.Type
                    ->
                    verifyExpression locals value
                | _ -> Error "HIR059 invalid fixed-array repeat literal"
            | HirField(receiver, field) ->
                let receiverDefinition = Map.tryFind receiver.Type typeDefinitions

                let operation =
                    if opaqueReceiverMode expression.Type = OpaqueMutView then
                        AccessChange
                    else
                        AccessLook

                match projectedFieldSlotWithFacts context receiver.Type field with
                | Some(projectedOwner, fieldType) when
                    (match Map.tryFind projectedOwner typeDefinitions with
                     | Some { Kind = HirOpaque _ } ->
                         opaqueFieldAccessAllowed projectedOwner field (opaqueReceiverMode receiver.Type) operation
                     | Some definition when definition.Sealed && operation = AccessChange ->
                         not (sealedExternal projectedOwner)
                         || (importedBody
                             && importedOpaqueOperationAllowed
                                 projectedOwner
                                 field
                                 (opaqueReceiverMode receiver.Type)
                                 operation)
                     | _ -> true)
                    ->
                    let expectedType =
                        if
                            dispositionCopy fieldType
                            || (match Map.tryFind fieldType typeDefinitions |> Option.map _.Kind with
                                | Some(HirView _)
                                | Some(HirMutView _)
                                | Some(HirMutableSpan _) -> true
                                | _ -> false)
                        then
                            Some fieldType
                        else
                            match receiverDefinition with
                            | Some { Kind = HirView _ } ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = HirView fieldType)
                                |> Option.map _.TypeId
                            | Some { Kind = HirMutView _ } ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = HirMutView fieldType)
                                |> Option.map _.TypeId
                            | _ -> Some fieldType

                    let directBorrow =
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirView payload -> payload = fieldType
                            | HirMutView payload -> payload = fieldType && mutablePlace receiver
                            | _ -> false)

                    // The binder's callable coercion retypes a projected callable field to
                    // the contract it is passed as (as it does a local and a call result).
                    if
                        expectedType = Some expression.Type
                        || directBorrow
                        || expectedType |> Option.exists (callableTypeSatisfies expression.Type)
                    then
                        verifyExpression locals receiver
                    else
                        Error "HIR010 invalid field projection"
                | _ -> Error "HIR010 invalid field projection"
            | HirSumCase(typeId, caseId, payload) when typeId = expression.Type ->
                if sealedExternal typeId then
                    let templateTypeId = Map.tryFind typeId applications |> Option.map _.TemplateTypeId

                    Error(
                        sprintf
                            "HIR190 sealed sum construction is module-owned type=%A template=%A templateOwned=%b localGeneric=%b imported=%b app=%b"
                            typeId
                            templateTypeId
                            (templateTypeId |> Option.exists context.SealedOwnedTypes.Contains)
                            localGenericBody
                            importedBody
                            (Map.containsKey typeId applications)
                    )
                else
                    match Map.tryFind caseId cases with
                    | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                        List.zip case.Fields payload
                        |> List.map (fun (field, value) ->
                            if field.Type <> value.Type then
                                Error "HIR015 invalid case payload"
                            else
                                verifyExpression locals value)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "HIR016 invalid sum construction"
            | HirBlockValue(statements, tail) ->
                match verifyingBody with
                | None -> Error "HIR004 value block requires an enclosing body"
                | Some body ->
                    verifyStatementsWithFacts
                        expressionScope
                        body.ResultType
                        body.FailureType
                        locals
                        expressionScope.LoopDepth
                        statements
                    |> Result.bind (fun inner ->
                        if
                            sequenceDivergesWithFacts (HirTypes.isNeverWithFacts (program, typeDefinitions)) statements
                        then
                            Ok()
                        elif tail.Type <> expression.Type then
                            Error "HIR017 value block tail has the wrong type"
                        else
                            verifyExpression inner tail)
            | HirMatch(subject, subjectLocal, arms, resultLocal) when
                subjectLocal <> resultLocal
                && not (isBox subject.Type)
                && boxJoinAdmitted expression (arms |> List.map _.Value)
                && not (Map.containsKey subjectLocal locals)
                && not (Map.containsKey resultLocal locals)
                ->
                // A match lowers its last failed test to an unreachable edge, so a scalar
                // match's unconditioned arms must cover the whole domain, as the binder
                // proved for source. The re-proof calls the binder's coverage owner.
                let scalarCoverage () =
                    let space = PatternCoverage.scalarSpace builtins

                    let rows =
                        arms
                        |> List.filter (fun arm -> arm.Condition.IsNone)
                        |> List.map (fun arm -> HirPattern.coverage arm.Pattern)

                    match space subject.Type with
                    | ScalarSpace _ when (PatternCoverage.missing ignore space subject.Type rows).IsSome ->
                        Error "HIR085 scalar match does not cover its subject domain"
                    | _ -> Ok()

                // A type-ascribed arm's selection is re-proved from its pattern: the whole
                // (viewed) subject bound by name, or the failure-set member case carrying it.
                let selectionAdmitted (arm: HirMatchArm) =
                    let patternSubjectType =
                        match Map.tryFind subject.Type typeDefinitions |> Option.map _.Kind with
                        | Some(HirView payload)
                        | Some(HirMutView payload) -> payload
                        | _ -> subject.Type

                    match arm.Selection, arm.Pattern with
                    | None, _ -> true
                    | Some selected, HirBinding _ -> selected = patternSubjectType
                    | Some selected, HirCasePattern(owner, caseId, [ HirBinding _ ]) ->
                        owner = patternSubjectType
                        && (match Map.tryFind owner typeDefinitions |> Option.map _.Kind with
                            | Some(HirFailureSet members) -> List.contains selected members
                            | _ -> false)
                        && (match Map.tryFind caseId cases with
                            | Some(caseOwner, case) ->
                                caseOwner = owner && (case.Fields |> List.map _.Type) = [ selected ]
                            | None -> false)
                    | Some _, _ -> false

                verifyExpression locals subject
                |> Result.bind scalarCoverage
                |> Result.bind (fun () ->
                    arms
                    |> List.map (fun arm ->
                        if
                            not (validOrigin arm.Origin)
                            || (arm.Value.Type <> expression.Type
                                && Map.tryFind NeverType program.AuthenticatedTypes <> Some arm.Value.Type)
                        then
                            Error "HIR017 invalid match arm"
                        elif not (selectionAdmitted arm) then
                            Error "HIR087 type-ascribed arm selection does not match its pattern"
                        else
                            verifyPattern subject.Type locals arm.Pattern
                            |> Result.bind (fun armLocals ->
                                match arm.Condition with
                                | Some condition when condition.Type = builtins.Bool ->
                                    if not (negatedPatternLocalsInExpression condition |> List.distinct).IsEmpty then
                                        Error "HIR019 negated is bindings require a standalone if without else"
                                    else
                                        verifyCondition armLocals condition
                                | Some _ -> Error "HIR018 invalid match condition"
                                | None -> Ok armLocals)
                            |> Result.bind (fun resultLocals -> verifyExpression resultLocals arm.Value))
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok()))
            | HirIs(subject, subjectLocal, pattern, resultLocal, _) when
                expression.Type = builtins.Bool
                && not (isBox subject.Type)
                && subjectLocal <> resultLocal
                && not (Map.containsKey subjectLocal locals)
                && not (Map.containsKey resultLocal locals)
                ->
                verifyExpression locals subject
                |> Result.bind (fun () ->
                    verifyPattern subject.Type locals pattern
                    |> Result.bind (fun patternLocals ->
                        if patternLocals.Count = locals.Count then
                            Ok()
                        else
                            Error "HIR019 is pattern introduces binding"))
            | HirFail(local, value, failureType, failure) when not (Map.containsKey local locals) ->
                verifyExpression locals value
                |> Result.bind (fun () ->
                    match failure with
                    | HirCapture when failureType = value.Type -> Ok()
                    | HirPropagate conversion when validConversion value.Type failureType conversion -> Ok()
                    | _ -> Error "HIR029 invalid failure conversion")
            | HirCatch(value, errorLocal, handler, resultLocal) when
                errorLocal <> resultLocal
                && boxJoinAdmitted expression [ handler ]
                && not (Map.containsKey errorLocal locals)
                && not (Map.containsKey resultLocal locals)
                ->
                match capturedFailure value with
                | Some failureType when
                    value.Type = expression.Type
                    && (handler.Type = expression.Type
                        || Map.tryFind NeverType program.AuthenticatedTypes = Some handler.Type)
                    ->
                    verifyExpression locals value
                    |> Result.bind (fun () -> verifyExpression (Map.add errorLocal (failureType, false) locals) handler)
                | _ -> Error "HIR030 catch requires one captured failure edge"
            | HirAttempt(value, okCase, errorCase, resultLocal, errorLocal) when
                resultLocal <> errorLocal
                && not (Map.containsKey resultLocal locals)
                && not (Map.containsKey errorLocal locals)
                ->
                match capturedFailure value, Map.tryFind okCase cases, Map.tryFind errorCase cases with
                | Some failureType, Some(okOwner, ok), Some(errorOwner, error) when
                    okOwner = expression.Type
                    && errorOwner = expression.Type
                    && okCase <> errorCase
                    && (Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            validResultApplication expression.Type
                            && definition.Kind = HirUnion
                            && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList [ okCase; errorCase ]))
                    && ok.Fields.Length = 1
                    && error.Fields.Length = 1
                    && ok.Fields.Head.Type = value.Type
                    && error.Fields.Head.Type = failureType
                    ->
                    verifyExpression locals value
                | _ -> Error "HIR031 invalid attempt Result materialization"
            | HirTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) when
                not (Map.containsKey resultLocal locals)
                ->
                match
                    Map.tryFind okCase cases,
                    Map.tryFind errorCase cases,
                    Map.tryFind okField fields,
                    Map.tryFind errorField fields
                with
                | Some(owner, ok), Some(errorOwner, error), Some(okFieldOwner, okType), Some(errorFieldOwner, errorType) when
                    owner = value.Type
                    && errorOwner = value.Type
                    && okCase <> errorCase
                    && (Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            validResultApplication value.Type
                            && definition.Kind = HirUnion
                            && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList [ okCase; errorCase ]))
                    && okFieldOwner = value.Type
                    && errorFieldOwner = value.Type
                    && ok.Fields.Length = 1
                    && ok.Fields.Head.FieldId = okField
                    && ok.Fields.Head.Type = okType
                    && error.Fields.Length = 1
                    && error.Fields.Head.FieldId = errorField
                    && error.Fields.Head.Type = errorType
                    && okType = expression.Type
                    && failureType = errorType
                    && (match failure with
                        | HirCapture -> true
                        | HirPropagate conversion -> validSourceConversion errorType conversion)
                    ->
                    verifyExpression locals value
                | _ -> Error "HIR032 invalid try Result edge"
            | HirStructuredCallbackScope(primitiveTarget, operands) ->
                let parameterTypes =
                    match operands with
                    | [ capacity; body; { Kind = HirInterfaceMethodAddress(provider, _, _, [ payload ]) }; storage ] when
                        payload = body.Type
                        ->
                        [ capacity.Type; body.Type; provider; storage.Type ]
                    | _ -> []

                let validPrimitive =
                    hasConcurrencySignature
                        primitiveTarget
                        StructuredCallbackScope
                        [ Look; Take; Look; Look ]
                        parameterTypes
                        expression.Type
                        (Some builtins.AllocError)

                match operands with
                | [ capacity; body; discharge; storage ] when
                    validPrimitive
                    && capacity.Type = builtins.USize
                    && isAllocatorImplementation Set.empty storage.Type
                    ->
                    let verifyConsumed (operand: HirExpression) =
                        match operand.Kind with
                        | HirTransfer(true, None, ({ Kind = HirLocal _ } as local)) -> verifyExpression locals local
                        | _ -> Error "HIR078 invalid structured callback owner transfer"

                    [ verifyExpression locals capacity
                      verifyConsumed body
                      verifyExpression locals discharge
                      verifyExpression locals storage ]
                    |> List.fold (fun state next -> state |> Result.bind (fun () -> next)) (Ok())
                | _ -> Error "HIR078 invalid structured callback scope"
            | HirAtomicOperation(operation, plan, operands) ->
                let verifyOperands () =
                    operands
                    |> List.fold
                        (fun state operand ->
                            state
                            |> Result.bind (fun () ->
                                match operand.Kind with
                                | HirPass(_, mode, _, _, passed) -> verifyPassed mode operand.Type passed
                                | _ -> verifyExpression locals operand))
                        (Ok())

                let atomicPayload (receiver: HirExpression) =
                    let rec payload typeId =
                        Map.tryFind typeId typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirAtomic atomic -> Some atomic
                            | HirView atomic
                            | HirMutView atomic -> payload atomic
                            | _ -> None)

                    payload receiver.Type

                let orderValue expectedIdentity (order: HirExpression) =
                    let order =
                        match order.Kind with
                        | HirPass(_, _, _, _, passed) -> passed
                        | _ -> order

                    match
                        Map.tryFind expectedIdentity program.AuthenticatedTypes,
                        Map.tryFind order.Type typeDefinitions,
                        order.Kind
                    with
                    | Some expectedType, Some definition, HirSumCase(typeId, caseId, []) when
                        typeId = order.Type && order.Type = expectedType
                        ->
                        let index = definition.Cases |> List.tryFindIndex (_.CaseId >> (=) caseId)

                        match expectedIdentity, index with
                        | (LoadOrderType | StoreOrderType | RmwOrderType | CompareFailureOrderType), Some 0 ->
                            Some AtomicRelaxed
                        | (LoadOrderType | RmwOrderType | CompareFailureOrderType), Some 1 -> Some AtomicAcquire
                        | StoreOrderType, Some 1
                        | RmwOrderType, Some 2 -> Some AtomicRelease
                        | RmwOrderType, Some 3 -> Some AtomicAcquireRelease
                        | LoadOrderType, Some 2
                        | StoreOrderType, Some 2
                        | RmwOrderType, Some 4
                        | CompareFailureOrderType, Some 2 -> Some AtomicSequentiallyConsistent
                        | _ -> None
                    | _ -> None

                let authenticatedApplication identity typeId =
                    match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                    | Some templateTypeId, Some application -> application.TemplateTypeId = templateTypeId
                    | _ -> false

                let validShape =
                    match operation, operands with
                    | AtomicIsAlwaysLockFree, [] ->
                        expression.Type = builtins.Bool && plan = { Orders = []; ResultCases = None }
                    | AtomicCreate, [ initial ] ->
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Kind = HirAtomic initial.Type
                            && plan = { Orders = []; ResultCases = None })
                    | AtomicLoad, [ receiver; order ] ->
                        atomicPayload receiver = Some expression.Type
                        && plan.Orders = (orderValue LoadOrderType order |> Option.toList)
                        && plan.ResultCases.IsNone
                    | AtomicStore, [ receiver; desired; order ] ->
                        atomicPayload receiver = Some desired.Type
                        && expression.Type = builtins.Unit
                        && plan.Orders = (orderValue StoreOrderType order |> Option.toList)
                        && plan.ResultCases.IsNone
                    | (AtomicExchange | AtomicFetchAdd), [ receiver; desired; order ] ->
                        atomicPayload receiver = Some desired.Type
                        && expression.Type = desired.Type
                        && plan.Orders = (orderValue RmwOrderType order |> Option.toList)
                        && plan.ResultCases.IsNone
                        && (operation <> AtomicFetchAdd || desired.Type <> builtins.Bool)
                    | (AtomicCompareExchange | AtomicCompareExchangeWeak),
                      [ receiver; expected; desired; success; failure ] ->
                        atomicPayload receiver = Some expected.Type
                        && desired.Type = expected.Type
                        && authenticatedApplication
                            (if operation = AtomicCompareExchange then
                                 CompareExchangeType
                             else
                                 WeakCompareExchangeType)
                            expression.Type
                        && (match
                                orderValue RmwOrderType success,
                                orderValue CompareFailureOrderType failure,
                                plan.ResultCases,
                                Map.tryFind expression.Type typeDefinitions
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
                    verifyOperands ()
                else
                    Error "HIR056 invalid atomic operation"
            | HirFloatOperation(operation, operands) ->
                if
                    FloatOperation.valid
                        builtins
                        operation
                        expression.Type
                        (List.map (fun (operand: HirExpression) -> operand.Type) operands)
                then
                    operands
                    |> List.map (verifyExpression locals)
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok())
                else
                    Error "HIR007 invalid float operation"
            | HirIntegerNamed(operation, operands) ->
                let integer typeId =
                    (IntegerConversion.admitted builtins typeId).IsSome

                let signed typeId =
                    IntegerConversion.admitted builtins typeId |> Option.exists snd

                let width typeId =
                    IntegerConversion.admitted builtins typeId |> Option.map fst

                let hashState typeId =
                    Map.tryFind HashStateType program.AuthenticatedTypes = Some typeId

                let verifyOperands expected =
                    if operands.Length <> expected then
                        Error "HIR007 invalid binary operation"
                    else
                        operands
                        |> List.fold
                            (fun state operand -> state |> Result.bind (fun () -> verifyExpression locals operand))
                            (Ok())

                match operation, operands with
                | IntegerHashMix, [ state; bits ] when
                    hashState state.Type
                    && expression.Type = state.Type
                    && (integer bits.Type || tagOnly bits.Type)
                    ->
                    verifyOperands 2
                | IntegerHashSeed, [ bits ] when hashState expression.Type && bits.Type = builtins.U32 ->
                    verifyOperands 1
                | IntegerWrappingNeg, [ value ] when signed value.Type && expression.Type = value.Type ->
                    verifyOperands 1
                | (IntegerLeadingZeros | IntegerTrailingZeros | IntegerPopCount), [ value ] when
                    integer value.Type && expression.Type = builtins.U32
                    ->
                    verifyOperands 1
                | IntegerByteSwap, [ value ] when integer value.Type && expression.Type = value.Type -> verifyOperands 1
                | (IntegerToLittleEndianBytes | IntegerToBigEndianBytes), [ value ] ->
                    match width value.Type, Map.tryFind expression.Type context.FixedArrays with
                    | Some bits, Some array when
                        integer value.Type
                        && array.ElementTypeId = builtins.U8
                        && array.Length = KnownExtent(uint64 (bits / 8))
                        ->
                        verifyOperands 1
                    | _ -> Error "HIR007 invalid binary operation"
                | (IntegerFromLittleEndianBytes | IntegerFromBigEndianBytes), [ bytes ] ->
                    match width expression.Type, Map.tryFind bytes.Type context.FixedArrays with
                    | Some bits, Some array when
                        integer expression.Type
                        && array.ElementTypeId = builtins.U8
                        && array.Length = KnownExtent(uint64 (bits / 8))
                        ->
                        verifyOperands 1
                    | _ -> Error "HIR007 invalid binary operation"
                | (IntegerRotateLeft | IntegerRotateRight | IntegerCheckedShl), [ value; count ] when
                    integer value.Type && count.Type = builtins.U32
                    ->
                    match operation with
                    | IntegerCheckedShl when validOptionApplication value.Type expression.Type -> verifyOperands 2
                    | IntegerRotateLeft
                    | IntegerRotateRight when expression.Type = value.Type -> verifyOperands 2
                    | _ -> Error "HIR007 invalid binary operation"
                | (IntegerCheckedAdd | IntegerCheckedSub | IntegerCheckedMul | IntegerCheckedDiv), [ left; right ] when
                    integer left.Type
                    && left.Type = right.Type
                    && validOptionApplication left.Type expression.Type
                    ->
                    verifyOperands 2
                | (IntegerWrappingAdd | IntegerWrappingSub | IntegerWrappingMul | IntegerSaturatingAdd | IntegerSaturatingSub | IntegerSaturatingMul),
                  [ left; right ] when integer left.Type && left.Type = right.Type && expression.Type = left.Type ->
                    verifyOperands 2
                | _ -> Error "HIR007 invalid binary operation"
            | HirUnary((HirRangeIsEmpty | HirRangeTryLength | HirRangeIter | HirRangeIterNext | HirRangeIterRev as operation),
                       operand) ->
                let applicationPayload identity typeId =
                    match Map.tryFind identity program.AuthenticatedTypes, Map.tryFind typeId applications with
                    | Some template, Some application when
                        application.TemplateTypeId = template && application.Arguments.Length = 1
                        ->
                        Some application.Arguments.Head
                    | _ -> None

                let rangePayload typeId =
                    applicationPayload RangeType typeId
                    |> Option.orElseWith (fun () -> applicationPayload RangeInclusiveType typeId)

                let integer payload =
                    (IntegerConversion.admitted builtins payload).IsSome

                match
                    operation,
                    rangePayload operand.Type,
                    applicationPayload RangeIterType operand.Type,
                    applicationPayload RangeIterType expression.Type
                with
                | HirRangeIsEmpty, Some payload, _, _ when integer payload && expression.Type = builtins.Bool ->
                    verifyExpression locals operand
                | HirRangeTryLength, Some payload, _, _ when
                    integer payload && validOptionApplication builtins.USize expression.Type
                    ->
                    verifyExpression locals operand
                | HirRangeIter, Some payload, _, Some resultPayload when integer payload && payload = resultPayload ->
                    verifyExpression locals operand
                | HirRangeIterRev, Some payload, _, Some resultPayload when integer payload && payload = resultPayload ->
                    verifyExpression locals operand
                | HirRangeIterRev, None, Some payload, Some resultPayload when
                    integer payload && payload = resultPayload && operand.Type = expression.Type
                    ->
                    verifyExpression locals operand
                | HirRangeIterNext, None, Some payload, _ ->
                    match operand.Kind with
                    | HirLocal local when
                        Map.tryFind local locals |> Option.exists snd
                        && integer payload
                        && validOptionApplication payload expression.Type
                        ->
                        verifyExpression locals operand
                    | _ -> Error "HIR080 invalid range operation"
                | _ -> Error "HIR080 invalid range operation"
            | HirAwait(_, value) when
                value.Type = expression.Type
                && (match value.Kind with
                    | HirCall _
                    | HirCallableCall _
                    | HirInterfaceCall _ -> true
                    | _ -> false)
                ->
                verifyExpression locals value
            | _ -> Error $"HIR003 malformed expression {expression.Kind}"


    and borrowedPatternLocalsWithFacts (context: HirBodyVerificationContext) (verifyingBody: HirBody option) =
        match verifyingBody with
        | None -> Set.empty
        | Some body -> (context.BorrowedLocals body).Pattern

    and borrowedOwnershipLocalsWithFacts (context: HirBodyVerificationContext) (verifyingBody: HirBody option) =
        match verifyingBody with
        | None -> Set.empty
        | Some body -> (context.BorrowedLocals body).Ownership

    and verifyConditionWithFacts (expressionScope: HirExpressionScope) locals (condition: HirExpression) =
        let context = expressionScope.BodyContext
        let verifyingBody = expressionScope.VerifyingBody
        let facts = expressionScope.BodyFacts
        let builtins = context.Builtins
        let isBox = facts.IsBox
        let dispositionCopy = facts.DispositionCopy

        let isBorrowedType typeId =
            match Map.tryFind typeId context.TypeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ -> not (dispositionCopy typeId)

        let verifyCondition = verifyConditionWithFacts expressionScope
        let verifyExpression = verifyExpressionWithFacts expressionScope
        let verifyPattern = facts.VerifyPattern

        let rec subjectRoot (candidate: HirExpression) =
            match candidate with
            | { Kind = HirLocal local } -> Some local
            | { Kind = HirField(receiver, _) } -> subjectRoot receiver
            | { Kind = HirBinary(receiver, HirFixedArrayIndex, _) } -> subjectRoot receiver
            | { Kind = HirTransfer(false, _, nested) }
            | { Kind = HirPass(_, _, false, _, nested) }
            | { Kind = HirUnary(HirViewRead, nested) } -> subjectRoot nested
            | _ -> None

        let borrowedPatternLocals = borrowedPatternLocalsWithFacts context verifyingBody

        if condition.Type <> builtins.Bool then
            Error "HIR018 invalid condition type"
        else
            match condition.Kind with
            | HirBinary(left, HirAnd, right) ->
                verifyCondition locals left
                |> Result.bind (fun successLocals -> verifyCondition successLocals right)
            | HirBinary(left, HirOr, right) ->
                verifyCondition locals left
                |> Result.bind (fun _ -> verifyCondition locals right)
                |> Result.map (fun _ -> locals)
            | HirUnary(HirNot, operand) -> verifyCondition locals operand |> Result.map (fun _ -> locals)
            | HirIs(subject, subjectLocal, pattern, resultLocal, _) when
                not (isBox subject.Type)
                && subjectLocal <> resultLocal
                && not (Map.containsKey subjectLocal locals)
                && not (Map.containsKey resultLocal locals)
                ->
                let borrowedSubject =
                    isBorrowedType subject.Type
                    && subjectRoot subject |> Option.exists borrowedPatternLocals.Contains

                if patternHasTake pattern && borrowedSubject then
                    Error "HIR032 explicit pattern take requires an owned scrutinee"
                else
                    verifyExpression locals subject
                    |> Result.bind (fun () -> verifyPattern subject.Type locals pattern)
            | _ -> verifyExpression locals condition |> Result.map (fun () -> locals)


    and verifyStatementsWithFacts
        (expressionScope: HirExpressionScope)
        (resultType: TypeId)
        (failureType: TypeId option)
        (locals: Map<LocalId, TypeId * bool>)
        (loopDepth: int)
        (statements: HirStatement list)
        =
        let context = expressionScope.BodyContext
        let verifyingBody = expressionScope.VerifyingBody
        let activeAssociatedSubstitutions = context.ActiveAssociatedSubstitutions
        let applicationTemplates = context.ApplicationTemplates
        let applications = context.Applications
        let applicationsByKey = context.ApplicationsByKey
        let associatedSlots = context.AssociatedSlots
        let bodiesById = context.BodiesById
        let builtins = context.Builtins
        let callableTypesById = context.CallableTypesById
        let callableTypesByShape = context.CallableTypesByShape
        let constructors = context.Constructors
        let declaredTypeDefinitions = context.DeclaredTypeDefinitions
        let fixedArrays = context.FixedArrays
        let fixedArraysByKey = context.FixedArraysByKey
        let functionApplicationsById = context.FunctionApplicationsById
        let importedFunctionsById = context.ImportedFunctionsById
        let program = context.Program
        let tupleTypesById = context.TupleTypesById
        let tupleTypesByShape = context.TupleTypesByShape
        let typeDefinitions = context.TypeDefinitions

        let effectiveBody =
            HirCallContracts.effectiveBodyWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let emptyCaseUpdateType = HirTypes.emptyCaseUpdateTypeWithFacts (typeDefinitions)

        let importedCleanup =
            HirCallContracts.importedCleanupWithFacts (builtins, importedFunctionsById)

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)

        let isMustDrop =
            HirTypes.isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)

        let isCopy =
            HirTypes.dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, context.CopyBoundTypes)

        let canImplicitlyRetire =
            HirTypes.canImplicitlyRetireWithFacts (builtins, fixedArrays, typeDefinitions) isCopy

        let retiresLocal = retiresLocalWithFacts (context)
        let validOrigin = HirCallContracts.validOrigin

        let isNeverType typeId =
            HirTypes.isNeverWithFacts (program, typeDefinitions) typeId

        let sequenceDiverges = sequenceDivergesWithFacts isNeverType

        let nestedScope =
            { expressionScope with
                LoopDepth = loopDepth }

        let verifyCondition = verifyConditionWithFacts nestedScope
        let verifyExpression = verifyExpressionWithFacts nestedScope
        let verifyStatements = verifyStatementsWithFacts nestedScope

        let rec containsLocalIn (locals: Map<LocalId, TypeId * bool>) (expression: HirExpression) =
            let any values =
                values |> List.exists (containsLocalIn locals)

            match expression.Kind with
            | HirLocal local -> Map.tryFind local locals |> Option.exists (fun (typeId, _) -> isMustDrop typeId)
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirSumCase(_, _, values) -> any values
            | HirTransfer(true, _, _)
            | HirPass(_, Take, true, _, _) -> false
            | HirTransfer(_, _, value)
            | HirOpaquePack(_, value)
            | HirErasedPack(_, _, value)
            | HirPass(_, _, _, _, value)
            | HirUnary(_, value)
            | HirField(value, _)
            | HirIs(value, _, _, _, _) -> containsLocalIn locals value
            | HirBinary(left, _, right) -> containsLocalIn locals left || containsLocalIn locals right
            | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> any
            | HirProduct(_, fields) -> fields |> List.exists (snd >> containsLocalIn locals)
            | HirFixedArray values -> values |> List.exists (containsLocalIn locals)
            | HirFixedArrayRepeat(value, _) -> containsLocalIn locals value
            | HirMatch(subject, _, arms, _) ->
                containsLocalIn locals subject
                || (arms
                    |> List.exists (fun arm ->
                        (arm.Condition |> Option.exists (containsLocalIn locals))
                        || containsLocalIn locals arm.Value))
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> containsLocalIn locals value
            | HirCatch(value, _, handler, _) -> containsLocalIn locals value || containsLocalIn locals handler
            | HirAwait(_, value) -> containsLocalIn locals value
            | HirBlockValue(_, tail) -> containsLocalIn locals tail
            | _ -> false

        let rec fieldRoot (expression: HirExpression) =
            match expression.Kind with
            | HirLocal local -> Some local
            | HirField(receiver, _) -> fieldRoot receiver
            | _ -> None

        let fieldStorageType (expression: HirExpression) =
            match expression.Kind with
            | HirField(receiver, field) -> projectedFieldSlotWithFacts context receiver.Type field |> Option.map snd
            | _ -> None

        let importedOpaqueChangeAllowed owner field mode =
            match verifyingBody with
            | None -> false
            | Some body ->
                let access =
                    Map.tryFind body.FunctionId context.OpaqueAccessRows
                    |> Option.orElseWith (fun () ->
                        Map.tryFind body.FunctionId functionApplicationsById
                        |> Option.bind (fun application ->
                            Map.tryFind application.TemplateFunctionId context.OpaqueAccessRows))

                access
                |> Option.exists (fun access ->
                    access.Operations.Contains(owner, field, mode, AccessChange)
                    || (Map.tryFind owner context.Applications
                        |> Option.exists (fun application ->
                            access.Operations
                            |> Set.exists (fun (sourceOwner, sourceField, sourceMode, operation) ->
                                operation = AccessChange
                                && sourceMode = mode
                                && sourceOwner = application.TemplateTypeId
                                && (sourceField = field
                                    || application.FieldIds
                                       |> List.exists (fun (candidate, concrete) ->
                                           candidate = sourceField && concrete = field))))))

        let externalOpaqueField (expression: HirExpression) =
            match expression.Kind with
            | HirField(receiver, field) ->
                let opaqueReceiverMode typeId =
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirView _ } -> OpaqueView
                    | Some { Kind = HirMutView _ } -> OpaqueMutView
                    | _ -> OpaqueDirect

                let owner =
                    Map.tryFind receiver.Type typeDefinitions
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | HirView payload
                        | HirMutView payload -> Some payload
                        | HirStruct
                        | HirViewStruct
                        | HirTuple _
                        | HirOpaque _ -> Some receiver.Type
                        | _ -> None)

                owner
                |> Option.exists (fun owner ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirOpaque _ ->
                            not definition.ModuleOwned
                            && not (importedOpaqueChangeAllowed owner field (opaqueReceiverMode receiver.Type))
                        | _ -> false))
            | _ -> false

        let externalSealedField (expression: HirExpression) =
            match expression.Kind with
            | HirField(receiver, _) ->
                let owner =
                    Map.tryFind receiver.Type typeDefinitions
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | HirView payload
                        | HirMutView payload -> Some payload
                        | HirStruct
                        | HirViewStruct
                        | HirTuple _
                        | HirOpaque _ -> Some receiver.Type
                        | _ -> None)

                owner
                |> Option.bind (fun owner -> Map.tryFind owner typeDefinitions)
                |> Option.exists (fun definition -> definition.Sealed && not definition.ModuleOwned)
            | _ -> false

        // One statement in the current scope: the scope after it.
        let verifyStatement (locals: Map<LocalId, TypeId * bool>) statement =
            let containsLocal = containsLocalIn locals

            match statement with
            | HirLocalDeclaration(_, _, { Kind = HirLocal _; Type = type' }, origin) when
                validOrigin origin && isBox type'
                ->
                Error "HIR043 Box owner requires fresh provenance"
            | HirLocalDeclaration(_, _, value, origin) when validOrigin origin && isMustDrop value.Type ->
                Error "HIR044 MustDrop owner requires use provenance"
            | HirLocalDeclaration(local, false, ({ Kind = HirScratchAllocator(owner, _) } as value), origin) when
                validOrigin origin && local = owner && not (Map.containsKey local locals)
                ->
                verifyExpression locals value
                |> Result.map (fun () -> Map.add local (value.Type, false) locals)
            | HirLocalDeclaration(local, mutable', value, origin) when
                validOrigin origin
                && value.Type <> builtins.Allocator
                && not (Map.containsKey local locals)
                ->
                verifyExpression locals value
                |> Result.map (fun () -> Map.add local (value.Type, mutable') locals)
            // A MustDrop place is assigned only when the value retires it, or when it is a lent
            // Change parameter the body restores after moving it out (GC4, A41); the ownership
            // pass requires the parameter to be moved out at that point.
            | HirAssignment(local, value, origin) when
                validOrigin origin
                && isMustDrop value.Type
                && (retiresLocal local value
                    || (verifyingBody
                        |> Option.exists (fun body ->
                            body.Parameters
                            |> List.exists (fun parameter -> parameter.LocalId = local && parameter.Mode = Change))))
                && (Map.tryFind local locals
                    |> Option.exists (fun (type', mutable') -> mutable' && type' = value.Type))
                ->
                verifyExpression locals value |> Result.map (fun () -> locals)
            | HirAssignment(_, value, origin) when validOrigin origin && isMustDrop value.Type ->
                Error "HIR044 MustDrop owner cannot be assigned"
            | HirAssignment(local, value, origin) when
                validOrigin origin
                && value.Type <> builtins.Allocator
                && (Map.tryFind local locals
                    |> Option.exists (fun (type', mutable') -> mutable' && type' = value.Type))
                ->
                verifyExpression locals value |> Result.map (fun () -> locals)
            | HirFieldAssignment(({ Kind = HirBinary(_, HirFixedArrayIndex, _) } as target), value, origin) when
                validOrigin origin
                && value.Type <> builtins.Allocator
                && canImplicitlyRetire value.Type
                && (Map.tryFind target.Type typeDefinitions
                    |> Option.exists (fun definition -> definition.Kind = HirMutView value.Type))
                ->
                verifyExpression locals target
                |> Result.bind (fun () -> verifyExpression locals value)
                |> Result.map (fun () -> locals)
            | HirFieldAssignment(target, value, origin) when
                validOrigin origin
                && (match target.Kind with
                    | HirField _ -> true
                    | _ -> false)
                && not (externalOpaqueField target)
                && not (externalSealedField target)
                && fieldStorageType target = Some value.Type
                && value.Type <> builtins.Allocator
                && (canImplicitlyRetire value.Type || emptyCaseUpdateType value.Type)
                && (let rec writesThroughMutView (expression: HirExpression) =
                        match expression.Kind with
                        | HirField(receiver, _) ->
                            match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                            | Some(HirMutView _) -> true
                            | Some(HirView _) -> false
                            | _ -> writesThroughMutView receiver
                        | _ -> false

                    let rec crossesSharedView (expression: HirExpression) =
                        match expression.Kind with
                        | HirField(receiver, _) ->
                            match Map.tryFind receiver.Type typeDefinitions |> Option.map _.Kind with
                            | Some(HirView _) -> true
                            | _ -> crossesSharedView receiver
                        | _ -> false

                    not (crossesSharedView target)
                    && (writesThroughMutView target
                        || (fieldRoot target
                            |> Option.bind (fun local -> Map.tryFind local locals)
                            |> Option.exists snd)))
                ->
                verifyExpression locals target
                |> Result.bind (fun () -> verifyExpression locals value)
                |> Result.map (fun () -> locals)
            | HirExpressionStatement(value, origin) when validOrigin origin && expressionStops value ->
                verifyExpression locals value |> Result.map (fun () -> locals)
            | HirExpressionStatement(value, origin) when
                validOrigin origin
                && (Map.tryFind value.Type typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirBox _
                        | HirList _
                        | HirOwnedArray _
                        | HirSmallList _ -> true
                        | _ -> false))
                ->
                Error "HIR042 owned Box value cannot be discarded"
            | HirExpressionStatement(value, origin) when validOrigin origin && isMustDrop value.Type ->
                Error "HIR044 MustDrop owner cannot be discarded"
            | HirExpressionStatement(value, origin) when validOrigin origin ->
                verifyExpression locals value |> Result.map (fun () -> locals)
            | HirReturn(local, value, origin) when
                validOrigin origin
                && value.Type = resultType
                && not (Map.containsKey local locals)
                ->
                verifyExpression locals value |> Result.map (fun () -> locals)
            | HirIf(condition, whenTrue, whenFalse, origin) when validOrigin origin && condition.Type = builtins.Bool ->
                verifyCondition locals condition
                |> Result.bind (fun conditionLocals ->
                    let negativePatternLocals =
                        negatedPatternLocalsInExpression condition |> List.distinct

                    let directNegated =
                        match condition.Kind with
                        | HirIs(_, _, _, _, true) -> not negativePatternLocals.IsEmpty
                        | _ -> false

                    if
                        not negativePatternLocals.IsEmpty
                        && (not directNegated || not whenFalse.IsEmpty)
                    then
                        Error "HIR019 negated is bindings require a standalone if without else"
                    else
                        let trueLocals = if directNegated then locals else conditionLocals

                        verifyStatements resultType failureType trueLocals loopDepth whenTrue
                        |> Result.bind (fun _ -> verifyStatements resultType failureType locals loopDepth whenFalse)
                        |> Result.map (fun _ ->
                            if directNegated && sequenceDiverges whenTrue then
                                conditionLocals
                            else
                                locals))
            | HirWhile(condition, body, origin) when validOrigin origin && condition.Type = builtins.Bool ->
                verifyCondition locals condition
                |> Result.bind (fun bodyLocals ->
                    if not (negatedPatternLocalsInExpression condition |> List.distinct).IsEmpty then
                        Error "HIR019 negated is bindings require a standalone if without else"
                    else
                        verifyStatements resultType failureType bodyLocals (loopDepth + 1) body
                        |> Result.map (fun _ -> locals))
            | HirLoop(body, origin) when validOrigin origin ->
                verifyStatements resultType failureType locals (loopDepth + 1) body
                |> Result.map (fun _ -> locals)
            | HirAwaitFor(body, origin) when validOrigin origin ->
                verifyStatements resultType failureType locals loopDepth body
                |> Result.map (fun _ -> locals)
            | HirBreak origin when validOrigin origin && loopDepth > 0 -> Ok locals
            | HirContinue origin when validOrigin origin && loopDepth > 0 -> Ok locals
            | HirDefer(_, target, captures, origin) when
                validOrigin origin
                && (effectiveBody target
                    |> Option.exists (fun deferred ->
                        not deferred.IsCleanup
                        && deferred.ResultType = builtins.Unit
                        && deferred.FailureType.IsNone
                        && cleanupActionSafeWithFacts context target
                        && deferred.Parameters.Length = captures.Length
                        && List.forall2
                            (fun parameter (_, mode, typeId, _) -> parameter.Mode = mode && parameter.Type = typeId)
                            deferred.Parameters
                            captures))
                && (captures
                    |> List.forall (fun (local, _, typeId, _) ->
                        Map.tryFind local locals |> Option.exists (fun (actual, _) -> actual = typeId)))
                && (captures |> List.map (fun (local, _, _, _) -> local) |> Set.ofList |> Set.count) = captures.Length
                && (captures
                    |> List.forall (fun (local, mode, _, cleanup) ->
                        (mode <> Change || (Map.tryFind local locals |> Option.exists snd))
                        && (mode = Take || cleanup.IsNone)))
                ->
                Ok locals
            | HirUse(_, local, target, value, origin) when
                validOrigin origin
                && not (Map.containsKey local locals)
                && (not (containsLocal value) || freshUseInitializer isCopy containsLocal value)
                && (match target with
                    | StaticCleanupTarget target ->
                        isMustDrop value.Type
                        && ((effectiveBody target
                             |> Option.exists (fun cleanup ->
                                 cleanup.IsCleanup
                                 && cleanup.OwnerTypeId = Some value.Type
                                 && cleanup.Parameters.Length = 1
                                 && cleanup.Parameters.Head.Mode = Take
                                 && cleanup.Parameters.Head.Type = value.Type
                                 && cleanup.ResultType = builtins.Unit
                                 && cleanup.FailureType.IsNone))
                            || importedCleanup value.Type target)
                    | CallableEnvironmentCleanupTarget typeId ->
                        typeId = value.Type
                        && (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract -> contract.Invocation = Take
                                | _ -> false)))
                ->
                verifyExpression locals value
                |> Result.map (fun () -> Map.add local (value.Type, true) locals)
            | HirBlock(body, origin) when validOrigin origin ->
                verifyStatements resultType failureType locals loopDepth body
                |> Result.map (fun _ -> locals)
            | _ -> Error "HIR004 malformed statement"

        // One fold with the scope as its state (T1.10: constant stack per statement); the
        // first error is kept for the remaining statements.
        statements
        |> List.fold
            (fun outcome statement -> outcome |> Result.bind (fun locals -> verifyStatement locals statement))
            (Ok locals)


    let rec verifyFailureExpressionWithFacts
        (context: HirBodyVerificationContext)
        verifyingFunctionId
        ambient
        allowCapture
        (expression: HirExpression)
        =
        let builtins = context.Builtins
        let fields = context.Fields
        let fixedArrays = context.FixedArrays
        let typeDefinitions = context.TypeDefinitions
        let capturedFailure = capturedFailureWithFacts (context)

        let isMustDrop =
            HirTypes.isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)

        let validConversion = validConversionWithFacts (context) verifyingFunctionId

        let verifyFailureExpression =
            verifyFailureExpressionWithFacts (context) verifyingFunctionId

        let many values =
            values
            |> List.map (verifyFailureExpression ambient allowCapture)
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())

        match expression.Kind with
        | HirCall(_, None, None, arguments) -> many arguments
        | HirCallableCall(callable, None, None, arguments) -> many (callable :: arguments)
        | HirCallableCall(callable, Some source, Some(HirPropagate conversion), arguments) ->
            match ambient with
            | Some target when validConversion source target conversion -> many (callable :: arguments)
            | _ -> Error "HIR034 invalid propagated callable failure target"
        | HirCallableCall(callable, Some _, Some HirCapture, arguments) when allowCapture ->
            many (callable :: arguments)
        | HirCallableCall _ -> Error "HIR035 captured callable failure edge escaped its boundary"
        | HirBoxCreate(_, HirPropagate conversion, arguments) ->
            match ambient with
            | Some target when validConversion builtins.AllocError target conversion -> many arguments
            | _ -> Error "HIR034 invalid propagated failure target"
        | HirBoxCreate(_, HirCapture, arguments) when allowCapture -> many arguments
        | HirBoxCreate _ -> Error "HIR035 captured failure edge escaped its boundary"
        | HirListReserve(receiver, additional, HirPropagate conversion) ->
            match ambient with
            | Some target when validConversion builtins.AllocError target conversion -> many [ receiver; additional ]
            | _ -> Error "HIR034 invalid propagated failure target"
        | HirListReserve(receiver, additional, HirCapture) when allowCapture -> many [ receiver; additional ]
        | HirListReserve _ -> Error "HIR035 captured failure edge escaped its boundary"
        | HirListAdd(_, receiver, value, source, _, _, HirPropagate conversion) ->
            match ambient with
            | Some target when validConversion source target conversion -> many [ receiver; value ]
            | _ -> Error "HIR034 invalid propagated failure target"
        | HirListAdd(_, receiver, value, _, _, _, HirCapture) when allowCapture -> many [ receiver; value ]
        | HirListAdd _ -> Error "HIR035 captured failure edge escaped its boundary"
        | HirSmallListSet(receiver, index, value, source, _, _, HirPropagate conversion) ->
            match ambient with
            | Some target when validConversion source target conversion -> many [ receiver; index; value ]
            | _ -> Error "HIR034 invalid propagated failure target"
        | HirSmallListSet(receiver, index, value, _, _, _, HirCapture) when allowCapture ->
            many [ receiver; index; value ]
        | HirSmallListSet _ -> Error "HIR035 captured failure edge escaped its boundary"
        | HirCall(_, Some source, Some(HirPropagate conversion), arguments) ->
            match ambient with
            | Some target when validConversion source target conversion -> many arguments
            | _ -> Error "HIR034 invalid propagated failure target"
        | HirCall(_, Some _, Some HirCapture, arguments) when allowCapture -> many arguments
        | HirCall _ -> Error "HIR035 captured failure edge escaped its boundary"
        | HirInterfaceCall(_, _, _, None, None, arguments, _) -> many arguments
        | HirInterfaceCall(_, _, _, Some source, Some(HirPropagate conversion), arguments, _) ->
            match ambient with
            | Some target when validConversion source target conversion -> many arguments
            | _ -> Error "HIR034 invalid propagated interface failure target"
        | HirInterfaceCall(_, _, _, Some _, Some HirCapture, arguments, _) when allowCapture -> many arguments
        | HirInterfaceCall _ -> Error "HIR035 captured interface failure edge escaped its boundary"
        | HirSumCase(_, _, arguments) -> many arguments
        | HirTransfer(_, _, operand)
        | HirOpaquePack(_, operand)
        | HirErasedPack(_, _, operand)
        | HirPass(_, _, _, _, operand)
        | HirUnary(_, operand)
        | HirField(operand, _) -> verifyFailureExpression ambient allowCapture operand
        | HirBinary(left, _, right) ->
            verifyFailureExpression ambient allowCapture left
            |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture right)
        | HirProduct(_, fields) -> fields |> List.map snd |> many
        | HirFixedArray values -> many values
        | HirFixedArrayRepeat(value, _) -> verifyFailureExpression ambient allowCapture value
        | HirBlockValue(statements, tail) ->
            verifyFailureStatementsWithFacts context verifyingFunctionId ambient allowCapture statements
            |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture tail)
        | HirMatch(subject, _, arms, _) ->
            verifyFailureExpression ambient allowCapture subject
            |> Result.bind (fun () ->
                arms
                |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ])
                |> many)
        | HirIs(subject, _, _, _, _) -> verifyFailureExpression ambient allowCapture subject
        | HirFail(_, value, source, failure) ->
            match failure, ambient with
            | HirCapture, _ when allowCapture && source = value.Type -> verifyFailureExpression ambient true value
            | HirPropagate conversion, Some target when source = target && validConversion value.Type target conversion ->
                verifyFailureExpression ambient true value
            | _ -> Error "HIR033 invalid function failure edge"
        | HirCatch(value, _, handler, _) ->
            verifyFailureExpression ambient true value
            |> Result.bind (fun () -> verifyFailureExpression ambient allowCapture handler)
        | HirAttempt(value, _, _, _, _) ->
            match capturedFailure value with
            | Some failureType when isMustDrop failureType -> Error "HIR050 attempt hides a resource-bearing failure"
            | _ -> verifyFailureExpression ambient true value
        | HirTryResult(value, _, _, _, errorField, _, source, failure) ->
            match Map.tryFind errorField fields, failure, ambient with
            | Some(_, errorType), HirCapture, _ when allowCapture && source = errorType ->
                verifyFailureExpression ambient true value
            | Some(_, errorType), HirPropagate conversion, Some target when
                source = errorType && validConversion source target conversion
                ->
                verifyFailureExpression ambient true value
            | _ -> Error "HIR036 invalid try failure target"
        | _ -> Ok()


    and verifyFailureStatementsWithFacts
        (context: HirBodyVerificationContext)
        verifyingFunctionId
        ambient
        allowCapture
        statements
        =
        let capturedFailure = capturedFailureWithFacts (context)

        let verifyFailureExpression =
            verifyFailureExpressionWithFacts (context) verifyingFunctionId

        let verifyFailureStatements =
            fun ambient statements ->
                verifyFailureStatementsWithFacts context verifyingFunctionId ambient allowCapture statements

        let expression value =
            verifyFailureExpression ambient allowCapture value

        statements
        |> List.map (function
            | HirLocalDeclaration(_, _, value, _)
            | HirUse(_, _, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> expression value
            | HirReturn(_, value, _) ->
                match capturedFailure value, ambient with
                | Some source, Some target when source = target -> verifyFailureExpression ambient true value
                | _ -> expression value
            | HirFieldAssignment(target, value, _) -> expression target |> Result.bind (fun () -> expression value)
            | HirIf(condition, yes, no, _) ->
                expression condition
                |> Result.bind (fun () -> verifyFailureStatements ambient yes)
                |> Result.bind (fun () -> verifyFailureStatements ambient no)
            | HirWhile(condition, body, _) ->
                expression condition
                |> Result.bind (fun () -> verifyFailureStatements ambient body)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> verifyFailureStatements ambient body
            | HirDefer _ -> Ok()
            | _ -> Ok())
        |> List.tryFind Result.isError
        |> Option.defaultValue (Ok())


    let prepareExpressionFacts () : HirExpressionFacts =
        let crossingState: CrossingState<TypeId> = Concurrency.createCrossingState ()

        { CrossingState = crossingState }
