// What this file is:
// The HirCallContracts independent contract analyses.
// What it does:
// Solves cleanup, exit, effect, disposition and execution summaries and checks call/application contracts.
// Why and how:
// The existing call graph and worklists retain their iteration order; admitted call facts expose only read-only views of the completed summary maps.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirCallFacts =
    {
        ImportedFunctionsById: Map<FunctionId, HirImportedFunction>
        CleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>
        BodyExitSafeCache: IReadOnlyDictionary<bool * bool * FunctionId, bool>
        BodyNonBlockingCache: IReadOnlyDictionary<FunctionId, bool>
        EffectBodySafeCache: IReadOnlyDictionary<bool * FunctionId, bool>
        InvalidTakeFailureDispositions: bool
        BodyRoles: Map<FunctionId, ParameterRole list>
        CallRelations: Map<FunctionId, RelationDescriptor>
        CallAccessSummaries: Map<FunctionId, AccessSummary>
        CallSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
        InvalidCallExecutionMetadata: bool
        CallExecutions: Map<FunctionId, ExecutionKind>
        CallUnsafeObligations: Map<FunctionId, bool>
        CallRuntimeHostEntries: Map<FunctionId, bool>
        InvalidEffectMetadata: bool
        InvalidInterfaceMetadata: bool
        InvalidInterfaceMetadataDetail: string option
        /// Conformance members (origin and name) whose relations do not refine their
        /// slot's (OD3). A source-level classification of an interface-metadata rejection.
        ConformanceRelationMismatches: (TextRange * string) list
    }

type internal HirContractChecks =
    { ValidFunctionApplicationMetadata: bool
      ValidImportedFunctions: bool
      BodyIds: Set<BodyId>
      LocalDefinitions: LocalId list
      CleanupDefinitions: CleanupId list
      ExactCleanupOwners: Set<TypeId> }

type internal HirExecutionChecks =
    { ValueCycles: Set<TypeId>
      BoxReachableTypes: Set<TypeId>
      ClosureEnvironmentOwners: Set<TypeId>
      InvalidScopedCallableEscape: bool
      InvalidExecutionMetadata: bool
      InvalidNestedRuntimeHost: bool
      InvalidAwaitSemantics: bool }

module internal HirCallContracts =
    open HirFacts

    let effectiveBodyWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        functionId
        =
        let dispositionCopy =
            HirTypes.dispositionCopyWithFacts (builtins, fixedArrays, typeDefinitions)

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

        match Map.tryFind functionId bodiesById with
        | Some body -> Some body
        | None ->
            Map.tryFind functionId functionApplicationsById
            |> Option.bind (fun application ->
                Map.tryFind application.TemplateFunctionId applicationTemplates
                |> Option.bind (fun template ->
                    if template.Parameters.Length <> application.Arguments.Length then
                        None
                    else
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let parameters =
                            template.Body.Parameters
                            |> List.map (fun parameter ->
                                { parameter with
                                    Type = substitute substitution parameter.Type })

                        Some
                            { template.Body with
                                FunctionId = application.FunctionId
                                BodyId = application.BodyId
                                OwnerTypeId = template.Body.OwnerTypeId |> Option.map (substitute substitution)
                                Parameters = parameters
                                TakeFailureDispositions =
                                    template.Body.TakeFailureDispositions
                                    |> List.filter (fun (index, _) ->
                                        parameters
                                        |> List.tryItem index
                                        |> Option.exists (fun parameter ->
                                            parameter.Mode = Take && not (dispositionCopy Set.empty parameter.Type)))
                                    |> List.map (fun (index, dispositions) ->
                                        index,
                                        dispositions
                                        |> List.map (function
                                            | Transferred typeId -> Transferred(substitute substitution typeId)
                                            | EnvironmentDischarged typeId ->
                                                EnvironmentDischarged(substitute substitution typeId)
                                            | Invoked typeId -> Invoked(substitute substitution typeId)
                                            | disposition -> disposition))
                                ResultType = substitute substitution template.Body.ResultType
                                FailureType = template.Body.FailureType |> Option.map (substitute substitution) }))


    let tryImportedFunctionWithFacts
        (
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>
        )
        functionId
        =
        let importedId =
            Map.tryFind functionId functionApplicationsById
            |> Option.map _.TemplateFunctionId
            |> Option.defaultValue functionId

        Map.tryFind importedId importedFunctionsById


    let importedCleanupWithFacts
        (builtins: BuiltinTypes, importedFunctionsById: Map<FunctionId, HirImportedFunction>)
        owner
        target
        =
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


    let rec cleanupBodySafeCoreWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            cleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        functionId
        =
        let cleanupBodySafe =
            cleanupBodySafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                cleanupBodySafeCache,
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

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let tryImportedFunction =
            tryImportedFunctionWithFacts (functionApplicationsById, importedFunctionsById)

        if Set.contains functionId visiting then
            true
        else
            match effectiveBody functionId with
            | None ->
                tryImportedFunction functionId
                |> Option.exists (fun imported ->
                    imported.FailureType.IsNone
                    && imported.NoAlloc
                    && not imported.MayPanic
                    && not imported.MayTrap)
            | Some body when body.FailureType.IsSome -> false
            | Some body ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: HirExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | HirPanic
                    | HirTrap
                    | HirBoxCreate _
                    | HirInterfaceCall _
                    | HirFail _ -> false
                    | HirCall(target, _, _, arguments) -> many arguments && cleanupBodySafe visiting target
                    | HirAtomicOperation(_, _, arguments)
                    | HirIntegerNamed(_, arguments) -> many arguments
                    | HirTransfer(_, _, nested)
                    | HirOpaquePack(_, nested)
                    | HirErasedPack(_, _, nested)
                    | HirPass(_, _, _, _, nested)
                    | HirField(nested, _)
                    | HirIs(nested, _, _, _, _) -> expressionSafe nested
                    | HirUnary(_, nested) -> expressionSafe nested
                    | HirBinary(left, operation, right) ->
                        expressionSafe left
                        && expressionSafe right
                        && (match operation with
                            | HirDivide
                            | HirRemainder
                            | HirListAddReserved
                            | HirRangeIterStepBy
                            | HirSpanSlice
                            | HirMutableSpanSlice -> false
                            | _ -> true)
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | HirFixedArray values -> many values
                    | HirFixedArrayRepeat(value, _) -> expressionSafe value
                    | HirSumCase(_, _, values) -> many values
                    | HirMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _) -> expressionSafe value
                    | _ -> true

                let rec statementSafe (statement: HirStatement) =
                    match statement with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressionSafe value
                    | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | HirIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> List.forall statementSafe nested
                    | HirDefer(_, target, _, _) -> cleanupBodySafe visiting target
                    | HirUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (target |> CleanupTarget.functionId |> Option.forall (cleanupBodySafe visiting))
                    | _ -> true

                body.Statements |> List.forall statementSafe


    and cleanupBodySafeWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            cleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        functionId
        =
        let cleanupBodySafeCore =
            cleanupBodySafeCoreWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                cleanupBodySafeCache,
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

        match cleanupBodySafeCache.TryGetValue functionId with
        | true, result -> result
        | _ -> cleanupBodySafeCore visiting functionId


    let rec bodyExitSafeCoreWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyExitSafeCache: IReadOnlyDictionary<bool * bool * FunctionId, bool>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            cleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        requireNoPanic
        requireNoTrap
        visiting
        functionId
        =
        let bodyExitSafe =
            bodyExitSafeWithFacts (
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
                cleanupBodySafeCache,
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

        let cleanupBodySafe =
            cleanupBodySafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                cleanupBodySafeCache,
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

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let tryImportedFunction =
            tryImportedFunctionWithFacts (functionApplicationsById, importedFunctionsById)

        if Set.contains functionId visiting then
            true
        else
            match effectiveBody functionId with
            | None ->
                tryImportedFunction functionId
                |> Option.exists (fun imported ->
                    (not requireNoPanic || not imported.MayPanic)
                    && (not requireNoTrap || not imported.MayTrap))
            | Some body ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: HirExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | HirPanic -> not requireNoPanic
                    | HirTrap -> not requireNoTrap
                    | HirCall(target, _, _, arguments) ->
                        many arguments && bodyExitSafe requireNoPanic requireNoTrap visiting target
                    | HirAtomicOperation(_, _, arguments)
                    | HirIntegerNamed(_, arguments) -> many arguments
                    | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        many arguments
                        && (HirFacts.interfaceSlotMethod functionApplicationsById interfaceMethods slot
                            |> Option.exists (fun (_, _, method') ->
                                (not requireNoPanic || method'.NoPanic) && (not requireNoTrap || method'.NoTrap)))
                    | HirCallableCall(callable, _, _, arguments) ->
                        many (callable :: arguments)
                        && (Map.tryFind callable.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract ->
                                    (not requireNoPanic || contract.NoPanic)
                                    && (not requireNoTrap || contract.NoTrap)
                                | _ -> false))
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                    | HirScratchAllocator _ -> not requireNoPanic
                    | HirBoxCreate(_, _, arguments)
                    | HirSumCase(_, _, arguments)
                    | HirFixedArray arguments -> many arguments
                    | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
                    | HirListAdd(smallList, receiver, value, _, _, _, _) ->
                        (not requireNoPanic || smallList)
                        && expressionSafe receiver
                        && expressionSafe value
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        expressionSafe receiver && expressionSafe index && expressionSafe value
                    | HirTransfer(_, _, nested)
                    | HirOpaquePack(_, nested)
                    | HirErasedPack(_, _, nested)
                    | HirPass(_, _, _, _, nested)
                    | HirField(nested, _)
                    | HirIs(nested, _, _, _, _)
                    | HirFail(_, nested, _, _)
                    | HirAttempt(nested, _, _, _, _)
                    | HirTryResult(nested, _, _, _, _, _, _, _)
                    | HirAwait(_, nested) -> expressionSafe nested
                    | HirUnary(operation, nested) ->
                        expressionSafe nested
                        && (not requireNoPanic
                            || (operation <> HirNegate
                                && operation <> HirSharedRetain
                                && operation <> HirSharedDowngrade
                                && operation <> HirWeakUpgrade))
                    | HirBinary(left, operation, right) ->
                        expressionSafe left
                        && expressionSafe right
                        && (not requireNoPanic
                            || (operation <> HirAdd
                                && operation <> HirSubtract
                                && operation <> HirMultiply
                                && operation <> HirDivide
                                && operation <> HirRemainder
                                && operation <> HirShiftLeft
                                && operation <> HirShiftRight
                                && operation <> HirSpanPrefix
                                && operation <> HirSpanSuffix
                                && operation <> HirSpanSlice
                                && operation <> HirMutableSpanSlice
                                && operation <> HirMutableSpanSplitAt
                                && operation <> HirMutableSpanGetDisjointMut
                                && operation <> HirFixedArrayIndex
                                && operation <> HirListAddReserved
                                && operation <> HirRangeIterStepBy
                                && operation <> HirSpanSlice
                                && operation <> HirMutableSpanSlice))
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | HirFixedArrayRepeat(value, _) -> expressionSafe value
                    | HirMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | _ -> true

                let rec statementSafe =
                    function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressionSafe value
                    | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | HirIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> List.forall statementSafe nested
                    | HirDefer(_, target, _, _) -> cleanupBodySafe visiting target
                    | HirUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (target |> CleanupTarget.functionId |> Option.forall (cleanupBodySafe visiting))
                    | _ -> true

                body.Statements |> List.forall statementSafe


    and bodyExitSafeWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyExitSafeCache: IReadOnlyDictionary<bool * bool * FunctionId, bool>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            cleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        requireNoPanic
        requireNoTrap
        visiting
        functionId
        =
        let bodyExitSafeCore =
            bodyExitSafeCoreWithFacts (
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
                cleanupBodySafeCache,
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

        let key = requireNoPanic, requireNoTrap, functionId

        match bodyExitSafeCache.TryGetValue key with
        | true, result -> result
        | _ -> bodyExitSafeCore requireNoPanic requireNoTrap visiting functionId


    let drainBodySafeWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyExitSafeCache: IReadOnlyDictionary<bool * bool * FunctionId, bool>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            cleanupBodySafeCache: IReadOnlyDictionary<FunctionId, bool>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        functionId
        =
        let bodyExitSafe =
            bodyExitSafeWithFacts (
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
                cleanupBodySafeCache,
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

        bodyExitSafe true true visiting functionId


    let rec bodyNonBlockingCoreWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyNonBlockingCache: IReadOnlyDictionary<FunctionId, bool>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        functionId
        =
        let bodyNonBlocking =
            bodyNonBlockingWithFacts (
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

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let tryImportedFunction =
            tryImportedFunctionWithFacts (functionApplicationsById, importedFunctionsById)

        if Set.contains functionId visiting then
            true
        else
            match effectiveBody functionId with
            | None -> tryImportedFunction functionId |> Option.exists _.NonBlocking
            | Some body ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: HirExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | HirCall(target, _, _, arguments) -> many arguments && bodyNonBlocking visiting target
                    | HirAtomicOperation _ -> false
                    | HirIntegerNamed(_, arguments) -> many arguments
                    | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        many arguments
                        && (HirFacts.interfaceSlotMethod functionApplicationsById interfaceMethods slot
                            |> Option.exists (fun (_, _, method') -> method'.NonBlocking))
                    | HirCallableCall(callable, _, _, arguments) ->
                        many (callable :: arguments)
                        && (Map.tryFind callable.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract -> contract.NonBlocking
                                | _ -> false))
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                    | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                               _) -> false
                    | HirUnary(HirRetainedCallbackFinish _, _) -> false
                    | HirBoxCreate(_, _, arguments)
                    | HirSumCase(_, _, arguments)
                    | HirFixedArray arguments -> many arguments
                    | HirListReserve(receiver, capacity, _) -> expressionSafe receiver && expressionSafe capacity
                    | HirListAdd(_, receiver, value, _, _, _, _) -> expressionSafe receiver && expressionSafe value
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        expressionSafe receiver && expressionSafe index && expressionSafe value
                    | HirTransfer(_, _, nested)
                    | HirOpaquePack(_, nested)
                    | HirErasedPack(_, _, nested)
                    | HirPass(_, _, _, _, nested)
                    | HirUnary(_, nested)
                    | HirField(nested, _)
                    | HirIs(nested, _, _, _, _)
                    | HirFail(_, nested, _, _)
                    | HirAttempt(nested, _, _, _, _)
                    | HirTryResult(nested, _, _, _, _, _, _, _)
                    | HirAwait(_, nested)
                    | HirFixedArrayRepeat(nested, _) -> expressionSafe nested
                    | HirBinary(left, _, right)
                    | HirCatch(left, _, right, _) -> expressionSafe left && expressionSafe right
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | HirMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | _ -> true

                let rec statementSafe =
                    function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressionSafe value
                    | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | HirIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> List.forall statementSafe nested
                    | HirDefer(_, target, _, _) -> bodyNonBlocking visiting target
                    | HirUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (match target with
                            | StaticCleanupTarget target -> bodyNonBlocking visiting target
                            | CallableEnvironmentCleanupTarget _ -> false)
                    | _ -> true

                body.Statements |> List.forall statementSafe


    and bodyNonBlockingWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyNonBlockingCache: IReadOnlyDictionary<FunctionId, bool>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        functionId
        =
        let bodyNonBlockingCore =
            bodyNonBlockingCoreWithFacts (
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

        match bodyNonBlockingCache.TryGetValue functionId with
        | true, result -> result
        | _ -> bodyNonBlockingCore visiting functionId


    let functionEffectFactsWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        functionId
        =
        let effectiveBody =
            effectiveBodyWithFacts (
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

        let tryImportedFunction =
            tryImportedFunctionWithFacts (functionApplicationsById, importedFunctionsById)

        match effectiveBody functionId with
        | Some body ->
            { Domains = body.Effects
              Blocking = body.Blocking }
        | None ->
            Map.tryFind functionId functionApplicationsById
            |> Option.map (fun application ->
                { Domains = application.Effects
                  Blocking = application.Blocking })
            |> Option.orElseWith (fun () ->
                tryImportedFunction functionId
                |> Option.map (fun imported ->
                    { Domains = imported.Effects
                      Blocking = imported.Blocking }))
            |> Option.defaultValue EffectFacts.unknown


    let bodyEffectFactsWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        functionId
        =
        let effectiveBody =
            effectiveBodyWithFacts (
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

        let functionEffectFacts =
            functionEffectFactsWithFacts (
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

        match effectiveBody functionId with
        | None -> functionEffectFacts functionId
        | Some body ->
            let many values =
                values |> List.fold EffectFacts.join EffectFacts.none

            let thread blocking =
                { Domains = Set.singleton EffectDomain.Thread
                  Blocking = blocking }

            let rec expressionFacts (expression: HirExpression) =
                let nested values =
                    values |> List.map expressionFacts |> many

                match expression.Kind with
                | HirCall(target, _, _, arguments) -> EffectFacts.join (nested arguments) (functionEffectFacts target)
                | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                    let contract =
                        HirFacts.interfaceSlotMethod functionApplicationsById interfaceMethods slot
                        |> Option.map (fun (_, _, method') ->
                            { Domains = method'.Effects
                              Blocking = method'.Blocking })
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested arguments) contract
                | HirCallableCall(callable, _, _, arguments) ->
                    let contract =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                Some
                                    { Domains = contract.Effects
                                      Blocking = contract.Blocking }
                            | _ -> None)
                        |> Option.defaultValue EffectFacts.unknown

                    EffectFacts.join (nested (callable :: arguments)) contract
                | HirBinary(storage, HirRetainedCallbackStart _, value) ->
                    EffectFacts.join (nested [ storage; value ]) (thread BlockingPolicy.NonBlocking)
                | HirUnary(HirRetainedCallbackFinish _, value) ->
                    EffectFacts.join (expressionFacts value) (thread BlockingPolicy.Blocking)
                | HirBinary(left, HirStructuredChildStart _, right) ->
                    EffectFacts.join (nested [ left; right ]) (thread BlockingPolicy.NonBlocking)
                | HirStructuredCallbackScope(_, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | HirAtomicOperation(_, _, arguments) ->
                    EffectFacts.join (nested arguments) (thread BlockingPolicy.Blocking)
                | HirIntegerNamed(_, arguments) -> nested arguments
                | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                           value) ->
                    EffectFacts.join
                        (expressionFacts value)
                        { Domains = Set.empty
                          Blocking = BlockingPolicy.Blocking }
                | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> nested
                | HirBoxCreate(_, _, arguments)
                | HirSumCase(_, _, arguments)
                | HirFixedArray arguments -> nested arguments
                | HirListReserve(receiver, capacity, _) -> nested [ receiver; capacity ]
                | HirListAdd(_, receiver, value, _, _, _, _) -> nested [ receiver; value ]
                | HirSmallListSet(receiver, index, value, _, _, _, _) -> nested [ receiver; index; value ]
                | HirTransfer(_, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _, _)
                | HirFail(_, value, _, _)
                | HirAttempt(value, _, _, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAwait(_, value)
                | HirFixedArrayRepeat(value, _) -> expressionFacts value
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> nested [ left; right ]
                | HirProduct(_, fields) -> fields |> List.map snd |> nested
                | HirMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> nested
                | _ -> EffectFacts.none

            let rec statementFacts =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> expressionFacts value
                | HirFieldAssignment(target, value, _) -> many [ expressionFacts target; expressionFacts value ]
                | HirIf(condition, yes, no, _) ->
                    many
                        [ expressionFacts condition
                          yes |> List.map statementFacts |> many
                          no |> List.map statementFacts |> many ]
                | HirWhile(condition, nested, _) ->
                    many [ expressionFacts condition; nested |> List.map statementFacts |> many ]
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> nested |> List.map statementFacts |> many
                | HirDefer(_, target, _, _) -> functionEffectFacts target
                | HirUse(_, _, target, value, _) ->
                    target
                    |> CleanupTarget.functionId
                    |> Option.map functionEffectFacts
                    |> Option.defaultValue
                        { Domains = Set.empty
                          Blocking = BlockingPolicy.Blocking }
                    |> EffectFacts.join (expressionFacts value)
                | _ -> EffectFacts.none

            body.Statements |> List.map statementFacts |> many


    let rec effectBodySafeCoreWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            effectBodySafeCache: IReadOnlyDictionary<bool * FunctionId, bool>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        requirePure
        visiting
        functionId
        =
        let effectBodySafe =
            effectBodySafeWithFacts (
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

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let tryImportedFunction =
            tryImportedFunctionWithFacts (functionApplicationsById, importedFunctionsById)

        if Set.contains functionId visiting then
            true
        else
            match effectiveBody functionId with
            | None ->
                tryImportedFunction functionId
                |> Option.exists (fun imported -> imported.NoAlloc && (not requirePure || imported.Pure))
            | Some body ->
                let visiting = Set.add functionId visiting

                let rec expressionSafe (expression: HirExpression) =
                    let many values = values |> List.forall expressionSafe

                    match expression.Kind with
                    | HirBoxCreate _ -> false
                    | HirCall(target, _, _, arguments) -> many arguments && effectBodySafe requirePure visiting target
                    | HirAtomicOperation(_, _, arguments) -> many arguments && not requirePure
                    | HirIntegerNamed(_, arguments) -> many arguments
                    | HirCallableCall(callable, _, _, arguments) ->
                        many (callable :: arguments)
                        && not requirePure
                        && (Map.tryFind callable.Type typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | HirCallable contract -> contract.NoAlloc
                                | _ -> false))
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.forall (snd >> expressionSafe)
                    | HirInterfaceCall(_, _, slot, _, _, arguments, _) ->
                        many arguments
                        && (HirFacts.interfaceSlotMethod functionApplicationsById interfaceMethods slot
                            |> Option.exists (fun (_, _, method') ->
                                method'.NoAlloc && (not requirePure || method'.Pure)))
                    | HirUnary((HirListDischargeRemaining | HirSmallListDischargeRemaining | HirSharedRelease | HirWeakRelease),
                               nested) -> expressionSafe nested && not requirePure
                    | HirTransfer(_, _, nested)
                    | HirOpaquePack(_, nested)
                    | HirErasedPack(_, _, nested)
                    | HirPass(_, _, _, _, nested)
                    | HirUnary(_, nested)
                    | HirField(nested, _)
                    | HirIs(nested, _, _, _, _)
                    | HirFail(_, nested, _, _)
                    | HirAttempt(nested, _, _, _, _)
                    | HirTryResult(nested, _, _, _, _, _, _, _) -> expressionSafe nested
                    | HirBinary(left, _, right) -> expressionSafe left && expressionSafe right
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                    | HirFixedArray values -> many values
                    | HirFixedArrayRepeat(value, _) -> expressionSafe value
                    | HirSumCase(_, _, values) -> many values
                    | HirMatch(subject, _, arms, _) ->
                        expressionSafe subject
                        && (arms
                            |> List.forall (fun arm ->
                                arm.Condition |> Option.forall expressionSafe && expressionSafe arm.Value))
                    | HirCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                    | _ -> true

                let rec statementSafe =
                    function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressionSafe value
                    | HirFieldAssignment(target, value, _) -> expressionSafe target && expressionSafe value
                    | HirIf(condition, yes, no, _) ->
                        expressionSafe condition
                        && List.forall statementSafe yes
                        && List.forall statementSafe no
                    | HirWhile(condition, nested, _) -> expressionSafe condition && List.forall statementSafe nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> List.forall statementSafe nested
                    | HirDefer(_, target, _, _) -> effectBodySafe requirePure visiting target
                    | HirUse(_, _, target, value, _) ->
                        expressionSafe value
                        && (match target with
                            | StaticCleanupTarget target -> effectBodySafe requirePure visiting target
                            | CallableEnvironmentCleanupTarget _ -> not requirePure)
                    | _ -> true

                body.Statements |> List.forall statementSafe


    and effectBodySafeWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            effectBodySafeCache: IReadOnlyDictionary<bool * FunctionId, bool>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        requirePure
        visiting
        functionId
        =
        let effectBodySafeCore =
            effectBodySafeCoreWithFacts (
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

        let key = requirePure, functionId

        match effectBodySafeCache.TryGetValue key with
        | true, result -> result
        | _ -> effectBodySafeCore requirePure visiting functionId


    let dispositionFunctionWithFacts (functionApplicationsById: Map<FunctionId, HirFunctionApplication>) functionId =
        Map.tryFind functionId functionApplicationsById
        |> Option.map _.TemplateFunctionId
        |> Option.defaultValue functionId


    let directDispositionWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        target
        =
        let dispositionFunction = dispositionFunctionWithFacts (functionApplicationsById)

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let importedCleanup = importedCleanupWithFacts (builtins, importedFunctionsById)
        let semanticTarget = dispositionFunction target

        match effectiveBody semanticTarget with
        | Some body when body.FailureType.IsSome -> None
        | Some body when body.IsCleanup -> Some(Discharged target)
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


    let hasConcurrencySignatureWithFacts
        (
            callSignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>,
            concurrencyPrimitiveRows: Map<FunctionId, ConcurrencyPrimitive>
        )
        target
        primitive
        modes
        types
        result
        failure
        =
        Map.tryFind target concurrencyPrimitiveRows = Some primitive
        && Map.tryFind target callSignatures = Some(modes, types, result, failure)


    let callableExecutionSatisfies required actual =
        required = Selectable || required = actual


    let validBlocking nonBlocking blocking =
        nonBlocking = (blocking = BlockingPolicy.NonBlocking)


    let validOrigin (range: TextRange) = range.Start >= 0 && range.Length >= 0


    let analyzeCalls
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            allBodies: HirBody list,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            bodyGenericParameters: Map<FunctionId, HirGenericParameter list>,
            bodySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>,
            boundaryApplicationTemplates: Map<TypeId, TypeId>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            conformanceIds: Set<ConformanceId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            interfaceIds: Set<InterfaceId>,
            interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>,
            interfacesById: Map<InterfaceId, HirInterface>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            userTypes: Set<TypeId>
        ) : HirCallFacts =
        let importedFunctionsById =
            program.ImportedFunctions
            |> List.map (fun imported -> imported.FunctionId, imported)
            |> Map.ofList

        let summaryCalls statements =
            let calls = System.Collections.Generic.HashSet<FunctionId>()
            let expressions = System.Collections.Generic.Stack<HirExpression>()
            let pendingStatements = System.Collections.Generic.Stack<HirStatement>()
            let pushExpressions values = values |> List.iter expressions.Push

            let pushStatements values =
                values |> List.iter pendingStatements.Push

            pushStatements statements

            while pendingStatements.Count > 0 || expressions.Count > 0 do
                if expressions.Count = 0 then
                    match pendingStatements.Pop() with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _) -> expressions.Push value
                    | HirFieldAssignment(target, value, _) -> pushExpressions [ target; value ]
                    | HirIf(condition, yes, no, _) ->
                        expressions.Push condition
                        pushStatements yes
                        pushStatements no
                    | HirWhile(condition, nested, _) ->
                        expressions.Push condition
                        pushStatements nested
                    | HirLoop(nested, _)
                    | HirAwaitFor(nested, _)
                    | HirBlock(nested, _) -> pushStatements nested
                    | HirDefer(_, target, _, _) -> calls.Add target |> ignore
                    | HirUse(_, _, target, value, _) ->
                        target
                        |> CleanupTarget.functionId
                        |> Option.iter (fun functionId -> calls.Add functionId |> ignore)

                        expressions.Push value
                    | _ -> ()
                else
                    match expressions.Pop().Kind with
                    | HirCall(target, _, _, arguments) ->
                        calls.Add target |> ignore
                        pushExpressions arguments
                    | HirInterfaceCall(_, _, _, _, _, arguments, _)
                    | HirBoxCreate(_, _, arguments)
                    | HirAtomicOperation(_, _, arguments)
                    | HirIntegerNamed(_, arguments)
                    | HirSumCase(_, _, arguments)
                    | HirFixedArray arguments -> pushExpressions arguments
                    | HirCallableCall(callable, _, _, arguments) ->
                        expressions.Push callable
                        pushExpressions arguments
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.iter (snd >> expressions.Push)
                    | HirListReserve(left, right, _)
                    | HirBinary(left, _, right)
                    | HirCatch(left, _, right, _) -> pushExpressions [ left; right ]
                    | HirListAdd(_, receiver, value, _, _, _, _) -> pushExpressions [ receiver; value ]
                    | HirSmallListSet(receiver, index, value, _, _, _, _) -> pushExpressions [ receiver; index; value ]
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _)
                    | HirAwait(_, value)
                    | HirFixedArrayRepeat(value, _) -> expressions.Push value
                    | HirProduct(_, fields) -> fields |> List.iter (snd >> expressions.Push)
                    | HirMatch(subject, _, arms, _) ->
                        expressions.Push subject

                        for arm in arms do
                            arm.Condition |> Option.iter expressions.Push
                            expressions.Push arm.Value
                    | _ -> ()

            calls |> Seq.toList

        let summaryFunctionIds =
            [ yield! allBodies |> List.map _.FunctionId
              yield! program.FunctionApplications |> List.map _.FunctionId ]
            |> List.distinct

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let summaryDependencies =
            summaryFunctionIds
            |> List.map (fun functionId ->
                functionId,
                effectiveBody functionId
                |> Option.map (_.Statements >> summaryCalls)
                |> Option.defaultValue []
                |> List.filter (fun target -> effectiveBody target |> Option.isSome)
                |> List.distinct)
            |> Map.ofList

        let summaryDependents =
            summaryFunctionIds
            |> List.map (fun functionId -> functionId, ResizeArray<FunctionId>())
            |> dict

        for KeyValue(source, dependencies) in summaryDependencies do
            for dependency in dependencies do
                summaryDependents[dependency].Add source

        let cleanupBodySafeCache = System.Collections.Generic.Dictionary<FunctionId, bool>()

        let bodyExitSafeCache =
            System.Collections.Generic.Dictionary<bool * bool * FunctionId, bool>()

        let bodyNonBlockingCache = System.Collections.Generic.Dictionary<FunctionId, bool>()

        let effectBodySafeCache =
            System.Collections.Generic.Dictionary<bool * FunctionId, bool>()

        let bodyExitSafeCore =
            bodyExitSafeCoreWithFacts (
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
                cleanupBodySafeCache,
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

        let bodyNonBlockingCore =
            bodyNonBlockingCoreWithFacts (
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

        let cleanupBodySafeCore =
            cleanupBodySafeCoreWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                cleanupBodySafeCache,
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

        let effectBodySafeCore =
            effectBodySafeCoreWithFacts (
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

        let solveBooleanSummary
            (cache: System.Collections.Generic.Dictionary<'Key, bool>)
            (key: FunctionId -> 'Key)
            (evaluate: FunctionId -> bool)
            =
            let pending = System.Collections.Generic.Queue<FunctionId>()
            let queued = System.Collections.Generic.HashSet<FunctionId>()

            for functionId in summaryFunctionIds do
                cache[key functionId] <- true
                pending.Enqueue functionId
                queued.Add functionId |> ignore

            while pending.Count > 0 do
                let functionId = pending.Dequeue()
                queued.Remove functionId |> ignore
                let cacheKey = key functionId
                let result = evaluate functionId

                if cache[cacheKey] <> result then
                    cache[cacheKey] <- result

                    for dependent in summaryDependents[functionId] do
                        if queued.Add dependent then
                            pending.Enqueue dependent

        solveBooleanSummary cleanupBodySafeCache id (cleanupBodySafeCore Set.empty)
        solveBooleanSummary bodyNonBlockingCache id (bodyNonBlockingCore Set.empty)

        for requireNoPanic, requireNoTrap in [ true, false; false, true; true, true ] do
            solveBooleanSummary
                bodyExitSafeCache
                (fun functionId -> requireNoPanic, requireNoTrap, functionId)
                (bodyExitSafeCore requireNoPanic requireNoTrap Set.empty)

        for requirePure in [ true; false ] do
            solveBooleanSummary
                effectBodySafeCache
                (fun functionId -> requirePure, functionId)
                (effectBodySafeCore requirePure Set.empty)

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let dispositionBodies =
            (allBodies |> List.map (fun body -> body.FunctionId, body))
            @ (program.FunctionApplications
               |> List.choose (fun application ->
                   effectiveBody application.FunctionId
                   |> Option.map (fun body -> body.FunctionId, body)))
            |> Map.ofList

        let selectExactConformance =
            HirTypes.selectExactConformanceWithFacts (applications, constructors, fixedArrays, program, typeDefinitions)

        let interfaceTarget subject interfaceId interfaceArguments slot =
            selectExactConformance subject interfaceId interfaceArguments
            |> Option.bind (fun (conformance, _) ->
                conformance.MethodBindings
                |> List.tryFind (_.Slot >> (=) slot)
                |> Option.map _.Target)

        let directTakenLocal (value: HirExpression) =
            match value.Kind with
            | HirPass(index, Take, true, _, { Kind = HirLocal local }) -> Some(index, local)
            | _ -> None

        let invocationDependencies =
            Dictionary<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>()

        let directDisposition =
            directDispositionWithFacts (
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

        let analyzeDisposition (body: HirBody) (parameter: HirParameter) =
            let parameterLocal = parameter.LocalId

            let key =
                body.FunctionId, (body.Parameters |> List.findIndex (fun value -> value.LocalId = parameterLocal))

            let rec analyzeExpression inFailurePayload (value: HirExpression) =
                let many values =
                    values
                    |> List.map (analyzeExpression inFailurePayload)
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (Set.empty, Set.empty)

                let call target values =
                    let mutable nested = many values

                    for value in values do
                        match value.Kind with
                        | HirPass(index, Take, _, _, { Kind = HirClosedThunk(thunk, captures, _, _) }) ->
                            for _, capture in captures do
                                match directTakenLocal capture with
                                | Some(captureIndex, local) when local = parameterLocal ->
                                    match directDisposition target with
                                    | Some disposition -> nested <- Set.add disposition (fst nested), snd nested
                                    | None ->
                                        let known =
                                            match invocationDependencies.TryGetValue key with
                                            | true, values -> values
                                            | _ -> Set.empty

                                        invocationDependencies[key] <-
                                            Set.add ((target, index), (thunk, captureIndex)) known
                                | _ -> ()
                        | _ -> ()

                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match directDisposition target with
                            | Some disposition -> Set.add disposition dispositions, dependencies
                            | None -> dispositions, Set.add (target, index) dependencies)
                        nested

                match value.Kind with
                | HirTransfer(true, _, { Kind = HirLocal local }) when local = parameterLocal ->
                    if inFailurePayload then
                        Set.singleton Returned, Set.empty
                    else
                        Set.empty, Set.empty
                | HirCall(target, _, _, values) -> call target values
                | HirCallableCall(callable, _, _, values) ->
                    let dispositions, dependencies = many (callable :: values)

                    match directTakenLocal callable with
                    | Some(_, local) when local = parameterLocal ->
                        Set.add (Invoked parameter.Type) dispositions, dependencies
                    | _ -> dispositions, dependencies
                | HirListAdd(_, receiver, added, _, _, _, HirPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.union receiverDispositions addedDispositions, Set.union receiverDependencies addedDependencies
                | HirListAdd(_, receiver, added, _, _, _, HirCapture) -> many [ receiver; added ]
                | HirSmallListSet(receiver, index, added, _, _, _, HirPropagate _) ->
                    let receiverDispositions, receiverDependencies = analyzeExpression false receiver
                    let indexDispositions, indexDependencies = analyzeExpression false index
                    let addedDispositions, addedDependencies = analyzeExpression true added

                    Set.unionMany [ receiverDispositions; indexDispositions; addedDispositions ],
                    Set.unionMany [ receiverDependencies; indexDependencies; addedDependencies ]
                | HirSmallListSet(receiver, index, added, _, _, _, HirCapture) -> many [ receiver; index; added ]
                | HirInterfaceCall(subject, interfaceId, slot, _, _, values, interfaceArguments) ->
                    interfaceTarget subject interfaceId interfaceArguments slot
                    |> Option.map (fun target -> call target values)
                    |> Option.toList
                    |> List.fold
                        (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                            Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                        (many values)
                | HirBoxCreate(_, _, values) ->
                    values
                    |> List.choose directTakenLocal
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                        (many values)
                | HirStructuredCallbackScope(_, values) ->
                    let dispositions, dependencies = many values

                    values
                    |> List.indexed
                    |> List.choose (fun (index, value) ->
                        match value.Kind with
                        | HirPass(_, Take, true, _, { Kind = HirLocal local })
                        | HirTransfer(true, _, { Kind = HirLocal local }) -> Some(index, local)
                        | _ -> None)
                    |> List.filter (snd >> (=) parameterLocal)
                    |> List.fold
                        (fun (dispositions, dependencies) (index, _) ->
                            match index with
                            | 1 -> Set.add (EnvironmentDischarged parameter.Type) dispositions, dependencies
                            | _ -> dispositions, dependencies)
                        (dispositions, dependencies)
                | HirFail(_, nested, _, HirPropagate _) -> analyzeExpression true nested
                | HirFail(_, nested, _, HirCapture) -> analyzeExpression false nested
                | HirTransfer(_, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _, _) -> analyzeExpression inFailurePayload nested
                | HirBinary(left, _, right) -> many [ left; right ]
                | HirProduct(_, fields) -> fields |> List.map snd |> many
                | HirFixedArray values -> many values
                | HirFixedArrayRepeat(value, _) -> analyzeExpression inFailurePayload value
                | HirSumCase(_, _, values) -> many values
                | HirMatch(subject, _, arms, _) ->
                    subject
                    :: (arms
                        |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                    |> many
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirTryResult(({ Kind = HirLocal local } as nested), _, _, _, _, _, _, HirPropagate _) when
                    local = parameterLocal
                    ->
                    let dispositions, dependencies = analyzeExpression inFailurePayload nested
                    Set.add Returned dispositions, dependencies
                | HirAttempt(nested, _, _, _, _)
                | HirTryResult(nested, _, _, _, _, _, _, _)
                | HirAwait(_, nested) -> analyzeExpression inFailurePayload nested
                | _ -> Set.empty, Set.empty

            let rec statement =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _) -> analyzeExpression false value
                | HirFieldAssignment(target, value, _) ->
                    let firstRead, firstTake = analyzeExpression false target
                    let secondRead, secondTake = analyzeExpression false value
                    Set.union firstRead secondRead, Set.union firstTake secondTake
                | HirIf(condition, yes, no, _) ->
                    sequence (HirExpressionStatement(condition, condition.Origin) :: yes @ no)
                | HirWhile(condition, nested, _) ->
                    sequence (HirExpressionStatement(condition, condition.Origin) :: nested)
                | HirLoop(nested, _)
                | HirAwaitFor(nested, _)
                | HirBlock(nested, _) -> sequence nested
                | HirUse(_, _, target, value, _) ->
                    let dispositions, dependencies = analyzeExpression false value

                    match value.Kind with
                    | HirLocal local
                    | HirTransfer(true, _, { Kind = HirLocal local }) when local = parameterLocal ->
                        let disposition =
                            match target with
                            | StaticCleanupTarget target -> Discharged target
                            | CallableEnvironmentCleanupTarget typeId -> EnvironmentDischarged typeId

                        Set.add disposition dispositions, dependencies
                    | _ ->
                        match value.Kind with
                        | HirUnary(HirOwnedArrayFromList,
                                   { Kind = HirPass(_, Take, true, _, { Kind = HirLocal local }) }) when
                            local = parameterLocal
                            ->
                            Set.add (Transferred value.Type) dispositions, dependencies
                        | _ -> dispositions, dependencies
                | HirDefer(_, target, captures, _) when
                    captures
                    |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
                    ->
                    (directDisposition target |> Option.toList |> Set.ofList), Set.empty
                | _ -> Set.empty, Set.empty

            and sequence statements =
                statements
                |> List.map statement
                |> List.fold
                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                        Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                    (Set.empty, Set.empty)

            sequence body.Statements

        let dispositionCopy =
            HirTypes.dispositionCopyWithFacts (builtins, fixedArrays, typeDefinitions)

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)

        let dispositionAnalyses =
            dispositionBodies
            |> Map.toList
            |> List.collect (fun (functionId, body) ->
                body.Parameters
                |> List.mapi (fun index parameter -> index, parameter)
                |> List.filter (fun (_, parameter) ->
                    body.FailureType.IsSome
                    && not (body.FailureType |> Option.exists isBox)
                    && parameter.Mode = Take
                    && not (dispositionCopy Set.empty parameter.Type))
                |> List.map (fun (index, parameter) -> (functionId, index), analyzeDisposition body parameter))
            |> Map.ofList

        let dispositionOwnerTypes =
            dispositionBodies
            |> Map.toList
            |> List.collect (fun (functionId, body) ->
                body.Parameters
                |> List.mapi (fun index parameter -> (functionId, index), parameter.Type))
            |> Map.ofList

        let initialDispositionSummaries =
            program.ImportedFunctions
            |> List.collect (fun imported ->
                imported.TakeFailureDispositions
                |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
            |> List.fold (fun state (key, values) -> Map.add key values state) Map.empty

        let directDisposition =
            directDispositionWithFacts (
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

        let verifiedDispositionSummaries =
            OwnershipObligations.resolveTakeFailureDispositions
                id
                directDisposition
                (invocationDependencies
                 |> Seq.map (fun pair -> pair.Key, pair.Value)
                 |> Map.ofSeq)
                dispositionOwnerTypes
                initialDispositionSummaries
                dispositionAnalyses

        let dispositionCopy =
            HirTypes.dispositionCopyWithFacts (builtins, fixedArrays, typeDefinitions)

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)

        let invalidTakeFailureDispositions =
            dispositionBodies
            |> Map.exists (fun functionId body ->
                let expected =
                    body.Parameters
                    |> List.mapi (fun index parameter -> index, parameter)
                    |> List.choose (fun (index, parameter) ->
                        if
                            body.FailureType.IsSome
                            && not (body.FailureType |> Option.exists isBox)
                            && parameter.Mode = Take
                            && not (dispositionCopy Set.empty parameter.Type)
                        then
                            let key = functionId, index

                            let values =
                                match Map.tryFind key dispositionAnalyses with
                                | Some(_, dependencies) when
                                    dependencies
                                    |> Set.forall (fun dependency ->
                                        Map.tryFind dependency verifiedDispositionSummaries
                                        |> Option.exists (Set.isEmpty >> not))
                                    ->
                                    Map.tryFind key verifiedDispositionSummaries |> Option.defaultValue Set.empty
                                | _ -> Set.empty

                            Some(index, values |> Set.toList)
                        else
                            None)

                expected <> body.TakeFailureDispositions
                || expected |> List.exists (snd >> List.isEmpty))

        let bodyRoles =
            (allBodies
             |> List.map (fun body -> body.FunctionId, (body.Parameters |> List.map _.Role)))
            @ (program.FunctionApplications
               |> List.choose (fun application ->
                   Map.tryFind application.TemplateFunctionId applicationTemplates
                   |> Option.map (fun template ->
                       application.FunctionId, (template.Body.Parameters |> List.map _.Role))))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
            |> Map.ofList

        let bodyRelations =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.Relations))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.Relations))
            @ (program.Interfaces
               |> List.collect _.Methods
               |> List.map (fun method' -> method'.FunctionId, method'.Relations))
            |> Map.ofList

        let bodyAccessSummaries =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.AccessSummary))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.AccessSummary))
            @ (program.Interfaces
               |> List.collect _.Methods
               |> List.map (fun method' -> method'.FunctionId, method'.AccessSummary))
            |> Map.ofList

        let bodyDispositions =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.TakeFailureDispositions))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
            |> Map.ofList

        let bodyReceivers =
            ((dispositionBodies |> Map.values |> Seq.toList)
             |> List.map (fun body -> body.FunctionId, body.HasReceiver))
            @ (program.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.HasReceiver))
            |> Map.ofList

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

        let callSignatures =
            program.FunctionApplications
            |> List.choose (fun application ->
                Map.tryFind application.TemplateFunctionId applicationTemplates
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
                            (template.Body.Parameters |> List.map _.Mode,
                             template.Body.Parameters |> List.map (_.Type >> substitute substitution),
                             substitute substitution template.Body.ResultType,
                             template.Body.FailureType |> Option.map (substitute substitution))
                        )))
            |> List.fold
                (fun signatures (functionId, signature) -> Map.add functionId signature signatures)
                bodySignatures

        let callExecutionRows =
            [ yield! allBodies |> List.map (fun body -> body.FunctionId, body.PublishedExecution)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.Execution)
              yield!
                  program.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, method'.Execution) ]

        let mutable invalidCallExecutionMetadata =
            callExecutionRows
            |> List.groupBy fst
            |> List.exists (fun (_, rows) -> rows |> List.map snd |> List.distinct |> List.length <> 1)

        let mutable callExecutions = callExecutionRows |> List.distinctBy fst |> Map.ofList

        let mutable callExecutionsChanged = true

        while callExecutionsChanged do
            callExecutionsChanged <- false

            for application in program.FunctionApplications do
                match
                    Map.tryFind application.TemplateFunctionId callExecutions,
                    Map.tryFind application.FunctionId callExecutions
                with
                | Some expected, None ->
                    callExecutions <- Map.add application.FunctionId expected callExecutions
                    callExecutionsChanged <- true
                | Some expected, Some actual when expected <> actual -> invalidCallExecutionMetadata <- true
                | _ -> ()

        invalidCallExecutionMetadata <-
            invalidCallExecutionMetadata
            || (program.FunctionApplications
                |> List.exists (fun application ->
                    not (callExecutions.ContainsKey application.FunctionId)
                    || not (callExecutions.ContainsKey application.TemplateFunctionId)))

        let callUnsafeObligations =
            [ yield! allBodies |> List.map (fun body -> body.FunctionId, body.UnsafeCallerObligation)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.UnsafeCallerObligation)
              yield!
                  program.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId applicationTemplates
                      |> Option.map (fun template -> application.FunctionId, template.Body.UnsafeCallerObligation)) ]
            |> Map.ofList

        let mutable callRuntimeHostEntries =
            [ yield!
                  program.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, method'.EntersRuntimeHost)
              yield!
                  program.ImportedFunctions
                  |> List.map (fun imported -> imported.FunctionId, imported.EntersRuntimeHost)
              yield! allBodies |> List.map (fun body -> body.FunctionId, body.EntersRuntimeHost) ]
            |> Map.ofList

        let mutable callRuntimeHostEntriesChanged = true

        while callRuntimeHostEntriesChanged do
            callRuntimeHostEntriesChanged <- false

            for application in program.FunctionApplications do
                match Map.tryFind application.TemplateFunctionId callRuntimeHostEntries with
                | Some expected when Map.tryFind application.FunctionId callRuntimeHostEntries <> Some expected ->
                    callRuntimeHostEntries <- Map.add application.FunctionId expected callRuntimeHostEntries
                    callRuntimeHostEntriesChanged <- true
                | _ -> ()

        // Scalar metadata owns only its interface/conformance parameters. Raw
        // operator typing and normalized value checks remain in the Meta owner.
        let scalarConst
            (parameters: HirGenericParameter list)
            (available: HirConstraint list)
            typeId
            (value: HirExpression)
            =
            let budget = Meta.constantBudget ()

            let owned =
                parameters
                |> List.map (fun parameter -> parameter.TypeId, parameter.Kind)
                |> Map.ofList

            HirTypes.tryScalarConstantTerm budget value
            |> Option.exists (fun term ->
                let pending = Stack<ScalarConstantTerm>()
                pending.Push term
                let mutable valid = value.Type = typeId && term.ValueType = typeId

                while valid && pending.Count > 0 do
                    budget.Remaining <- budget.Remaining - 1

                    if budget.Remaining < 0 then
                        valid <- false
                    else
                        let current = pending.Pop()

                        match current.Expression with
                        | ScalarValue _ -> ()
                        | ScalarAssociatedConstant selection ->
                            valid <-
                                HirTypes.validConstantSelection
                                    activeAssociatedSubstitutions
                                    parameters
                                    available
                                    selection
                                    current.ValueType
                        | ScalarParameter parameter ->
                            valid <- Map.tryFind parameter owned = Some(ConstKind current.ValueType)
                        | ScalarUnary(_, operand) -> pending.Push operand
                        | ScalarBinary(left, _, right) ->
                            pending.Push right
                            pending.Push left

                valid
                && (match HirTypes.normalizeConstant activeAssociatedSubstitutions Map.empty term with
                    | Some normalized -> normalized = term
                    | None -> false))

        let effectiveMethodRelations selected method' =
            RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
            |> Result.toOption

        let validBoundaryPath =
            HirTypes.validBoundaryPathWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let validRelationApplication (method': HirInterfaceMethod) (application: AssociatedRelationApplication) =
            let offset = if method'.HasReceiver then 1 else 0

            let valid place =
                let rootType =
                    match place.Root with
                    | ReceiverRoot when method'.HasReceiver -> List.tryHead method'.ParameterTypes
                    | EnvironmentRoot -> None
                    | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) method'.ParameterTypes
                    | ResultRoot -> Some method'.ResultType
                    | _ -> None

                rootType |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path)

            valid application.Target && valid application.Source

        let validAssociatedDescriptor descriptor =
            RelationDescriptor.validateSignature true [ Change ] [ false ] descriptor
            |> List.isEmpty
            && (descriptor
                |> RelationDescriptor.relations
                |> List.collect RelationDescriptor.places
                |> List.forall (fun place ->
                    match place.Root with
                    | ResultRoot
                    | ReceiverRoot -> true
                    | EnvironmentRoot -> false
                    | ParameterRoot _ -> false))

        let bodyEffectFacts =
            bodyEffectFactsWithFacts (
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
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let validBlocking = validBlocking

        let invalidEffectMetadata =
            (allBodies
             |> List.exists (fun body ->
                 not (validBlocking body.NonBlocking body.Blocking)
                 || not (
                     EffectFacts.within
                         { Domains = body.Effects
                           Blocking = body.Blocking }
                         (bodyEffectFacts body.FunctionId)
                 )))
            || (program.ImportedFunctions
                |> List.exists (fun function' -> not (validBlocking function'.NonBlocking function'.Blocking)))
            || (program.Interfaces
                |> List.collect _.Methods
                |> List.exists (fun method' -> not (validBlocking method'.NonBlocking method'.Blocking)))
            || (program.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | HirCallable contract -> Some contract
                    | _ -> None)
                |> List.exists (fun contract -> not (validBlocking contract.NonBlocking contract.Blocking)))

        let bodyExitSafe =
            bodyExitSafeWithFacts (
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
                cleanupBodySafeCache,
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
            bodyNonBlockingWithFacts (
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

        let directDisposition =
            directDispositionWithFacts (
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

        let dispositionCopy =
            HirTypes.dispositionCopyWithFacts (builtins, fixedArrays, typeDefinitions)

        let effectBodySafe =
            effectBodySafeWithFacts (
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

        let expandInterfaceConstraints =
            HirRelations.expandInterfaceConstraintsWithFacts (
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
                interfacesById,
                program,
                tupleTypesById,
                tupleTypesByShape
            )

        let isBox = HirTypes.isBoxWithFacts (typeDefinitions)
        let isNever = HirTypes.isNeverWithFacts (program, typeDefinitions)

        let selectExactConformanceIn =
            HirTypes.selectExactConformanceInWithFacts (applications, constructors, fixedArrays, program)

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

        let validBoundaryDescriptor =
            HirTypes.validBoundaryDescriptorWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let validType = HirTypes.validTypeWithFacts (builtins, userTypes)

        // Interface arguments are authenticated against parameter roles; scalar
        // catalog identities are never admitted as ordinary runtime types.
        let validInterfaceArguments
            (parameters: HirGenericParameter list)
            (available: HirConstraint list)
            interfaceId
            arguments
            =
            match Map.tryFind interfaceId interfacesById with
            // A structural predicate row (`requires T: Copy`) takes no interface arguments.
            | None when BuiltinPredicateIdentity.isPredicate interfaceId -> List.isEmpty arguments
            | Some required when required.Parameters.Length = List.length arguments ->
                List.zip required.Parameters arguments
                |> List.forall (fun (parameter, argument) ->
                    match parameter.Kind with
                    | ConstKind expected ->
                        match Map.tryFind argument activeAssociatedSubstitutions.Constants with
                        | Some term ->
                            term.ValueType = expected
                            && HirTypes.validSignatureConstants
                                activeAssociatedSubstitutions
                                parameters
                                available
                                [ argument ]
                        | None ->
                            parameters
                            |> List.exists (fun owned -> owned.TypeId = argument && owned.Kind = ConstKind expected)
                    | ConcreteTypeKind ->
                        validType argument
                        && not (Map.containsKey argument activeAssociatedSubstitutions.Constants)
                        && (SemanticTypeCatalog.tryParameter activeAssociatedSubstitutions.Catalog argument
                            |> Option.forall (fun owned -> owned.Kind = ConcreteTypeKind))
                    | ConstructorKind arity ->
                        (constructors
                         |> Map.tryFind argument
                         |> Option.exists (fun item -> item.HoleCount = arity))
                        || (parameters
                            |> List.exists (fun owned -> owned.TypeId = argument && owned.Kind = ConstructorKind arity)))
            | _ -> false

        let sameDefaultType (interface': HirInterface) expected actual =
            expected = actual
            || (Map.tryFind expected applications
                |> Option.exists (fun application ->
                    Map.containsKey application.TemplateTypeId associatedSlots
                    && actual = application.TemplateTypeId
                    && application.Arguments = interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)))

        let sameDefaultFailure interface' expected actual =
            match expected, actual with
            | None, None -> true
            | Some expected, Some actual -> sameDefaultType interface' expected actual
            | _ -> false

        let invalidInterfaceMetadata =
            (allBodies
             |> List.exists (fun body ->
                 RelationDescriptor.validateSignature
                     body.HasReceiver
                     (body.Parameters |> List.map _.Mode)
                     (HirTypeDefinition.writeTokens typeDefinitions (body.Parameters |> List.map _.Type))
                     body.Relations
                 |> List.isEmpty
                 |> not
                 || not (
                     validBoundaryDescriptor
                         body.HasReceiver
                         (body.Parameters |> List.map _.Type)
                         body.ResultType
                         body.Relations
                 )))
            || interfaceIds.Count <> program.Interfaces.Length
            || conformanceIds.Count <> program.Conformances.Length
            || (program.Conformances
                |> List.map (fun conformance ->
                    conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                |> Set.ofList
                |> Set.count)
               <> program.Conformances.Length
            || interfaceMethods.Count
               <> (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (program.Interfaces
                |> List.exists (fun interface' ->
                    interface'.FailureConversion
                    <> (Map.tryFind FromProtocol program.AuthenticatedProtocols = Some interface'.InterfaceId)
                    || interface'.AssociatedRelations.Length
                       <> (interface'.AssociatedRelations |> List.map fst |> Set.ofList |> Set.count)
                    || (interface'.AssociatedRelations
                        |> List.exists (fun (_, value) ->
                            match value with
                            | ExactRelation descriptor -> not (RelationDescriptor.isAssociatedPreset descriptor)
                            | ForwardedRelation -> false))
                    || (not interface'.Parameters.IsEmpty
                        && not (
                            not interface'.AssociatedConsts.IsEmpty
                            && interface'.Methods.IsEmpty
                            && interface'.AssociatedTypes.IsEmpty
                            && interface'.AssociatedConstructors.IsEmpty
                            && interface'.AssociatedRelations.IsEmpty
                        )
                        && not (
                            interface'.Parameters.Length = 1
                            && interface'.Constraints.IsEmpty
                            && interface'.AssociatedTypes.IsEmpty
                            && interface'.AssociatedConsts.IsEmpty
                            && interface'.AssociatedRelations.IsEmpty
                            && interface'.Methods.Length = 1
                            && interface'.Methods.Head.Parameters.IsEmpty
                            && not interface'.Methods.Head.HasReceiver
                            && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                            && not interface'.Methods.Head.HasDefault
                            && (if interface'.FailureConversion then
                                    interface'.Methods.Head.ParameterModes = [ Take ]
                                    && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    && interface'.Methods.Head.FailureType.IsNone
                                    && interface'.Methods.Head.Pure
                                    && interface'.Methods.Head.NoAlloc
                                    && interface'.Methods.Head.Execution = Direct
                                elif
                                    Map.tryFind TryFromProtocol program.AuthenticatedProtocols = Some
                                        interface'.InterfaceId
                                then
                                    interface'.Methods.Head.ParameterModes = [ Look ]
                                    && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    && interface'.Methods.Head.FailureType = Map.tryFind
                                        NumericConversionErrorType
                                        program.AuthenticatedTypes
                                    && interface'.Methods.Head.Pure
                                    && interface'.Methods.Head.NoAlloc
                                    && interface'.Methods.Head.Execution = Direct
                                else
                                    interface'.Methods.Head.ParameterModes = [ Take ]
                                    && interface'.Methods.Head.ResultType = builtins.Unit
                                    && interface'.Methods.Head.FailureType.IsNone)
                        ))
                    || (interface'.Constraints
                        |> List.exists (fun constraint' ->
                            (constraint'.Subject <> interface'.SelfTypeId
                             && not (
                                 interface'.Parameters
                                 |> List.exists (fun parameter ->
                                     parameter.TypeId = constraint'.Subject && parameter.Kind = ConcreteTypeKind)
                             ))
                            || not (
                                interfaceIds.Contains constraint'.InterfaceId
                                || BuiltinPredicateIdentity.isPredicate constraint'.InterfaceId
                            )
                            || not (
                                validInterfaceArguments
                                    ({ TypeId = interface'.SelfTypeId
                                       Kind = interface'.SelfKind }
                                     :: interface'.Parameters)
                                    interface'.Constraints
                                    constraint'.InterfaceId
                                    constraint'.Arguments
                            )))
                    || (interface'.AssociatedTypes
                        |> List.exists (fun (identity, defaultType) ->
                            not (validType identity) || defaultType |> Option.exists (validType >> not)))
                    || (interface'.AssociatedConstructors
                        |> List.exists (fun (parameter, defaultType) ->
                            match parameter.Kind with
                            | ConstructorKind arity ->
                                defaultType
                                |> Option.exists (fun typeId ->
                                    constructors |> Map.tryFind typeId |> Option.forall (_.HoleCount >> (<>) arity))
                            | _ -> true))
                    || (interface'.AssociatedConsts
                        |> List.map (fun (name, _, _) -> name)
                        |> List.distinct
                        |> List.length)
                       <> interface'.AssociatedConsts.Length
                    || (interface'.AssociatedConsts
                        |> List.exists (fun (name, typeId, value) ->
                            System.String.IsNullOrWhiteSpace name
                            || not (validType typeId)
                            || value
                               |> Option.exists (
                                   scalarConst
                                       ({ TypeId = interface'.SelfTypeId
                                          Kind = interface'.SelfKind }
                                        :: interface'.Parameters)
                                       ({ Subject = interface'.SelfTypeId
                                          InterfaceId = interface'.InterfaceId
                                          Arguments = interface'.Parameters |> List.map _.TypeId }
                                        :: interface'.Constraints)
                                       typeId
                                   >> not
                               )))
                    || (interface'.Methods
                        |> List.exists (fun method' ->
                            method'.HasDefault <> method'.DefaultImplementation.IsSome
                            || (method'.DefaultImplementation
                                |> Option.exists (fun target ->
                                    match Map.tryFind target applicationTemplates with
                                    | None -> true
                                    | Some template ->
                                        let expected =
                                            interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                                            @ (interface'.AssociatedTypes |> List.map fst)
                                            @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                            @ (method'.Parameters |> List.map _.TypeId)

                                        let actualParameterTypes = template.Body.Parameters |> List.map _.Type

                                        let parametersMatch =
                                            actualParameterTypes.Length = method'.ParameterTypes.Length
                                            && (List.zip actualParameterTypes method'.ParameterTypes
                                                |> List.forall (fun (actual, expected) ->
                                                    sameDefaultType interface' expected actual))

                                        (template.Parameters |> List.map _.TypeId) <> expected
                                        || template.Body.HasReceiver <> method'.HasReceiver
                                        || template.Body.UnsafeCallerObligation
                                        || (template.Body.Parameters |> List.map _.Role) <> method'.ParameterRoles
                                        || (template.Body.Parameters |> List.map _.Mode) <> method'.ParameterModes
                                        || not parametersMatch
                                        || not (
                                            sameDefaultType interface' method'.ResultType template.Body.ResultType
                                        )
                                        || not (
                                            sameDefaultFailure
                                                interface'
                                                method'.FailureType
                                                template.Body.FailureType
                                        )
                                        || (method'.Execution <> Selectable
                                            && template.Body.PublishedExecution <> method'.Execution)
                                        || not (RelationDescriptor.refines method'.Relations template.Body.Relations)
                                        || ((method'.Pure || method'.NoAlloc)
                                            && not (effectBodySafe method'.Pure Set.empty target))
                                        || (method'.NonBlocking && not (bodyNonBlocking Set.empty target))
                                        || (method'.NoPanic && not (bodyExitSafe true false Set.empty target))
                                        || (method'.NoTrap && not (bodyExitSafe false true Set.empty target))))
                            || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                            || (method'.Constraints
                                |> List.exists (fun constraint' ->
                                    not (
                                        method'.Parameters
                                        |> List.exists (fun parameter ->
                                            parameter.TypeId = constraint'.Subject
                                            && parameter.Kind = ConcreteTypeKind)
                                    )
                                    || not (
                                        interfaceIds.Contains constraint'.InterfaceId
                                        || BuiltinPredicateIdentity.isPredicate constraint'.InterfaceId
                                    )
                                    || not (
                                        validInterfaceArguments
                                            ({ TypeId = interface'.SelfTypeId
                                               Kind = interface'.SelfKind }
                                             :: interface'.Parameters
                                             @ method'.Parameters)
                                            (interface'.Constraints @ method'.Constraints)
                                            constraint'.InterfaceId
                                            constraint'.Arguments
                                    )))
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
                                              | Transferred typeId -> not (validType typeId)
                                              | Discharged target ->
                                                  directDisposition target <> Some(Discharged target)
                                              | EnvironmentDischarged typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = HirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true
                                              | Committed target ->
                                                  directDisposition target <> Some(Committed target)
                                              | Invoked typeId ->
                                                  match Map.tryFind typeId typeDefinitions with
                                                  | Some { Kind = HirCallable contract } ->
                                                      typeId <> method'.ParameterTypes[index]
                                                      || contract.Invocation <> Take
                                                  | _ -> true)))
                            || method'.RelationApplications.Length
                               <> (method'.RelationApplications |> List.map _.Name |> Set.ofList |> Set.count)
                            || (RelationDescriptor.validateSignature
                                    method'.HasReceiver
                                    method'.ParameterModes
                                    (HirTypeDefinition.writeTokens typeDefinitions method'.ParameterTypes)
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
                                            (HirTypeDefinition.writeTokens typeDefinitions method'.ParameterTypes)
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
                            || not (validType method'.ResultType)
                            || method'.ResultType = builtins.Allocator
                            || method'.FailureType
                               |> Option.exists (fun typeId ->
                                   not (validType typeId) || typeId = builtins.Allocator || isBox typeId)
                            || List.zip3 method'.ParameterTypes method'.ParameterRoles method'.ParameterModes
                               |> List.exists (fun (typeId, role, mode) ->
                                   (typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                                   || (isBox typeId && mode <> Take))
                            || (method'.ParameterTypes |> List.exists (validType >> not))))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    let invalidPrerequisites =
                        (not conformance.Constraints.IsEmpty
                         && not (
                             applications.ContainsKey conformance.TargetTypeId
                             || constructors.ContainsKey conformance.TargetTypeId
                         ))
                        || (conformance.Constraints
                            |> List.exists (fun prerequisite ->
                                not (
                                    conformance.Parameters
                                    |> List.exists (fun parameter -> parameter.TypeId = prerequisite.Subject)
                                )
                                || not (
                                    validInterfaceArguments
                                        conformance.Parameters
                                        conformance.Constraints
                                        prerequisite.InterfaceId
                                        prerequisite.Arguments
                                )))

                    match Map.tryFind conformance.InterfaceId interfacesById with
                    | None -> true
                    | Some _ when invalidPrerequisites -> true
                    | Some interface' ->
                        let slots = conformance.MethodBindings |> List.map _.Slot

                        let substitution =
                            (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                            @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                            @ (List.zip
                                (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                conformance.AssociatedConstructors)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        (match interface'.SelfKind with
                         | ConcreteTypeKind -> not (validType conformance.TargetTypeId)
                         | ConstructorKind arity ->
                             constructors
                             |> Map.tryFind conformance.TargetTypeId
                             |> Option.forall (_.HoleCount >> (<>) arity)
                         | ConstKind _ -> true)
                        || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                        || List.contains builtins.Allocator conformance.InterfaceArguments
                        || not (
                            validInterfaceArguments
                                conformance.Parameters
                                conformance.Constraints
                                conformance.InterfaceId
                                conformance.InterfaceArguments
                        )
                        || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                        || conformance.AssociatedConstructors.Length
                           <> interface'.AssociatedConstructors.Length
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
                        || (conformance.AssociatedTypes |> List.exists (validType >> not))
                        || (List.zip interface'.AssociatedConstructors conformance.AssociatedConstructors
                            |> List.exists (fun ((parameter, _), typeId) ->
                                match parameter.Kind with
                                | ConstructorKind arity ->
                                    constructors |> Map.tryFind typeId |> Option.forall (_.HoleCount >> (<>) arity)
                                | _ -> true))
                        || (interface'.Constraints
                            |> List.exists (fun prerequisite ->
                                let subject = substitute substitution prerequisite.Subject
                                let arguments = prerequisite.Arguments |> List.map (substitute substitution)

                                not (
                                    (conformance.Constraints
                                     |> List.exists (fun available ->
                                         available.Subject = subject
                                         && available.InterfaceId = prerequisite.InterfaceId
                                         && available.Arguments = arguments))
                                    || (program.Conformances
                                        |> List.exists (fun candidate ->
                                            candidate.TargetTypeId = subject
                                            && candidate.InterfaceId = prerequisite.InterfaceId
                                            && candidate.InterfaceArguments = arguments))
                                )))
                        || (List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                            |> List.exists (fun ((_, typeId, _), value) ->
                                let requiredType = substitute substitution typeId

                                value.Type <> requiredType
                                || not (validType requiredType)
                                || not (
                                    scalarConst
                                        conformance.Parameters
                                        ({ Subject = conformance.TargetTypeId
                                           InterfaceId = conformance.InterfaceId
                                           Arguments = conformance.InterfaceArguments }
                                         :: conformance.Constraints)
                                        requiredType
                                        value
                                )))
                        || (conformance.MethodBindings
                            |> List.exists (fun { Slot = slot; Target = target } ->
                                match Map.tryFind slot interfaceMethods with
                                | Some(interfaceId, _, method') when
                                    interfaceId = conformance.InterfaceId
                                    && method'.DefaultImplementation = Some target
                                    ->
                                    // Map/Filter/Collect defaults keep method
                                    // generics. Instantiating them here proves
                                    // Error: From against the unsubstituted
                                    // parameter (SEM095). Interface-level
                                    // default-template checks already validated
                                    // the body against the slot.
                                    false
                                | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                    let appliedDefault =
                                        method'.DefaultImplementation
                                        |> Option.exists (fun templateId ->
                                            Map.tryFind target functionApplicationsById
                                            |> Option.exists (fun application ->
                                                application.TemplateFunctionId = templateId))

                                    let targetParameters =
                                        match Map.tryFind target functionApplicationsById with
                                        | Some application ->
                                            let parameters =
                                                Map.tryFind application.TemplateFunctionId bodyGenericParameters
                                                |> Option.defaultValue []

                                            let ownerCount = parameters.Length - method'.Parameters.Length

                                            if
                                                parameters.Length <> application.Arguments.Length || ownerCount < 0
                                            then
                                                None
                                            elif
                                                (application.Arguments |> List.skip ownerCount)
                                                <> (method'.Parameters |> List.map _.TypeId)
                                            then
                                                None
                                            else
                                                List.zip (parameters |> List.skip ownerCount) method'.Parameters
                                                |> List.map (fun (parameter, expected) ->
                                                    { parameter with
                                                        TypeId = expected.TypeId })
                                                |> Some
                                        | None ->
                                            let parameters =
                                                Map.tryFind target bodyGenericParameters |> Option.defaultValue []

                                            if parameters.Length < conformance.Parameters.Length then
                                                None
                                            else
                                                Some(parameters |> List.skip conformance.Parameters.Length)

                                    let matchingParameters =
                                        targetParameters
                                        |> Option.exists (fun parameters ->
                                            parameters.Length = method'.Parameters.Length
                                            && List.map _.Kind parameters = List.map _.Kind method'.Parameters)

                                    let targetParameters = targetParameters |> Option.defaultValue []

                                    let methodSubstitution =
                                        if matchingParameters then
                                            List.zip
                                                (method'.Parameters |> List.map _.TypeId)
                                                (targetParameters |> List.map _.TypeId)
                                            |> List.fold
                                                (fun current (source, target) -> Map.add source target current)
                                                substitution
                                        else
                                            substitution

                                    let invalid =
                                        not matchingParameters
                                        || (let application = Map.tryFind target functionApplicationsById

                                            let templateId =
                                                application
                                                |> Option.map _.TemplateFunctionId
                                                |> Option.defaultValue target

                                            program.FunctionTemplates
                                            |> List.tryFind (fun template -> template.Body.FunctionId = templateId)
                                            |> Option.exists (fun template ->
                                                let bindings =
                                                    match application with
                                                    | Some application when
                                                        template.Parameters.Length = application.Arguments.Length
                                                        ->
                                                        List.zip
                                                            (template.Parameters |> List.map _.TypeId)
                                                            application.Arguments
                                                        |> Map.ofList
                                                    | _ -> Map.empty

                                                let residualSubjects =
                                                    match application with
                                                    | Some application when
                                                        template.Parameters.Length = application.Arguments.Length
                                                        ->
                                                        application.Arguments
                                                        |> List.filter (fun argument ->
                                                            template.Parameters
                                                            |> List.exists (fun parameter ->
                                                                parameter.TypeId = argument)
                                                            && argument <> conformance.TargetTypeId
                                                            && not (
                                                                List.contains argument conformance.AssociatedTypes
                                                            )
                                                            && not (
                                                                List.contains
                                                                    argument
                                                                    conformance.InterfaceArguments
                                                            )
                                                            && not (
                                                                conformance.Parameters
                                                                |> List.exists (fun parameter ->
                                                                    parameter.TypeId = argument)
                                                            ))
                                                        |> Set.ofList
                                                    | _ -> Set.empty

                                                template.Constraints
                                                |> List.exists (fun requirement ->
                                                    let subject = substitute bindings requirement.Subject

                                                    let arguments =
                                                        requirement.Arguments |> List.map (substitute bindings)

                                                    not (residualSubjects.Contains subject)
                                                    && (let available =
                                                            expandInterfaceConstraints (
                                                                [ conformance.TargetTypeId,
                                                                  conformance.InterfaceId,
                                                                  conformance.InterfaceArguments ]
                                                                @ (conformance.Constraints
                                                                   |> List.map (fun value ->
                                                                       value.Subject,
                                                                       value.InterfaceId,
                                                                       value.Arguments))
                                                                @ (interface'.Constraints
                                                                   |> List.map (fun value ->
                                                                       substitute methodSubstitution value.Subject,
                                                                       value.InterfaceId,
                                                                       value.Arguments
                                                                       |> List.map (substitute methodSubstitution)))
                                                                @ (method'.Constraints
                                                                   |> List.map (fun value ->
                                                                       substitute methodSubstitution value.Subject,
                                                                       value.InterfaceId,
                                                                       value.Arguments
                                                                       |> List.map (substitute methodSubstitution)))
                                                            )

                                                        not (
                                                            (arguments.Length = 1
                                                             && arguments.Head = subject
                                                             && Map.tryFind
                                                                 FromProtocol
                                                                 program.AuthenticatedProtocols = Some
                                                                 requirement.InterfaceId)
                                                            || List.contains
                                                                (subject, requirement.InterfaceId, arguments)
                                                                available
                                                            || (selectExactConformanceIn
                                                                    typeDefinitions
                                                                    available
                                                                    subject
                                                                    requirement.InterfaceId
                                                                    arguments
                                                                |> Option.isSome)
                                                        )))))
                                        || Map.tryFind target bodyRoles <> Some method'.ParameterRoles
                                        || Map.tryFind target bodyDispositions
                                           <> Some(
                                               method'.TakeFailureDispositions
                                               |> List.map (fun (index, values) ->
                                                   index,
                                                   values
                                                   |> List.map (function
                                                       | Transferred typeId ->
                                                           Transferred(substitute methodSubstitution typeId)
                                                       | value -> value))
                                           )
                                        || (effectiveMethodRelations conformance.AssociatedRelations method'
                                            |> Option.bind (fun expected ->
                                                if
                                                    method'.HasReceiver
                                                    && Map.tryFind target bodyReceivers = Some false
                                                then
                                                    RelationDescriptor.receiverAsFirstParameter expected
                                                    |> Result.toOption
                                                else
                                                    Some expected)
                                            |> Option.forall (fun expected ->
                                                // Instantiated Echo defaults can infer extra
                                                // Owned facts the empty slot cannot name.
                                                // Inherent Span returns still have to match.
                                                not (
                                                    appliedDefault && (RelationDescriptor.relations expected).IsEmpty
                                                )
                                                && (Map.tryFind target bodyRelations
                                                    |> Option.exists (RelationDescriptor.refines expected)
                                                    |> not)))
                                        || (method'.AccessSummary |> AccessSummary.accesses |> List.isEmpty |> not
                                            && (Map.tryFind target bodyAccessSummaries
                                                |> Option.exists (AccessSummary.refines method'.AccessSummary)
                                                |> not))
                                        || ((method'.Pure || method'.NoAlloc)
                                            && not (effectBodySafe method'.Pure Set.empty target))
                                        || (method'.NonBlocking && not (bodyNonBlocking Set.empty target))
                                        || (method'.NoPanic && not (bodyExitSafe true false Set.empty target))
                                        || (method'.NoTrap && not (bodyExitSafe false true Set.empty target))
                                        || (match Map.tryFind target callSignatures with
                                            | Some(modes, parameters, result, failure) ->
                                                let expectedFailure =
                                                    method'.FailureType |> Option.map (substitute methodSubstitution)

                                                modes <> method'.ParameterModes
                                                || parameters
                                                   <> (method'.ParameterTypes
                                                       |> List.map (substitute methodSubstitution))
                                                || result <> substitute methodSubstitution method'.ResultType
                                                || (failure <> expectedFailure
                                                    && not (
                                                        failure.IsNone && expectedFailure |> Option.exists isNever
                                                    ))
                                            | None -> true)

                                    invalid
                                | _ -> true))))

        let conformanceRelationMismatches =
            program.Conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    match Map.tryFind slot interfaceMethods, Map.tryFind target dispositionBodies with
                    | Some(interfaceId, _, method'), Some body when
                        interfaceId = conformance.InterfaceId
                        && method'.DefaultImplementation <> Some target
                        && not (
                            method'.DefaultImplementation
                            |> Option.exists (fun templateId ->
                                Map.tryFind target functionApplicationsById
                                |> Option.exists (fun application -> application.TemplateFunctionId = templateId))
                        )
                        ->
                        effectiveMethodRelations conformance.AssociatedRelations method'
                        |> Option.bind (fun expected ->
                            if method'.HasReceiver && not body.HasReceiver then
                                RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                            else
                                Some expected)
                        |> Option.filter (fun expected -> not (RelationDescriptor.refines expected body.Relations))
                        |> Option.map (fun _ -> body.Origin, body.Name)
                    | _ -> None))

        let invalidInterfaceMetadataDetail =
            if not invalidInterfaceMetadata then
                None
            elif interfaceIds.Count <> program.Interfaces.Length then
                Some "duplicate interface identities"
            elif conformanceIds.Count <> program.Conformances.Length then
                Some "duplicate conformance identities"
            elif
                (program.Conformances
                 |> List.map (fun conformance ->
                     conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                 |> Set.ofList
                 |> Set.count)
                <> program.Conformances.Length
            then
                Some "duplicate conformance targets"
            elif
                interfaceMethods.Count
                <> (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            then
                Some "duplicate interface method identities"
            else
                let methodFailure =
                    program.Interfaces
                    |> List.tryPick (fun interface' ->
                        if
                            interface'.FailureConversion
                            <> (Map.tryFind FromProtocol program.AuthenticatedProtocols = Some interface'.InterfaceId)
                        then
                            Some $"interface#{InterfaceId.value interface'.InterfaceId} failure-conversion identity"
                        elif
                            not interface'.Parameters.IsEmpty
                            && not (
                                not interface'.AssociatedConsts.IsEmpty
                                && interface'.Methods.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConstructors.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                            )
                            && not (
                                interface'.Parameters.Length = 1
                                && interface'.Constraints.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConsts.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                                && interface'.Methods.Length = 1
                                && interface'.Methods.Head.Parameters.IsEmpty
                                && not interface'.Methods.Head.HasReceiver
                                && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                                && not interface'.Methods.Head.HasDefault
                            )
                        then
                            Some $"interface#{InterfaceId.value interface'.InterfaceId} parameterized shape"
                        else
                            interface'.Methods
                            |> List.tryPick (fun method' ->
                                if not method'.Constraints.IsEmpty then
                                    method'.Constraints
                                    |> List.tryFind (fun constraint' ->
                                        not (
                                            method'.Parameters
                                            |> List.exists (fun parameter ->
                                                parameter.TypeId = constraint'.Subject
                                                && parameter.Kind = ConcreteTypeKind)
                                        )
                                        || not (
                                            interfaceIds.Contains constraint'.InterfaceId
                                            || BuiltinPredicateIdentity.isPredicate constraint'.InterfaceId
                                        )
                                        || not (
                                            validInterfaceArguments
                                                ({ TypeId = interface'.SelfTypeId
                                                   Kind = interface'.SelfKind }
                                                 :: interface'.Parameters
                                                 @ method'.Parameters)
                                                (interface'.Constraints @ method'.Constraints)
                                                constraint'.InterfaceId
                                                constraint'.Arguments
                                        ))
                                    |> Option.map (fun constraint' ->
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} constraint subject=#{TypeId.value constraint'.Subject} interface#{InterfaceId.value constraint'.InterfaceId}")
                                elif not (validType method'.ResultType) then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} invalid result #{TypeId.value method'.ResultType}"
                                elif method'.ResultType = builtins.Allocator then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} allocator result"
                                elif
                                    method'.FailureType
                                    |> Option.exists (fun typeId ->
                                        not (validType typeId) || typeId = builtins.Allocator || isBox typeId)
                                then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} invalid failure"
                                elif method'.ParameterTypes |> List.exists (validType >> not) then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} invalid parameter type"
                                elif
                                    RelationDescriptor.validateSignature
                                        method'.HasReceiver
                                        method'.ParameterModes
                                        (HirTypeDefinition.writeTokens typeDefinitions method'.ParameterTypes)
                                        method'.Relations
                                    |> List.isEmpty
                                    |> not
                                    || not (
                                        validBoundaryDescriptor
                                            method'.HasReceiver
                                            method'.ParameterTypes
                                            method'.ResultType
                                            method'.Relations
                                    )
                                then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} method boundary"
                                elif
                                    effectiveMethodRelations interface'.AssociatedRelations method'
                                    |> Option.forall (fun relations ->
                                        not (
                                            RelationDescriptor.validateSignature
                                                method'.HasReceiver
                                                method'.ParameterModes
                                                (HirTypeDefinition.writeTokens typeDefinitions method'.ParameterTypes)
                                                relations
                                            |> List.isEmpty
                                        )
                                        || not (
                                            validBoundaryDescriptor
                                                method'.HasReceiver
                                                method'.ParameterTypes
                                                method'.ResultType
                                                relations
                                        ))
                                then
                                    Some
                                        $"interface#{InterfaceId.value interface'.InterfaceId} method#{FunctionId.value method'.FunctionId} associated relations"
                                else
                                    None))

                let conformanceFailure =
                    program.Conformances
                    |> List.tryPick (fun conformance ->
                        let invalidPrerequisites =
                            (not conformance.Constraints.IsEmpty
                             && not (
                                 applications.ContainsKey conformance.TargetTypeId
                                 || constructors.ContainsKey conformance.TargetTypeId
                             ))
                            || (conformance.Constraints
                                |> List.exists (fun prerequisite ->
                                    not (
                                        conformance.Parameters
                                        |> List.exists (fun parameter -> parameter.TypeId = prerequisite.Subject)
                                    )
                                    || not (
                                        validInterfaceArguments
                                            conformance.Parameters
                                            conformance.Constraints
                                            prerequisite.InterfaceId
                                            prerequisite.Arguments
                                    )))

                        if invalidPrerequisites then
                            let detail =
                                if
                                    not conformance.Constraints.IsEmpty
                                    && not (
                                        applications.ContainsKey conformance.TargetTypeId
                                        || constructors.ContainsKey conformance.TargetTypeId
                                    )
                                then
                                    "generic target required"
                                else
                                    conformance.Constraints
                                    |> List.tryPick (fun prerequisite ->
                                        if
                                            not (
                                                conformance.Parameters
                                                |> List.exists (fun parameter ->
                                                    parameter.TypeId = prerequisite.Subject)
                                            )
                                        then
                                            Some $"subject #{TypeId.value prerequisite.Subject} is not a parameter"
                                        elif
                                            not (
                                                validInterfaceArguments
                                                    conformance.Parameters
                                                    conformance.Constraints
                                                    prerequisite.InterfaceId
                                                    prerequisite.Arguments
                                            )
                                        then
                                            Some
                                                $"interface#{InterfaceId.value prerequisite.InterfaceId} arguments invalid"
                                        else
                                            None)
                                    |> Option.defaultValue "prerequisite"

                            Some
                                $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} {detail}"
                        else
                            match Map.tryFind conformance.InterfaceId interfacesById with
                            | None -> None
                            | Some interface' ->
                                let slots = conformance.MethodBindings |> List.map _.Slot

                                if slots.Length <> interface'.Methods.Length then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} slot count {slots.Length} vs methods {interface'.Methods.Length}"
                                elif
                                    (slots |> Set.ofList)
                                    <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                                then
                                    Some
                                        $"conformance#{ConformanceId.value conformance.ConformanceId} target=#{TypeId.value conformance.TargetTypeId} slot set mismatch"
                                else
                                    let substitution =
                                        (List.zip
                                            (interface'.Parameters |> List.map _.TypeId)
                                            conformance.InterfaceArguments)
                                        @ (List.zip
                                            (interface'.AssociatedTypes |> List.map fst)
                                            conformance.AssociatedTypes)
                                        @ (List.zip
                                            (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                                            conformance.AssociatedConstructors)
                                        |> Map.ofList
                                        |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                                    conformance.MethodBindings
                                    |> List.tryPick (fun { Slot = slot; Target = target } ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(interfaceId, _, method') when
                                            interfaceId = conformance.InterfaceId
                                            && method'.DefaultImplementation = Some target
                                            ->
                                            None
                                        | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                            let targetParameters =
                                                match Map.tryFind target functionApplicationsById with
                                                | Some application ->
                                                    let parameters =
                                                        Map.tryFind
                                                            application.TemplateFunctionId
                                                            bodyGenericParameters
                                                        |> Option.defaultValue []

                                                    let ownerCount = parameters.Length - method'.Parameters.Length

                                                    if
                                                        parameters.Length <> application.Arguments.Length
                                                        || ownerCount < 0
                                                    then
                                                        None
                                                    elif
                                                        (application.Arguments |> List.skip ownerCount)
                                                        <> (method'.Parameters |> List.map _.TypeId)
                                                    then
                                                        None
                                                    else
                                                        Some(parameters |> List.skip ownerCount)
                                                | None ->
                                                    let parameters =
                                                        Map.tryFind target bodyGenericParameters
                                                        |> Option.defaultValue []

                                                    if parameters.Length < conformance.Parameters.Length then
                                                        None
                                                    else
                                                        Some(parameters |> List.skip conformance.Parameters.Length)

                                            let matchingParameters =
                                                targetParameters
                                                |> Option.exists (fun parameters ->
                                                    parameters.Length = method'.Parameters.Length
                                                    && List.map _.Kind parameters = List.map
                                                        _.Kind
                                                        method'.Parameters)

                                            let methodSubstitution =
                                                if matchingParameters then
                                                    List.zip
                                                        (method'.Parameters |> List.map _.TypeId)
                                                        (targetParameters
                                                         |> Option.defaultValue []
                                                         |> List.map _.TypeId)
                                                    |> List.fold
                                                        (fun current (source, dest) -> Map.add source dest current)
                                                        substitution
                                                else
                                                    substitution

                                            if not matchingParameters then
                                                let application = Map.tryFind target functionApplicationsById

                                                Some
                                                    $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} target#{FunctionId.value target} matchingParameters application={application.IsSome} args={application
                                                                                                                                                                                                                                            |> Option.map (fun value -> value.Arguments.Length)
                                                                                                                                                                                                                                            |> Option.defaultValue -1} templateParams={application
                                                                                                                                                                                                                                                                                       |> Option.bind (fun value -> Map.tryFind value.TemplateFunctionId bodyGenericParameters)
                                                                                                                                                                                                                                                                                       |> Option.map List.length
                                                                                                                                                                                                                                                                                       |> Option.defaultValue -1} methodParams={method'.Parameters.Length}"
                                            elif Map.tryFind target bodyRoles <> Some method'.ParameterRoles then
                                                Some
                                                    $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} body roles"
                                            else
                                                match Map.tryFind target callSignatures with
                                                | None ->
                                                    Some
                                                        $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} missing call signature"
                                                | Some(modes, parameters, result, failure) ->
                                                    let expectedFailure =
                                                        method'.FailureType
                                                        |> Option.map (substitute methodSubstitution)

                                                    let expectedParameters =
                                                        method'.ParameterTypes
                                                        |> List.map (substitute methodSubstitution)

                                                    let expectedResult =
                                                        substitute methodSubstitution method'.ResultType

                                                    if modes <> method'.ParameterModes then
                                                        Some
                                                            $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} parameter modes"
                                                    elif parameters <> expectedParameters then
                                                        Some
                                                            $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} parameter types actual={parameters |> List.map TypeId.value} expected={expectedParameters |> List.map TypeId.value}"
                                                    elif result <> expectedResult then
                                                        let describe typeId =
                                                            match Map.tryFind typeId applications with
                                                            | Some application ->
                                                                let arguments =
                                                                    application.Arguments
                                                                    |> List.map TypeId.value
                                                                    |> List.map string
                                                                    |> String.concat ","

                                                                $"App(#{TypeId.value application.TemplateTypeId}[{arguments}])"
                                                            | None ->
                                                                match Map.tryFind typeId typeDefinitions with
                                                                | Some definition -> $"Def({definition.Name})"
                                                                | None -> $"#{TypeId.value typeId}"

                                                        let methodIndex =
                                                            interface'.Methods
                                                            |> List.tryFindIndex (fun value ->
                                                                value.FunctionId = slot)
                                                            |> Option.defaultValue -1

                                                        let actualDescription = describe result
                                                        let expectedDescription = describe expectedResult

                                                        Some
                                                            $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} index={methodIndex} result actual=#{TypeId.value result} {actualDescription} expected=#{TypeId.value expectedResult} {expectedDescription}"
                                                    elif
                                                        failure <> expectedFailure
                                                        && not (
                                                            failure.IsNone && expectedFailure |> Option.exists isNever
                                                        )
                                                    then
                                                        Some
                                                            $"conformance#{ConformanceId.value conformance.ConformanceId} method#{FunctionId.value slot} failure actual={failure |> Option.map TypeId.value} expected={expectedFailure |> Option.map TypeId.value}"
                                                    else
                                                        None
                                        | _ ->
                                            Some
                                                $"conformance#{ConformanceId.value conformance.ConformanceId} unknown method slot"))

                match methodFailure, conformanceFailure with
                | Some detail, _
                | None, Some detail -> Some detail
                | None, None -> Some "unclassified interface metadata"

        { ImportedFunctionsById = importedFunctionsById
          CleanupBodySafeCache = cleanupBodySafeCache
          BodyExitSafeCache = bodyExitSafeCache
          BodyNonBlockingCache = bodyNonBlockingCache
          EffectBodySafeCache = effectBodySafeCache
          InvalidTakeFailureDispositions = invalidTakeFailureDispositions
          BodyRoles = bodyRoles
          CallRelations = bodyRelations
          CallAccessSummaries = bodyAccessSummaries
          CallSignatures = callSignatures
          InvalidCallExecutionMetadata = invalidCallExecutionMetadata
          CallExecutions = callExecutions
          CallUnsafeObligations = callUnsafeObligations
          CallRuntimeHostEntries = callRuntimeHostEntries
          InvalidEffectMetadata = invalidEffectMetadata
          InvalidInterfaceMetadata = invalidInterfaceMetadata
          InvalidInterfaceMetadataDetail = invalidInterfaceMetadataDetail
          ConformanceRelationMismatches = conformanceRelationMismatches }

    let checkApplications
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            allBodies: HirBody list,
            allocatorConstrainedTypes: Set<TypeId>,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            boundaryApplicationTemplates: Map<TypeId, TypeId>,
            builtins: BuiltinTypes,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            importedFunctionsById: Map<FunctionId, HirImportedFunction>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            userTypes: Set<TypeId>
        ) : HirContractChecks =
        let rec patternDefinitions (pattern: HirPattern) =
            match pattern with
            | HirBinding(local, _) -> [ local ]
            | HirCasePattern(_, _, payload) -> payload |> List.collect patternDefinitions
            | HirProductPattern(_, fields) -> fields |> List.collect (snd >> patternDefinitions)
            | _ -> []

        let rec expressionDefinitions (expression: HirExpression) =
            match expression.Kind with
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirAtomicOperation(_, _, arguments)
            | HirIntegerNamed(_, arguments) -> arguments |> List.collect expressionDefinitions
            | HirInterfaceCall(_, _, _, _, _, arguments, _) -> arguments |> List.collect expressionDefinitions
            | HirTransfer(_, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _) -> expressionDefinitions operand
            | HirBinary(left, _, right) -> expressionDefinitions left @ expressionDefinitions right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> expressionDefinitions)
            | HirFixedArray values -> values |> List.collect expressionDefinitions
            | HirFixedArrayRepeat(value, _) -> expressionDefinitions value
            | HirSumCase(_, _, payload) -> payload |> List.collect expressionDefinitions
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                [ subjectLocal; resultLocal ]
                @ expressionDefinitions subject
                @ (arms
                   |> List.collect (fun arm ->
                       patternDefinitions arm.Pattern
                       @ (arm.Condition |> Option.map expressionDefinitions |> Option.defaultValue [])
                       @ expressionDefinitions arm.Value))
            | HirIs(subject, subjectLocal, pattern, resultLocal, _) ->
                [ subjectLocal; resultLocal ]
                @ expressionDefinitions subject
                @ patternDefinitions pattern
            | HirFail(local, value, _, _) -> local :: expressionDefinitions value
            | HirCatch(value, errorLocal, handler, resultLocal) ->
                errorLocal :: resultLocal :: expressionDefinitions value
                @ expressionDefinitions handler
            | HirAttempt(value, _, _, resultLocal, errorLocal) ->
                resultLocal :: errorLocal :: expressionDefinitions value
            | HirTryResult(value, _, _, _, _, resultLocal, _, _) -> resultLocal :: expressionDefinitions value
            | _ -> []

        let rec statementDefinitions (statement: HirStatement) =
            match statement with
            | HirLocalDeclaration(local, _, value, _) -> local :: expressionDefinitions value
            | HirUse(_, local, _, value, _) -> local :: expressionDefinitions value
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _) -> expressionDefinitions value
            | HirFieldAssignment(target, value, _) -> expressionDefinitions target @ expressionDefinitions value
            | HirReturn(local, value, _) -> local :: expressionDefinitions value
            | HirIf(condition, whenTrue, whenFalse, _) ->
                expressionDefinitions condition
                @ (whenTrue |> List.collect statementDefinitions)
                @ (whenFalse |> List.collect statementDefinitions)
            | HirWhile(condition, body, _) ->
                expressionDefinitions condition @ (body |> List.collect statementDefinitions)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect statementDefinitions
            | HirDefer _ -> []
            | _ -> []

        let rec statementCleanups (statement: HirStatement) =
            match statement with
            | HirDefer(cleanupId, _, _, _) -> [ cleanupId ]
            | HirUse(cleanupId, _, _, _, _) -> [ cleanupId ]
            | HirIf(_, whenTrue, whenFalse, _) ->
                (whenTrue |> List.collect statementCleanups)
                @ (whenFalse |> List.collect statementCleanups)
            | HirWhile(_, body, _)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect statementCleanups
            | _ -> []

        let isAllocatorImplementation =
            HirTypes.isAllocatorImplementationWithFacts (
                allocatorConstrainedTypes,
                boundaryApplicationTemplates,
                builtins,
                typeDefinitions
            )

        // Const recipe identities participate in the same containment graph as
        // structural shapes; otherwise a symbolic argument looks falsely closed.
        let constantChildren =
            program.ConstantArguments
            |> List.map (fun row ->
                let pending = Stack<ScalarConstantTerm>()
                let children = ResizeArray<TypeId>()
                pending.Push row.Term

                while pending.Count > 0 do
                    match pending.Pop().Expression with
                    | ScalarValue _ -> ()
                    | ScalarParameter parameter -> children.Add parameter
                    | ScalarAssociatedConstant selection ->
                        children.Add selection.Subject
                        children.AddRange selection.Arguments
                    | ScalarUnary(_, value) -> pending.Push value
                    | ScalarBinary(left, _, right) ->
                        pending.Push left
                        pending.Push right

                row.TypeId, Seq.toList children)
            |> Map.ofList

        let genericGraphTypes =
            Set.union userTypes (constantChildren |> Map.keys |> Set.ofSeq)

        let semanticTypeChildren identity =
            match Map.tryFind identity constantChildren with
            | Some children -> children
            | None ->
                HirTypes.semanticTypeChildrenWithFacts
                    (applications, constructors, fixedArrays, typeDefinitions)
                    identity

        let validFunctionApplicationMetadata =
            let functionTemplates =
                program.FunctionTemplates
                |> List.map (fun template -> template.Body.FunctionId, template)
                |> Map.ofList

            let interfaceMethods =
                program.Interfaces
                |> List.collect _.Methods
                |> List.map (fun method' -> method'.FunctionId, method')
                |> Map.ofList

            let genericTypes =
                (program.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.TypeAliases
                   |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
                @ (program.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (program.Conformances
                   |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
                @ (program.Interfaces
                   |> List.collect (fun interface' ->
                       interface'.SelfTypeId
                       :: ((interface'.Parameters |> List.map _.TypeId)
                           @ (interface'.AssociatedTypes |> List.map fst)
                           @ (interface'.AssociatedConstructors
                              |> List.map (fun (parameter, _) -> parameter.TypeId))
                           @ (interface'.Methods
                              |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
                |> Set.ofList

            let genericContainingTypes =
                SemanticTypeGraph.typesReaching genericGraphTypes semanticTypeChildren genericTypes

            let isClosedGenericArgument typeId =
                not (genericContainingTypes.Contains typeId)

            let containments =
                System.Collections.Generic.Dictionary<Map<TypeId, TypeId>, SemanticTypeGraph.Containment<TypeId>>()

            let containsTypeUnder substitutions needle root =
                let resolve typeId =
                    Map.tryFind typeId substitutions |> Option.defaultValue typeId

                let containment =
                    match containments.TryGetValue substitutions with
                    | true, cached -> cached
                    | false, _ ->
                        let cached =
                            SemanticTypeGraph.containment genericGraphTypes (semanticTypeChildren >> List.map resolve)

                        containments[substitutions] <- cached
                        cached

                SemanticTypeGraph.contains containment (resolve needle) (resolve root)

            let containsType = containsTypeUnder Map.empty

            let validGenerativeTemplate (template: HirFunctionTemplate) =
                match template.GenerativeParameter with
                | None -> template.Body.ConcurrencyPrimitive <> Some RuntimeHostEntry
                | Some marker ->
                    let escapingCallableContainsMarker =
                        typeDefinitions
                        |> Map.exists (fun typeId definition ->
                            match definition.Kind with
                            | HirCallable contract when contract.Escaping -> containsType marker typeId
                            | HirCFunctionPointer _ -> containsType marker typeId
                            | _ -> false)

                    let markerCount =
                        template.Parameters
                        |> List.filter (fun parameter -> parameter.TypeId = marker && parameter.Kind = ConcreteTypeKind)
                        |> List.length

                    let carriers =
                        template.Body.Parameters
                        |> List.filter (fun parameter ->
                            parameter.Role = Ordinary && containsType marker parameter.Type)

                    let validSupport =
                        template.Body.Parameters
                        |> List.forall (fun parameter ->
                            not (containsType marker parameter.Type)
                            || parameter.Role = Ordinary
                            || (parameter.Role = UsingCapability && parameter.Mode = Look))

                    let supportSubjects =
                        template.Body.Parameters
                        |> List.choose (fun parameter ->
                            if parameter.Role = UsingCapability && parameter.Mode = Look then
                                Some parameter.Type
                            else
                                None)
                        |> Set.ofList

                    let validCarrierDisposition =
                        template.Body.Parameters
                        |> List.tryFindIndex (fun parameter ->
                            parameter.Role = Ordinary && containsType marker parameter.Type)
                        |> Option.bind (fun index ->
                            template.Body.TakeFailureDispositions |> List.tryFind (fst >> (=) index))
                        |> Option.forall (fun (_, dispositions) ->
                            dispositions
                            |> List.forall (function
                                | Discharged _
                                | EnvironmentDischarged _
                                | Committed _
                                | Invoked _ -> true
                                | Returned
                                | Transferred _ -> false))

                    let validCarrier (parameter: HirParameter) =
                        match Map.tryFind parameter.Type typeDefinitions with
                        | Some { Kind = HirCallable contract } ->
                            parameter.Role = Ordinary
                            && parameter.Mode = Take
                            && contract.Scoped
                            && not contract.Escaping
                            && contract.Invocation = Take
                            && (contract.ParameterTypes |> List.exists (containsType marker))
                            && not (containsType marker contract.ResultType)
                            && (contract.FailureType |> Option.forall (containsType marker >> not))
                        | _ -> false

                    template.Body.ConcurrencyPrimitive = Some RuntimeHostEntry
                    && markerCount = 1
                    && carriers.Length = 1
                    && (carriers |> List.forall validCarrier)
                    && validSupport
                    && validCarrierDisposition
                    && not escapingCallableContainsMarker
                    && (template.Body.OwnerTypeId |> Option.forall (containsType marker >> not))
                    && not (containsType marker template.Body.ResultType)
                    && (template.Body.FailureType |> Option.forall (containsType marker >> not))
                    && (template.Constraints
                        |> List.forall (fun constraint' ->
                            (not (containsType marker constraint'.Subject)
                             && (constraint'.Arguments |> List.forall (containsType marker >> not)))
                            || supportSubjects.Contains constraint'.Subject))

            let templateGenerativeMarkers =
                program.FunctionTemplates |> List.choose _.GenerativeParameter

            let mintedGenerativeDomains =
                program.FunctionApplications
                |> List.choose (fun application ->
                    Map.tryFind application.TemplateFunctionId functionTemplates
                    |> Option.bind (fun template ->
                        template.GenerativeParameter
                        |> Option.bind (fun marker ->
                            template.Parameters
                            |> List.map _.TypeId
                            |> ScopedRuntimeDomain.tryMarkerIndex marker
                            |> Option.bind (fun index ->
                                application.GenerativeDomain
                                |> Option.filter (fun domain ->
                                    application.Arguments |> List.tryItem index = Some domain)))))

            let scopedGenerativeTypes = templateGenerativeMarkers @ mintedGenerativeDomains

            let generativeDomains =
                [ yield! templateGenerativeMarkers
                  yield! program.FunctionApplications |> List.choose _.GenerativeDomain ]
                |> List.distinct

            let mintedGenerativeDomainSet = mintedGenerativeDomains |> Set.ofList

            let occupiedGenerativeDomains =
                Set.unionMany
                    [ userTypes
                      program.TypeApplications |> List.map _.TypeId |> Set.ofList
                      program.TypeConstructors |> List.map _.TypeId |> Set.ofList
                      program.ErasedInterfaces |> List.map _.TypeId |> Set.ofList
                      BuiltinTypeIdentity.all
                      |> List.map (fst >> BuiltinTypes.id builtins)
                      |> Set.ofList ]

            let invalidEscapingGenerativeCallable =
                typeDefinitions
                |> Map.exists (fun typeId definition ->
                    match definition.Kind with
                    | HirCallable contract when contract.Escaping ->
                        generativeDomains |> List.exists (fun domain -> containsType domain typeId)
                    | HirCFunctionPointer _ ->
                        generativeDomains |> List.exists (fun domain -> containsType domain typeId)
                    | _ -> false)

            let invalidGenerativeCapture =
                let containsForbidden substitutions typeId =
                    generativeDomains
                    |> List.exists (fun domain -> containsTypeUnder substitutions domain typeId)


                let rec expression substitutions (value: HirExpression) =
                    let nestedExpression = expression substitutions
                    let many values = values |> List.exists nestedExpression

                    let nested =
                        match value.Kind with
                        | HirCall(_, _, _, values)
                        | HirInterfaceCall(_, _, _, _, _, values, _)
                        | HirBoxCreate(_, _, values)
                        | HirAtomicOperation(_, _, values)
                        | HirIntegerNamed(_, values)
                        | HirFixedArray values
                        | HirSumCase(_, _, values) -> many values
                        | HirCallableCall(callable, _, _, values) -> many (callable :: values)
                        | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
                        | HirTransfer(_, _, nested)
                        | HirPass(_, _, _, _, nested)
                        | HirUnary(_, nested)
                        | HirField(nested, _)
                        | HirIs(nested, _, _, _, _)
                        | HirFail(_, nested, _, _)
                        | HirAttempt(nested, _, _, _, _)
                        | HirTryResult(nested, _, _, _, _, _, _, _)
                        | HirAwait(_, nested)
                        | HirFixedArrayRepeat(nested, _) -> nestedExpression nested
                        | HirListReserve(left, right, _)
                        | HirBinary(left, _, right)
                        | HirCatch(left, _, right, _) -> many [ left; right ]
                        | HirListAdd(_, first, second, _, _, _, _) -> many [ first; second ]
                        | HirSmallListSet(first, second, third, _, _, _, _) -> many [ first; second; third ]
                        | HirOpaquePack(implementer, nested)
                        | HirErasedPack(implementer, _, nested) ->
                            let forbidden = containsForbidden substitutions implementer

                            nestedExpression nested || forbidden
                        | HirProduct(_, fields) -> fields |> List.map snd |> many
                        | HirMatch(subject, _, arms, _) ->
                            subject
                            :: (arms
                                |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                            |> many
                        | _ -> false

                    nested
                    || (match value.Kind with
                        | HirClosedThunk(_, captures, _, _) ->
                            let canEscape =
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirCallable contract -> contract.Escaping
                                    | HirCFunctionPointer _ -> true
                                    | _ -> false)

                            let forbidden =
                                if canEscape then
                                    captures
                                    |> List.filter (fun (_, capture) -> containsForbidden substitutions capture.Type)
                                else
                                    []

                            not forbidden.IsEmpty
                        | _ -> false)

                let rec statement substitutions candidate =
                    let nestedStatement = statement substitutions
                    let nestedExpression = expression substitutions

                    match candidate with
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _)
                    | HirUse(_, _, _, value, _) -> nestedExpression value
                    | HirFieldAssignment(target, value, _) -> nestedExpression target || nestedExpression value
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        nestedExpression condition || List.exists nestedStatement (whenTrue @ whenFalse)
                    | HirWhile(condition, body, _) -> nestedExpression condition || List.exists nestedStatement body
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> List.exists nestedStatement body
                    | _ -> false

                let bodyEscapes substitutions (body: HirBody) =
                    body.Statements |> List.exists (statement substitutions)

                let direct =
                    allBodies
                    |> List.filter (bodyEscapes Map.empty)
                    |> List.map (fun body -> $"#{FunctionId.value body.FunctionId}")

                let instantiated =
                    program.FunctionApplications
                    |> List.choose (fun application ->
                        match Map.tryFind application.TemplateFunctionId functionTemplates with
                        | Some template when template.Parameters.Length = application.Arguments.Length ->
                            let substitutions =
                                List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                                |> Map.ofList

                            if bodyEscapes substitutions template.Body then
                                Some($"application/#{FunctionId.value application.FunctionId}")
                            else
                                None
                        | _ -> None)

                not (direct.IsEmpty && instantiated.IsEmpty)

            let applicationLocals =
                program.FunctionApplications
                |> List.collect (fun value -> value.LocalIds |> List.map snd)

            let declaredBodyLocals =
                allBodies
                |> List.collect (fun body ->
                    (body.Parameters |> List.map _.LocalId)
                    @ (body.Statements |> List.collect statementDefinitions))
                |> Set.ofList

            let validSignature (body: HirBody) parameters constraints =
                let available =
                    constraints
                    |> List.map (fun (item: SemanticConstraint) ->
                        ({ Subject = item.Subject
                           InterfaceId = item.InterfaceId
                           Arguments = item.Arguments }
                        : HirConstraint))

                HirTypes.validSignatureConstants
                    activeAssociatedSubstitutions
                    parameters
                    available
                    (body.ResultType
                     :: ((body.Parameters |> List.map _.Type) @ Option.toList body.FailureType))

            let validSignatureEvidence =
                (program.FunctionTemplates
                 |> List.forall (fun template -> validSignature template.Body template.Parameters template.Constraints))
                && (program.Bodies |> List.forall (fun body -> validSignature body [] []))

            let globalMetadataChecks =
                [ "signature constant evidence", validSignatureEvidence
                  "template identities", functionTemplates.Count = program.FunctionTemplates.Length
                  "generative templates", program.FunctionTemplates |> List.forall validGenerativeTemplate
                  "fresh generative types", ScopedRuntimeDomain.areFresh scopedGenerativeTypes
                  "escaping generative callables", not invalidEscapingGenerativeCallable
                  "generative captures", not invalidGenerativeCapture
                  "application locals unique", (applicationLocals |> Set.ofList |> Set.count) = applicationLocals.Length
                  "application locals disjoint",
                  Set.intersect declaredBodyLocals (applicationLocals |> Set.ofList)
                  |> Set.isEmpty ]

            (globalMetadataChecks |> List.forall snd)
            && (program.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications |> List.map _.BodyId |> Set.ofList |> Set.count) = program.FunctionApplications.Length
            && (program.FunctionApplications
                |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                |> Set.ofList
                |> Set.count) = program.FunctionApplications.Length
            && (applicationLocals |> Set.ofList |> Set.count) = applicationLocals.Length
            && (Set.intersect declaredBodyLocals (applicationLocals |> Set.ofList)
                |> Set.isEmpty)
            && (program.FunctionApplications
                |> List.forall (fun application ->
                    match
                        Map.tryFind application.TemplateFunctionId functionTemplates,
                        Map.tryFind application.TemplateFunctionId interfaceMethods
                    with
                    | None, Some method' ->
                        let valid =
                            application.Arguments.Length = method'.Parameters.Length
                            && application.Effects = method'.Effects
                            && application.Blocking = method'.Blocking
                            && application.GenerativeDomain.IsNone
                            && application.LocalIds.IsEmpty
                            && application.Concrete = (application.Arguments |> List.forall isClosedGenericArgument)

                        valid
                    | Some template, _ ->
                        let locals = bodyLocals template.Body |> Set.ofList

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
                                        && (template.Body.Parameters
                                            |> List.exists (fun bodyParameter ->
                                                bodyParameter.Type = parameter.TypeId
                                                && bodyParameter.Role = StorageDestination)))))

                        let generativeIndex =
                            template.GenerativeParameter
                            |> Option.bind (fun marker ->
                                template.Parameters
                                |> List.map _.TypeId
                                |> ScopedRuntimeDomain.tryMarkerIndex marker)

                        let inheritedGenerativeIndex =
                            match generativeIndex, application.GenerativeDomain with
                            | None, Some domain when mintedGenerativeDomainSet.Contains domain ->
                                application.Arguments
                                |> List.indexed
                                |> List.choose (fun (index, argument) ->
                                    if argument = domain then Some index else None)
                                |> function
                                    | [ index ] -> Some index
                                    | _ -> None
                            | _ -> None

                        let applicationGenerativeIndex =
                            generativeIndex |> Option.orElse inheritedGenerativeIndex

                        let generativeApplicationMatches =
                            match applicationGenerativeIndex, application.GenerativeDomain with
                            | None, None -> true
                            | Some index, Some domain -> application.Arguments |> List.tryItem index = Some domain
                            | _ -> false

                        let generativeArgumentsAdmitted =
                            match applicationGenerativeIndex, application.GenerativeDomain with
                            | None, None -> true
                            | Some domainIndex, Some _ ->
                                application.Arguments
                                |> List.indexed
                                |> List.forall (fun (index, argument) ->
                                    index = domainIndex
                                    || (generativeDomains
                                        |> List.forall (fun domain -> not (containsType domain argument))))
                            | _ -> false

                        let domainAdmitted =
                            application.GenerativeDomain
                            |> Option.forall (fun domain ->
                                not (occupiedGenerativeDomains.Contains domain)
                                && isClosedGenericArgument domain)

                        let concreteMatches =
                            application.Concrete = (application.Arguments |> List.forall isClosedGenericArgument)

                        let valid =
                            application.Arguments.Length = template.Parameters.Length
                            && application.Effects = template.Body.Effects
                            && application.Blocking = template.Body.Blocking
                            && generativeApplicationMatches
                            && generativeArgumentsAdmitted
                            && domainAdmitted
                            && allocatorArgumentsAdmitted
                            && concreteMatches
                            && application.LocalIds.Length = locals.Count
                            && (application.LocalIds |> List.map fst |> Set.ofList) = locals
                            && (application.LocalIds |> List.map snd |> Set.ofList |> Set.count) = application.LocalIds.Length

                        valid
                    | None, None -> false))

        let directDisposition =
            directDispositionWithFacts (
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

        let dispositionCopy =
            HirTypes.dispositionCopyWithFacts (builtins, fixedArrays, typeDefinitions)

        let importedCleanup = importedCleanupWithFacts (builtins, importedFunctionsById)
        let isMustDrop = HirTypes.isMustDropWithFacts (fixedArrays, typeDefinitions)
        let validType = HirTypes.validTypeWithFacts (builtins, userTypes)

        let validImportedFunctions =
            program.ImportedFunctions
            |> List.forall (fun import ->
                let validFfiProvenance =
                    match import.Ffi |> Option.bind _.ResultProvenance with
                    | None -> true
                    | Some proof ->
                        match import.Ffi with
                        | Some ffi ->
                            ffi.RawFfiAuthenticated
                            && ffi.TreatyIdentity |> Option.exists (System.String.IsNullOrWhiteSpace >> not)
                            && proof.BackingParameter >= 0
                            && proof.BackingParameter < import.ParameterTypes.Length
                            && proof.LengthParameter >= 0
                            && proof.LengthParameter < import.ParameterTypes.Length
                            && (import.ParameterTypes[proof.LengthParameter] = builtins.USize
                                || import.ParameterTypes[proof.LengthParameter] = builtins.CSize)
                            && (Map.tryFind import.ParameterTypes[proof.BackingParameter] typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirRawPointer((ReadPointer | MutablePointer), _) -> true
                                    | _ -> false))
                            && (Map.tryFind import.ResultType typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | HirRawPointer((ReadPointer | MutablePointer), _) -> true
                                    | _ -> false))
                        | None -> false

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

                import.Name <> ""
                && validFfiProvenance
                && import.ParameterRoles.Length = import.ParameterModes.Length
                && import.ParameterModes.Length = import.ParameterTypes.Length
                && import.ParameterTypes |> List.forall validType
                && validType import.ResultType
                && import.FailureType |> Option.forall validType
                && (not import.Pure || import.NoAlloc)
                && (import.TakeFailureDispositions |> List.map fst) = requiredIndices
                && (import.TakeFailureDispositions
                    |> List.forall (fun (index, values) ->
                        not values.IsEmpty
                        && values = (values |> List.distinct |> List.sort)
                        && (values
                            |> List.forall (function
                                | Returned -> true
                                | Transferred typeId -> validType typeId
                                | Discharged target -> directDisposition target = Some(Discharged target)
                                | EnvironmentDischarged typeId ->
                                    match Map.tryFind typeId typeDefinitions with
                                    | Some { Kind = HirCallable contract } ->
                                        typeId = import.ParameterTypes[index] && contract.Invocation = Take
                                    | _ -> false
                                | Committed target -> directDisposition target = Some(Committed target)
                                | Invoked typeId ->
                                    match Map.tryFind typeId typeDefinitions with
                                    | Some { Kind = HirCallable contract } ->
                                        typeId = import.ParameterTypes[index] && contract.Invocation = Take
                                    | _ -> false))))
                && (not import.IsCleanup
                    || (import.OwnerTypeId
                        |> Option.exists (fun owner ->
                            isMustDrop Set.empty owner && importedCleanup owner import.FunctionId)))
                && List.isEmpty (
                    RelationDescriptor.validateSignature
                        import.HasReceiver
                        import.ParameterModes
                        (HirTypeDefinition.writeTokens typeDefinitions import.ParameterTypes)
                        import.Relations
                ))

        let bodyIds =
            (allBodies |> List.map _.BodyId)
            @ (program.FunctionApplications |> List.map _.BodyId)
            |> Set.ofList

        let localDefinitions =
            allBodies
            |> List.collect (fun body ->
                (body.Parameters |> List.map _.LocalId)
                @ (body.Statements |> List.collect statementDefinitions))

        let cleanupDefinitions =
            allBodies
            |> List.collect (fun body -> body.Statements |> List.collect statementCleanups)

        let exactCleanupOwners =
            [ yield!
                  allBodies
                  |> List.choose (fun body -> if body.IsCleanup then body.OwnerTypeId else None)
              yield!
                  program.ImportedFunctions
                  |> List.choose (fun function' -> if function'.IsCleanup then function'.OwnerTypeId else None) ]
            |> Set.ofList

        { ValidFunctionApplicationMetadata = validFunctionApplicationMetadata
          ValidImportedFunctions = validImportedFunctions
          BodyIds = bodyIds
          LocalDefinitions = localDefinitions
          CleanupDefinitions = cleanupDefinitions
          ExactCleanupOwners = exactCleanupOwners }

    let checkExecution
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            allBodies: HirBody list,
            applicationTemplates: Map<FunctionId, HirFunctionTemplate>,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            bodiesById: Map<FunctionId, HirBody>,
            boundaryApplicationTemplates: Map<TypeId, TypeId>,
            builtins: BuiltinTypes,
            callExecutions: Map<FunctionId, ExecutionKind>,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            functionApplicationsById: Map<FunctionId, HirFunctionApplication>,
            invalidCallExecutionMetadata: bool,
            program: HirProgram,
            programTypes: HirTypeDefinition list,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        ) : HirExecutionChecks =
        let valueCycles =
            SemanticTypeGraph.typesReachingCycles (Seq.append typeDefinitions.Keys fixedArrays.Keys) (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId -> [ fixedArrays[typeId].ElementTypeId ]
                | None -> []
                | Some definition ->
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.map _.Type)

        let boundaryDefinition =
            HirTypes.boundaryDefinitionWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let boxReachableTypes =
            let typeIds =
                seq {
                    yield! typeDefinitions.Keys
                    yield! boundaryApplicationTemplates.Keys
                    yield! fixedArrays.Keys
                }

            SemanticTypeGraph.typesReaching
                typeIds
                (fun typeId ->
                    match boundaryDefinition typeId with
                    | Some { Kind = HirSmallList(payload, _, _) } -> [ payload ]
                    | Some definition ->
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.map _.Type
                    | None when
                        fixedArrays.ContainsKey typeId
                        && not (ConstantExtent.isZero fixedArrays[typeId].Length)
                        ->
                        [ fixedArrays[typeId].ElementTypeId ]
                    | None -> [])
                (typeIds
                 |> Seq.choose (fun typeId ->
                     match boundaryDefinition typeId with
                     | Some { Kind = HirBox _ }
                     | Some { Kind = HirList _ }
                     | Some { Kind = HirOwnedArray _ } -> Some typeId
                     | _ -> None))

        let closureEnvironmentOwners =
            closureEnvironmentTypes
                (fun field -> Map.tryFind field fields |> Option.map fst)
                (program.TypeApplications
                 |> List.map (fun application -> application.TypeId, application.TemplateTypeId))
                allBodies

        let containsScopedCallable root =
            let pending = Stack<TypeId>()
            let visited = HashSet<TypeId>()
            let mutable found = false
            pending.Push root

            while not found && pending.Count > 0 do
                let typeId = pending.Pop()

                if visited.Add typeId then
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirCallable contract } when contract.Scoped -> found <- true
                    | Some definition ->
                        definition.Fields @ (definition.Cases |> List.collect _.Fields)
                        |> List.iter (fun field -> pending.Push field.Type)
                    | None -> ()

            found

        let scopedCarrier typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

        let retainedCallbackBoundary (body: HirBody) =
            match body.Statements with
            | [ HirReturn(_, value, _) ] ->
                match value.Kind with
                | HirBinary(_, (HirRetainedCallbackStart _ | HirStructuredChildStart _), _) -> true
                | _ -> false
            | _ -> false

        let effectiveBody =
            effectiveBodyWithFacts (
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

        let invalidScopedCallableEscape =
            (programTypes
             |> List.exists (fun definition ->
                 not (closureEnvironmentOwners.Contains definition.TypeId)
                 && not (scopedCarrier definition.TypeId)
                 && (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                     |> List.exists (_.Type >> containsScopedCallable))))
            || (allBodies
                |> List.exists (fun body ->
                    containsScopedCallable body.ResultType && not (retainedCallbackBoundary body)))
            || (program.FunctionApplications
                |> List.exists (fun application ->
                    effectiveBody application.FunctionId
                    |> Option.exists (fun body ->
                        containsScopedCallable body.ResultType && not (retainedCallbackBoundary body))))

        let rec executionCallsExpression (expression: HirExpression) =
            let many values =
                values |> List.collect executionCallsExpression

            match expression.Kind with
            | HirCall(target, _, _, arguments) -> target :: many arguments
            | HirClosedThunk(_, captures, _, _) -> captures |> List.collect (snd >> executionCallsExpression)
            | HirInterfaceCall(_, _, target, _, _, arguments, _) -> target :: many arguments
            | HirAtomicOperation(_, _, arguments)
            | HirIntegerNamed(_, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested) -> executionCallsExpression nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.collect (snd >> executionCallsExpression)
            | HirFixedArrayRepeat(value, _) -> executionCallsExpression value
            | HirMatch(subject, _, arms, _) ->
                executionCallsExpression subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.toList |> List.collect executionCallsExpression)
                       @ executionCallsExpression arm.Value))
            | _ -> []

        let rec callableExecutionExpression (expression: HirExpression) =
            let many values =
                values
                |> List.fold
                    (fun execution value -> Execution.join execution (callableExecutionExpression value))
                    Direct

            match expression.Kind with
            | HirCallableCall(callable, _, _, arguments) ->
                let execution =
                    Map.tryFind callable.Type typeDefinitions
                    |> Option.bind (fun definition ->
                        match definition.Kind with
                        | HirCallable contract -> Some contract.Execution
                        | _ -> None)
                    |> Option.defaultValue Direct

                Execution.join execution (many (callable :: arguments))
            | HirCall(_, _, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirAtomicOperation(_, _, arguments)
            | HirIntegerNamed(_, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirSumCase(_, _, arguments)
            | HirFixedArray arguments -> many arguments
            | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> many
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFail(_, nested, _, _)
            | HirAttempt(nested, _, _, _, _)
            | HirTryResult(nested, _, _, _, _, _, _, _)
            | HirAwait(_, nested)
            | HirFixedArrayRepeat(nested, _) -> callableExecutionExpression nested
            | HirBinary(left, _, right)
            | HirCatch(left, _, right, _) -> many [ left; right ]
            | HirProduct(_, fields) -> fields |> List.map snd |> many
            | HirMatch(subject, _, arms, _) ->
                subject
                :: (arms
                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                |> many
            | _ -> Direct

        let rec executionCallsStatement statement =
            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> executionCallsExpression value
            | HirFieldAssignment(left, right, _) -> executionCallsExpression left @ executionCallsExpression right
            | HirIf(condition, yes, no, _) ->
                executionCallsExpression condition
                @ ((yes @ no) |> List.collect executionCallsStatement)
            | HirWhile(condition, body, _) ->
                executionCallsExpression condition
                @ (body |> List.collect executionCallsStatement)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> body |> List.collect executionCallsStatement
            | HirDefer(_, target, _, _) -> [ target ]
            | _ -> []

        let rec callableExecutionStatement statement =
            let many statements =
                statements
                |> List.fold
                    (fun execution statement -> Execution.join execution (callableExecutionStatement statement))
                    Direct

            match statement with
            | HirLocalDeclaration(_, _, value, _)
            | HirAssignment(_, value, _)
            | HirExpressionStatement(value, _)
            | HirReturn(_, value, _)
            | HirUse(_, _, _, value, _) -> callableExecutionExpression value
            | HirFieldAssignment(left, right, _) ->
                Execution.join (callableExecutionExpression left) (callableExecutionExpression right)
            | HirIf(condition, yes, no, _) -> Execution.join (callableExecutionExpression condition) (many (yes @ no))
            | HirWhile(condition, body, _) -> Execution.join (callableExecutionExpression condition) (many body)
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> many body
            | _ -> Direct

        let externalExecutions =
            System.Collections.Generic.Dictionary<FunctionId, ExecutionKind>()

        let externalRuntimeHosts = System.Collections.Generic.Dictionary<FunctionId, bool>()

        program.ImportedFunctions
        |> List.iter (fun function' ->
            externalExecutions[function'.FunctionId] <- function'.ActualExecution
            externalRuntimeHosts[function'.FunctionId] <- function'.EntersRuntimeHost)

        program.Interfaces
        |> Seq.collect _.Methods
        |> Seq.iter (fun method' ->
            externalExecutions[method'.FunctionId] <- method'.Execution
            externalRuntimeHosts[method'.FunctionId] <- method'.EntersRuntimeHost)

        let inferredExecutions =
            let bodyFunctionIds = allBodies |> List.map _.FunctionId |> Set.ofList

            ((allBodies
              |> List.map (fun body ->
                  { FunctionId = body.FunctionId
                    Ceiling = Inferred
                    Calls =
                      if body.ConcurrencyPrimitive = Some RuntimeHostEntry then
                          []
                      else
                          body.Statements |> List.collect executionCallsStatement |> List.distinct
                    Intrinsic =
                      if body.ConcurrencyPrimitive = Some RuntimeHostEntry then
                          Direct
                      else
                          body.Statements
                          |> List.fold
                              (fun execution statement ->
                                  Execution.join execution (callableExecutionStatement statement))
                              (body.CompilerPrimitive
                               |> Option.map CompilerPrimitive.execution
                               |> Option.defaultValue Direct)
                    EntersRuntimeHost = body.ConcurrencyPrimitive = Some RuntimeHostEntry }))
             @ (program.FunctionApplications
                |> List.choose (fun application ->
                    if bodyFunctionIds.Contains application.FunctionId then
                        None
                    else
                        Some
                            { FunctionId = application.FunctionId
                              Ceiling = Inferred
                              Calls = [ application.TemplateFunctionId ]
                              Intrinsic = Direct
                              EntersRuntimeHost = false })))
            |> Execution.infer externalExecutions
            |> List.map (fun (functionId, execution, _) -> functionId, execution)
            |> Map.ofList

        let runtimeHostEntries =
            let bodyFunctionIds = allBodies |> List.map _.FunctionId |> Set.ofList

            let equations =
                (allBodies
                 |> List.map (fun body ->
                     { FunctionId = body.FunctionId
                       Ceiling = Inferred
                       Calls = body.Statements |> List.collect executionCallsStatement |> List.distinct
                       Intrinsic = body.ActualExecution
                       EntersRuntimeHost = body.ConcurrencyPrimitive = Some RuntimeHostEntry }))
                @ (program.FunctionApplications
                   |> List.choose (fun application ->
                       if bodyFunctionIds.Contains application.FunctionId then
                           None
                       else
                           Some
                               { FunctionId = application.FunctionId
                                 Ceiling = Inferred
                                 Calls = [ application.TemplateFunctionId ]
                                 Intrinsic = Direct
                                 EntersRuntimeHost = false }))

            Execution.inferRuntimeHostEntries externalExecutions externalRuntimeHosts equations
            |> Map.ofList

        let invalidExecutionMetadata =
            allBodies
            |> List.exists (fun body ->
                Map.tryFind body.FunctionId inferredExecutions <> Some body.ActualExecution
                || Map.tryFind body.FunctionId runtimeHostEntries <> Some body.EntersRuntimeHost
                || not (
                    body.PublishedExecution = Selectable
                    || body.PublishedExecution = body.ActualExecution
                ))

        let invalidNestedRuntimeHost =
            allBodies
            |> List.exists (fun body ->
                body.ActualExecution = Suspending
                && body.ConcurrencyPrimitive <> Some RuntimeHostEntry
                && Map.tryFind body.FunctionId runtimeHostEntries = Some true)

        let invalidAwaitSemantics =
            let rec expression inAwaitFor awaited (value: HirExpression) =
                let many values =
                    values |> List.forall (expression inAwaitFor None)

                let invocation target execution =
                    let selected = awaited.IsSome

                    let awaitForSelection =
                        match target, awaited with
                        | Some target, Some(AwaitForProtocol selectedTarget) -> inAwaitFor && selectedTarget = target
                        | _ -> false

                    (if execution = Direct then
                         not selected || awaitForSelection
                     else
                         selected
                         && (match awaited with
                             | Some ExplicitAwait -> true
                             | Some(AwaitForProtocol _) -> awaitForSelection
                             | None -> false))

                match value.Kind with
                | HirAwait(site, nested) ->
                    let legalSite =
                        match site with
                        | ExplicitAwait -> true
                        | AwaitForProtocol _ -> inAwaitFor

                    legalSite
                    && (match nested.Kind with
                        | HirCall _
                        | HirCallableCall _
                        | HirInterfaceCall _ -> expression inAwaitFor (Some site) nested
                        | _ -> false)
                | HirCall(target, _, _, arguments) ->
                    Map.tryFind target callExecutions |> Option.exists (invocation (Some target))
                    && many arguments
                | HirInterfaceCall(_, _, target, _, _, arguments, _) ->
                    Map.tryFind target callExecutions |> Option.exists (invocation (Some target))
                    && many arguments
                | HirCallableCall(callable, _, _, arguments) ->
                    let execution =
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract -> Some contract.Execution
                            | _ -> None)

                    execution |> Option.exists (invocation None)
                    && expression inAwaitFor None callable
                    && many arguments
                | HirBoxCreate(_, _, arguments)
                | HirSumCase(_, _, arguments)
                | HirFixedArray arguments
                | HirAtomicOperation(_, _, arguments) -> many arguments
                | HirIntegerNamed(_, arguments) -> many arguments
                | HirListReserve(left, right, _)
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirListAdd(_, receiver, added, _, _, _, _) -> many [ receiver; added ]
                | HirSmallListSet(receiver, index, added, _, _, _, _) -> many [ receiver; index; added ]
                | HirTransfer(_, _, nested)
                | HirPass(_, _, _, _, nested)
                | HirOpaquePack(_, nested)
                | HirErasedPack(_, _, nested)
                | HirUnary(_, nested)
                | HirField(nested, _)
                | HirIs(nested, _, _, _, _)
                | HirFail(_, nested, _, _)
                | HirAttempt(nested, _, _, _, _)
                | HirTryResult(nested, _, _, _, _, _, _, _)
                | HirFixedArrayRepeat(nested, _) -> expression inAwaitFor None nested
                | HirProduct(_, fields) -> fields |> List.forall (snd >> expression inAwaitFor None)
                | HirMatch(subject, _, arms, _) ->
                    expression inAwaitFor None subject
                    && (arms
                        |> List.forall (fun arm ->
                            arm.Condition |> Option.forall (expression inAwaitFor None)
                            && expression inAwaitFor None arm.Value))
                | _ -> true

            let rec statement inAwaitFor =
                function
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression inAwaitFor None value
                | HirFieldAssignment(left, right, _) ->
                    expression inAwaitFor None left && expression inAwaitFor None right
                | HirIf(condition, yes, no, _) ->
                    expression inAwaitFor None condition
                    && ((yes @ no) |> List.forall (statement inAwaitFor))
                | HirWhile(condition, body, _) ->
                    expression inAwaitFor None condition
                    && (body |> List.forall (statement inAwaitFor))
                | HirLoop(body, _)
                | HirBlock(body, _) -> body |> List.forall (statement inAwaitFor)
                | HirAwaitFor(body, _) -> body |> List.forall (statement true)
                | _ -> true

            invalidCallExecutionMetadata
            || (allBodies
                |> List.exists (fun body -> body.Statements |> List.forall (statement false) |> not))

        { ValueCycles = valueCycles
          BoxReachableTypes = boxReachableTypes
          ClosureEnvironmentOwners = closureEnvironmentOwners
          InvalidScopedCallableEscape = invalidScopedCallableEscape
          InvalidExecutionMetadata = invalidExecutionMetadata
          InvalidNestedRuntimeHost = invalidNestedRuntimeHost
          InvalidAwaitSemantics = invalidAwaitSemantics }
