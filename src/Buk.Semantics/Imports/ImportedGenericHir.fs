// What this file is:
// ImportedGenericHir closure inventory and HIR application completion.
// What it does:
// Prepares imported closure facts and completes projected generic applications after ordinary source binding.
// Why and how:
// SemanticContext remains the sole ID allocator; ordered normalization demands and original application queues preserve identity and traversal order.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type CompletedImportedHir =
    { Hir: HirProgram
      Context: SemanticContext }

// A completion refused by a user-caused rule carries located diagnostics; any other
// refusal is an invalid imported fact.
type ImportedCompletionError =
    | ImportedCompletionDiagnostics of Diagnostic list
    | ImportedCompletionInvalid of string

module ImportedGenericHir =
    let prepare (prepared: PreparedImportedDeclarations) =
        let importedTypeDefinitions = prepared.Imports.Types
        let importedTypeApplications = prepared.Imports.TypeApplications
        let importedHirTemplates = prepared.HirTemplates

        let importedFieldOwners =
            [ for definition in importedTypeDefinitions do
                  for field in definition.Fields @ (definition.Cases |> List.collect _.Fields) do
                      yield field.FieldId, definition.TypeId
              for application in importedTypeApplications do
                  for _, field in application.FieldIds do
                      yield field, application.TypeId ]
            |> Map.ofList

        let importedEnvironmentOwners =
            Hir.closureEnvironmentTypes
                (fun field -> Map.tryFind field importedFieldOwners)
                (importedTypeApplications
                 |> List.map (fun application -> application.TypeId, application.TemplateTypeId))
                (importedHirTemplates |> List.map _.Body)

        let importedEnvironmentTemplates =
            importedTypeApplications
            |> List.choose (fun application ->
                if importedEnvironmentOwners.Contains application.TypeId then
                    Some application.TemplateTypeId
                else
                    None)
            |> Set.ofList

        { prepared with
            Imports =
                { prepared.Imports with
                    ExecutionBodies =
                        importedHirTemplates
                        |> List.map (fun template ->
                            template.Body.FunctionId, HirFacts.executionDependencies template.Body)
                        |> Map.ofList
                    ClosureEnvironmentTemplates = importedEnvironmentTemplates } }

    let context (prepared: PreparedImportedDeclarations) = prepared.Context
    let imports (prepared: PreparedImportedDeclarations) = prepared.Imports

    let complete (prepared: PreparedImportedDeclarations) (program: ExecutableProgram) (hir: HirProgram) =
        let importedHirTemplates = prepared.HirTemplates
        let importedHirApplications = prepared.HirApplications
        let mutable applicationContext = program.Module.Context

        let typeCatalog =
            SemanticTypeCatalog.create
                prepared.Imports.Types
                prepared.Imports.FixedArrays
                (prepared.Imports.TypeConstructors @ program.Module.TypeConstructors
                 |> List.distinctBy _.TypeId)

        program.Module.Types
        |> List.iter (SemanticTypeCatalog.registerDefinition typeCatalog)

        let identityKeys =
            Map.fold
                (fun keys identity key -> Map.add identity key keys)
                (FunctionKeys.programTypeKeys program.Module)
                prepared.Imports.DeclarationKeys.Types

        for KeyValue(identity, key) in identityKeys do
            SemanticTypeCatalog.registerStableTypeKey
                typeCatalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for KeyValue(identity, key) in prepared.Imports.DeclarationKeys.Interfaces do
            SemanticTypeCatalog.registerStableInterfaceKey
                typeCatalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for template in prepared.Imports.TypeTemplates @ program.Module.TypeTemplates do
            SemanticTypeCatalog.registerDeclaredTemplate typeCatalog template.Definition.TypeId

            SemanticTypeCatalog.registerTemplateParameters
                typeCatalog
                template.Definition.TypeId
                (template.Parameters |> List.map _.TypeId)

            SemanticTypeCatalog.registerDefinition typeCatalog template.Definition

        program.Module.ConstantArguments
        |> List.iter (SemanticTypeCatalog.registerConstantArgument typeCatalog)

        let constantArguments = Dictionary<TypeId, SemanticConstantArgument>()

        for argument in hir.ConstantArguments do
            constantArguments[argument.TypeId] <- argument
            SemanticTypeCatalog.registerConstantArgument typeCatalog argument

        let normalizationFailures = ResizeArray<string>()
        let mutable currentOrigin: TextRange option = None

        let genericParameters =
            (hir.TypeTemplates |> List.collect _.Parameters)
            @ (hir.FunctionTemplates |> List.collect _.Parameters)
            @ (importedHirTemplates |> List.collect _.Parameters)
            @ (hir.Conformances |> List.collect _.Parameters)
            @ (hir.Interfaces
               |> List.collect (fun interface' ->
                   interface'.Parameters @ (interface'.Methods |> List.collect _.Parameters)))
            @ (prepared.Imports.TypeTemplates
               |> List.collect (fun template ->
                   template.Parameters
                   |> List.map (fun parameter ->
                       { TypeId = parameter.TypeId
                         Kind = parameter.Kind })))
            @ (prepared.Imports.Interfaces
               |> List.collect (fun interface' ->
                   { TypeId = interface'.SelfTypeId
                     Kind = interface'.SelfKind }
                   :: (interface'.Parameters
                       |> List.map (fun parameter ->
                           { TypeId = parameter.TypeId
                             Kind = parameter.Kind }))
                   @ (interface'.AssociatedTypes
                      |> List.map (fun (_, typeId, _) ->
                          { TypeId = typeId
                            Kind = ConcreteTypeKind }))
                   @ (interface'.Methods
                      |> List.collect (fun method' ->
                          method'.GenericParameters
                          |> List.map (fun parameter ->
                              { TypeId = parameter.TypeId
                                Kind = parameter.Kind })))))

        genericParameters
        |> List.iter (fun parameter ->
            SemanticTypeCatalog.registerParameter
                typeCatalog
                { TypeId = parameter.TypeId
                  Kind = parameter.Kind
                  Name = "" })

        hir.TypeAliases
        |> List.collect _.Parameters
        |> List.iter (SemanticTypeCatalog.registerParameter typeCatalog)

        program.Module.FixedArrays
        |> List.iter (SemanticTypeCatalog.registerFixedArray typeCatalog)

        for application in hir.TypeApplications do
            SemanticTypeCatalog.registerApplication
                typeCatalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        let generatedTypeApplications = ResizeArray<HirTypeApplication>()

        let callableTypes =
            hir.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, definition, contract)
                | _ -> None)

        let mutable callableTypesById =
            callableTypes
            |> List.map (fun (typeId, definition, contract) -> typeId, (definition, contract))
            |> Map.ofList

        let generatedTypes = ResizeArray<HirTypeDefinition>()

        let symbolicTypes =
            (hir.TypeTemplates
             |> List.collect (fun template -> template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
            @ (hir.FunctionTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (importedHirTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (hir.TypeAliases
               |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId))
            @ (hir.Conformances
               |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId))
            @ (hir.Interfaces
               |> List.collect (fun interface' ->
                   interface'.SelfTypeId
                   :: ((interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))
            @ (prepared.Imports.TypeTemplates
               |> List.collect (fun template ->
                   template.Definition.TypeId :: (template.Parameters |> List.map _.TypeId)))
            @ (prepared.Imports.Interfaces
               |> List.collect (fun interface' ->
                   interface'.SelfTypeId
                   :: ((interface'.Parameters |> List.map _.TypeId)
                       @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.GenericParameters |> List.map _.TypeId)))))
            |> Set.ofList

        let fixedArrays =
            Collections.Generic.Dictionary<TypeId, HirFixedArray>(
                hir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList
            )

        let generatedFixedArrays = ResizeArray<HirFixedArray>()

        let typeTemplates =
            hir.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let closureFieldOwners =
            [ for definition in hir.Types do
                  for field in definition.Fields @ (definition.Cases |> List.collect _.Fields) do
                      yield field.FieldId, definition.TypeId
              for template in hir.TypeTemplates do
                  for field in
                      template.Definition.Fields
                      @ (template.Definition.Cases |> List.collect _.Fields) do
                      yield field.FieldId, template.Definition.TypeId
              for application in hir.TypeApplications do
                  for _, field in application.FieldIds do
                      yield field, application.TypeId ]
            |> Map.ofList

        let normalization = TypeNormalization.create typeCatalog

        Map.tryFind NeverType hir.AuthenticatedTypes
        |> Option.iter (TypeNormalization.registerNeverType normalization)

        // A conformance prerequisite `requires T: Copy` holds by the shape of the completed
        // representation, including the types this completion generates. The prepared type
        // facts depend only on the append-only generated collections, so they are rebuilt
        // only when one of them has grown since the previous proof, not once per query.
        let mutable preparedCopyFacts = None

        let copyFacts () =
            let frontier =
                generatedTypes.Count, generatedTypeApplications.Count, fixedArrays.Count

            match preparedCopyFacts with
            | Some(known, facts) when known = frontier -> facts
            | _ ->
                let snapshot =
                    { hir with
                        Context = applicationContext
                        Types = hir.Types @ Seq.toList generatedTypes
                        FunctionTemplates = hir.FunctionTemplates @ importedHirTemplates
                        TypeApplications = hir.TypeApplications @ Seq.toList generatedTypeApplications
                        FixedArrays = fixedArrays.Values |> Seq.toList }

                let builtins = SemanticContext.builtins applicationContext
                let authority = HirAuthority.checkAuthority (builtins, snapshot)

                let types, _ =
                    HirTypes.prepareTypes (
                        authority.AllBodies,
                        builtins,
                        authority.CExports,
                        authority.PrimitiveTemplateIds,
                        snapshot
                    )

                let facts = builtins, types.FixedArrays, types.TypeDefinitions
                preparedCopyFacts <- Some(frontier, facts)
                facts

        TypeNormalization.registerCopyProof normalization (fun available typeId ->
            let builtins, fixedArrayFacts, definitions = copyFacts ()

            HirTypes.dispositionCopyUnderWithFacts
                (builtins, fixedArrayFacts, definitions, GenericBounds.copyBounds available)
                typeId)

        // Directory inherits Iterator.Map. Reconstruction substitutes Self.Item
        // on that imported slot; without the producer interface here, selection
        // misses and interned App(ItemSlot, Directory) has no projection owner.
        prepared.Imports.Interfaces
        |> List.iter (TypeNormalization.registerInterface normalization)

        program.Module.Interfaces
        |> List.iter (TypeNormalization.registerInterface normalization)

        for conformance in prepared.Imports.Conformances @ program.Module.Conformances do
            TypeNormalization.registerRule
                normalization
                TypeNormalization.ImportedRule
                { ConformanceId = conformance.ConformanceId
                  Parent = conformance.ParentConformanceId
                  Parameters = conformance.Parameters
                  Target = conformance.TargetTypeId
                  InterfaceId = conformance.InterfaceId
                  Arguments = conformance.InterfaceArguments
                  Prerequisites = conformance.Constraints
                  AssociatedTypes = Some conformance.AssociatedTypes }

        // Retain each actual interface slot name with its typed recipe before
        // reconstructing private generic body shapes that may select that slot.
        let constantBudget = Meta.constantBudget ()

        for interface' in hir.Interfaces do
            let defaults =
                interface'.AssociatedConsts
                |> List.choose (fun (name, _, value) ->
                    value
                    |> Option.bind (fun value ->
                        match Hir.tryScalarConstantTerm constantBudget value with
                        | Some term -> Some(name, term)
                        | None ->
                            normalizationFailures.Add "associated default lacks an admitted scalar recipe"
                            None))

            TypeNormalization.registerAssociatedConstantDefaults normalization interface'.InterfaceId defaults

        for conformance in
            hir.Conformances
            |> List.filter (fun value -> not value.AssociatedConsts.IsEmpty) do
            match
                hir.Interfaces
                |> List.tryFind (fun value -> value.InterfaceId = conformance.InterfaceId)
            with
            | Some interface' when interface'.AssociatedConsts.Length = conformance.AssociatedConsts.Length ->
                let recipes =
                    List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                    |> List.choose (fun ((name, _, _), value) ->
                        match Hir.tryScalarConstantTerm constantBudget value with
                        | Some term -> Some(name, term)
                        | None ->
                            normalizationFailures.Add "associated constant lacks an admitted scalar recipe"
                            None)

                TypeNormalization.completeAssociatedConstants normalization conformance.ConformanceId recipes
            | _ -> normalizationFailures.Add "associated constant interface inventory is incomplete"

        let reconstruction =
            TypeNormalization.beginReconstruction
                normalization
                symbolicTypes
                (prepared.Imports.TypeTemplates @ program.Module.TypeTemplates
                 |> List.distinctBy _.Definition.TypeId)
                (prepared.Imports.TypeApplications @ program.Module.TypeApplications
                 |> List.distinctBy _.TypeId)

        let isConcreteType = TypeNormalization.isConcrete reconstruction

        let finishNormalization (outcome: TypeNormalization.Outcome<'Value>) =
            applicationContext <- outcome.Context

            for failure in outcome.Failures do
                match failure with
                | TypeNormalization.ConstantNormalizationFailure(_, problem) ->
                    normalizationFailures.Add($"{problem.Id} {problem.Message}")
                | _ -> ()
            // The kernel completes semantic recipes in demand order. This
            // adapter only maps the resulting facts back into the existing
            // HIR representation; normal HIR verification remains later.
            for product in TypeNormalization.takeRepresentedProducts reconstruction do
                match product with
                | TypeNormalization.FailureSetInstance definition ->
                    generatedTypes.Add(HirLowering.lowerTypeDefinition definition)
                | TypeNormalization.CallableInstance(source, typeId, contract) ->
                    let definition, _ = callableTypesById[source]

                    let generated =
                        { definition with
                            TypeId = typeId
                            Kind = HirCallable contract }

                    callableTypesById <- Map.add typeId (generated, contract) callableTypesById
                    generatedTypes.Add generated
                | TypeNormalization.ConstantArgumentInstance argument -> constantArguments[argument.TypeId] <- argument
                | TypeNormalization.FixedArrayInstance array ->
                    let generated: HirFixedArray =
                        { TypeId = array.TypeId
                          ElementTypeId = array.ElementTypeId
                          Length = array.Length }

                    fixedArrays.Add(generated.TypeId, generated)
                    generatedFixedArrays.Add generated
                | TypeNormalization.ApplicationInstance application ->
                    generatedTypeApplications.Add
                        { TypeId = application.TypeId
                          TemplateTypeId = application.TemplateTypeId
                          Arguments = application.Arguments
                          FieldIds = application.FieldIds
                          CaseIds = application.CaseIds
                          Concrete = application.Concrete }

            for application in SemanticTypeCatalog.takeGeneratedApplications typeCatalog do
                generatedTypeApplications.Add
                    { TypeId = application.TypeId
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = application.Arguments
                      FieldIds = []
                      CaseIds = []
                      Concrete = false }

            outcome.Value

        let substituteType substitution root =
            TypeNormalization.substitute normalization applicationContext substitution root
            |> finishNormalization

        for application in hir.TypeApplications do
            match Map.tryFind application.TemplateTypeId typeTemplates with
            | Some template when template.Parameters.Length = application.Arguments.Length ->
                let substitution =
                    List.zip template.Parameters application.Arguments
                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                    |> Map.ofList

                (template.Definition.Fields
                 @ (template.Definition.Cases |> List.collect _.Fields))
                |> List.iter (fun field -> substituteType substitution field.Type |> ignore)
            | _ -> ()

        let pending = Collections.Generic.Queue<HirFunctionApplication>()
        let byId = Collections.Generic.Dictionary<FunctionId, HirFunctionApplication>()

        let usedFunctions =
            Collections.Generic.HashSet<FunctionId>(
                (hir.Bodies |> List.map _.FunctionId)
                @ (hir.FunctionTemplates |> List.map _.Body.FunctionId)
                @ (hir.ImportedFunctions |> List.map _.FunctionId)
                @ (importedHirTemplates |> List.map _.Body.FunctionId)
            )

        let usedBodies =
            Collections.Generic.HashSet<BodyId>(
                (hir.Bodies |> List.map _.BodyId)
                @ (hir.FunctionTemplates |> List.map _.Body.BodyId)
                @ (importedHirTemplates |> List.map _.Body.BodyId)
            )

        // Imported applications may overlap existing body or function
        // identities. Advance both context tables until the pair is free;
        // neither identity set alone establishes a usable application.
        let rec allocateApplication () =
            let functionId, next = SemanticContext.addFunction applicationContext
            applicationContext <- next
            let bodyId, next = SemanticContext.addBody applicationContext
            applicationContext <- next

            if usedFunctions.Add functionId && usedBodies.Add bodyId then
                functionId, bodyId
            else
                allocateApplication ()

        let byKey =
            Collections.Generic.Dictionary<FunctionId * TypeId list, HirFunctionApplication>()

        let applicationAliases = Collections.Generic.Dictionary<FunctionId, FunctionId>()

        // First discovery owns each template/argument key. Duplicates
        // point to that representative; relocated representatives get
        // fresh IDs, keeping these admitted alias chains forward-only.
        // Rewrite body targets through them before discovering callees.
        for application in importedHirApplications @ hir.FunctionApplications do
            let key = application.TemplateFunctionId, application.Arguments

            match byKey.TryGetValue key with
            | true, existing -> applicationAliases[application.FunctionId] <- existing.FunctionId
            | false, _ ->
                let originalFunctionId = application.FunctionId

                let application =
                    if
                        usedFunctions.Contains application.FunctionId
                        || usedBodies.Contains application.BodyId
                    then
                        let functionId, bodyId = allocateApplication ()

                        { application with
                            FunctionId = functionId
                            BodyId = bodyId }
                    else
                        usedFunctions.Add application.FunctionId |> ignore
                        usedBodies.Add application.BodyId |> ignore
                        application

                if application.FunctionId <> originalFunctionId then
                    applicationAliases[originalFunctionId] <- application.FunctionId

                pending.Enqueue application
                byId[application.FunctionId] <- application
                byKey[key] <- application

        let rec canonicalFunction functionId =
            match applicationAliases.TryGetValue functionId with
            | true, canonical when canonical <> functionId -> canonicalFunction canonical
            | false, _ -> functionId
            | _ -> functionId

        let failure =
            function
            | HirFailureFrom target -> HirFailureFrom(canonicalFunction target)
            | HirFailureIdentity -> HirFailureIdentity
            | HirFailureSetConversion(source, target, members) ->
                HirFailureSetConversion(
                    source,
                    target,
                    members
                    |> List.map (fun (member', conversion) -> member', Option.map canonicalFunction conversion)
                )

        let callFailure =
            function
            | HirPropagate conversion -> HirPropagate(failure conversion)
            | HirCapture -> HirCapture

        let rec expression (value: HirExpression) =
            let many = List.map expression

            let kind =
                match value.Kind with
                | HirFunctionAddress target -> HirFunctionAddress(canonicalFunction target)
                | HirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                    // Discharge addresses name the interface method. Application
                    // aliases relocate overlapping FA identities; they must not
                    // steal that slot.
                    HirInterfaceMethodAddress(subject, interfaceId, target, arguments)
                | HirCall(target, failureType, edge, arguments) ->
                    HirCall(canonicalFunction target, failureType, Option.map callFailure edge, many arguments)
                | HirCallableCall(callable, failureType, edge, arguments) ->
                    HirCallableCall(expression callable, failureType, Option.map callFailure edge, many arguments)
                | HirClosedThunk(target, captures, result, failureType) ->
                    HirClosedThunk(
                        canonicalFunction target,
                        captures |> List.map (fun (field, capture) -> field, expression capture),
                        result,
                        failureType
                    )
                | HirBoxCreate(payload, edge, arguments) -> HirBoxCreate(payload, callFailure edge, many arguments)
                | HirListReserve(receiver, additional, edge) ->
                    HirListReserve(expression receiver, expression additional, callFailure edge)
                | HirListAdd(small, receiver, added, rejected, valueField, errorField, edge) ->
                    HirListAdd(
                        small,
                        expression receiver,
                        expression added,
                        rejected,
                        valueField,
                        errorField,
                        callFailure edge
                    )
                | HirSmallListSet(receiver, index, added, rejected, valueField, errorField, edge) ->
                    HirSmallListSet(
                        expression receiver,
                        expression index,
                        expression added,
                        rejected,
                        valueField,
                        errorField,
                        callFailure edge
                    )
                | HirInterfaceCall(subject, interfaceId, target, failureType, edge, arguments, interfaceArguments) ->
                    HirInterfaceCall(
                        subject,
                        interfaceId,
                        canonicalFunction target,
                        failureType,
                        Option.map callFailure edge,
                        many arguments,
                        interfaceArguments
                    )
                | HirTransfer(retires, cleanup, nested) -> HirTransfer(retires, cleanup, expression nested)
                | HirPass(index, mode, retires, cleanup, nested) ->
                    HirPass(index, mode, retires, cleanup, expression nested)
                | HirOpaquePack(typeId, nested) -> HirOpaquePack(typeId, expression nested)
                | HirErasedPack(typeId, interfaceId, nested) -> HirErasedPack(typeId, interfaceId, expression nested)
                | HirUnary(operation, nested) -> HirUnary(operation, expression nested)
                | HirBinary(left, operation, right) -> HirBinary(expression left, operation, expression right)
                | HirProduct(typeId, fields) ->
                    HirProduct(typeId, fields |> List.map (fun (field, nested) -> field, expression nested))
                | HirFixedArray values -> HirFixedArray(many values)
                | HirFixedArrayRepeat(nested, length) -> HirFixedArrayRepeat(expression nested, length)
                | HirScratchAllocator(local, capacity) -> HirScratchAllocator(local, capacity)
                | HirField(receiver, field) -> HirField(expression receiver, field)
                | HirSumCase(typeId, caseId, values) -> HirSumCase(typeId, caseId, many values)
                | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                    HirMatch(
                        expression subject,
                        subjectLocal,
                        arms
                        |> List.map (fun arm ->
                            { arm with
                                Condition = Option.map expression arm.Condition
                                Value = expression arm.Value }),
                        resultLocal
                    )
                | HirIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                    HirIs(expression subject, subjectLocal, pattern, resultLocal, negated)
                | HirFail(local, nested, failureType, edge) ->
                    HirFail(local, expression nested, failureType, callFailure edge)
                | HirCatch(nested, local, handler, resultLocal) ->
                    HirCatch(expression nested, local, expression handler, resultLocal)
                | HirAttempt(nested, success, failed, payload, result) ->
                    HirAttempt(expression nested, success, failed, payload, result)
                | HirTryResult(nested, success, successField, failed, failedField, payload, failureType, edge) ->
                    HirTryResult(
                        expression nested,
                        success,
                        successField,
                        failed,
                        failedField,
                        payload,
                        failureType,
                        callFailure edge
                    )
                | HirAwait(site, nested) ->
                    let site =
                        match site with
                        | ExplicitAwait -> ExplicitAwait
                        | AwaitForProtocol target -> AwaitForProtocol(canonicalFunction target)

                    HirAwait(site, expression nested)
                | HirBlockValue(statements, tail) -> HirBlockValue(List.map statement statements, expression tail)
                | HirAtomicOperation(operation, plan, values) -> HirAtomicOperation(operation, plan, many values)
                | HirFloatOperation(operation, values) -> HirFloatOperation(operation, many values)
                | HirIntegerNamed(operation, values) -> HirIntegerNamed(operation, many values)
                | HirStructuredCallbackScope(target, values) ->
                    HirStructuredCallbackScope(canonicalFunction target, many values)
                | HirMutableSpanGetDisjointMutChecked(left, right, typeId, found, missing, edge) ->
                    HirMutableSpanGetDisjointMutChecked(
                        expression left,
                        expression right,
                        typeId,
                        found,
                        missing,
                        callFailure edge
                    )
                | HirConstantParameter _
                | HirAssociatedConstant _
                | HirFloatConstant _
                | HirInt32Constant _
                | HirInt64Constant _
                | HirUnsignedConstant _
                | HirStringConstant _
                | HirBooleanConstant _
                | HirUnitConstant
                | HirLocal _
                | HirPanic
                | HirTrap -> value.Kind

            { value with Kind = kind }

        and statement =
            function
            | HirLocalDeclaration(local, mutable', value, origin) ->
                HirLocalDeclaration(local, mutable', expression value, origin)
            | HirAssignment(local, value, origin) -> HirAssignment(local, expression value, origin)
            | HirFieldAssignment(target, value, origin) ->
                HirFieldAssignment(expression target, expression value, origin)
            | HirExpressionStatement(value, origin) -> HirExpressionStatement(expression value, origin)
            | HirReturn(local, value, origin) -> HirReturn(local, expression value, origin)
            | HirIf(condition, yes, no, origin) ->
                HirIf(expression condition, List.map statement yes, List.map statement no, origin)
            | HirWhile(condition, body, origin) -> HirWhile(expression condition, List.map statement body, origin)
            | HirLoop(body, origin) -> HirLoop(List.map statement body, origin)
            | HirDefer(cleanup, target, captures, origin) ->
                HirDefer(cleanup, canonicalFunction target, captures, origin)
            | HirUse(cleanup, local, target, value, origin) ->
                let target =
                    match target with
                    | StaticCleanupTarget target -> StaticCleanupTarget(canonicalFunction target)
                    | CallableEnvironmentCleanupTarget typeId -> CallableEnvironmentCleanupTarget typeId

                HirUse(cleanup, local, target, expression value, origin)
            | HirAwaitFor(body, origin) -> HirAwaitFor(List.map statement body, origin)
            | HirBlock(body, origin) -> HirBlock(List.map statement body, origin)
            | HirBreak _
            | HirContinue _ as other -> other

        let body (value: HirBody) =
            { value with
                Statements = List.map statement value.Statements
                TakeFailureDispositions =
                    value.TakeFailureDispositions
                    |> List.map (fun (index, dispositions) ->
                        index,
                        dispositions
                        |> List.map (function
                            | Discharged target -> Discharged(canonicalFunction target)
                            | Committed target -> Committed(canonicalFunction target)
                            | disposition -> disposition))
                    |> OwnershipObligations.canonicalTakeFailureDispositions }

        let importedHirTemplates =
            importedHirTemplates
            |> List.map (fun template ->
                { template with
                    Body = body template.Body })

        let canonicalDisjointFunctionId =
            let canonicalKey = "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
            let canonicalFailureType = Map.tryFind DisjointIndexErrorType hir.AuthenticatedTypes

            hir.CanonicalDisjointFunctionId
            |> Option.map canonicalFunction
            |> Option.orElseWith (fun () ->
                [ yield! program.Module.ImportedFunctions
                  yield! program.Module.ImportedFunctionTemplates ]
                |> List.tryFind (fun function' ->
                    function'.DeclarationKey = canonicalKey
                    && (StableKey.create function'.DeclarationKey
                        |> Result.toOption
                        |> Option.exists prepared.CanonicalDisjointFunctionKeys.Contains)
                    && function'.FailureType = canonicalFailureType)
                |> Option.map (_.FunctionId >> canonicalFunction))

        let hir =
            { hir with
                EntryFailureReports =
                    hir.EntryFailureReports
                    |> Map.toList
                    |> List.map (fun (main, plan) ->
                        canonicalFunction main,
                        { plan with
                            Cleanup = Option.map canonicalFunction plan.Cleanup
                            Reporter = Option.map canonicalFunction plan.Reporter })
                    |> Map.ofList
                CanonicalDisjointFunctionId = canonicalDisjointFunctionId
                PrimitiveAuthority =
                    HirPrimitiveAuthority.remapConformanceBindings canonicalFunction hir.PrimitiveAuthority
                Bodies = List.map body hir.Bodies
                FunctionTemplates =
                    hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body = body template.Body })
                Conformances =
                    hir.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            MethodBindings =
                                conformance.MethodBindings
                                |> List.map (fun binding ->
                                    { binding with
                                        Slot = canonicalFunction binding.Slot
                                        Target = canonicalFunction binding.Target }) })
                Interfaces =
                    hir.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        DefaultImplementation =
                                            method'.DefaultImplementation |> Option.map canonicalFunction }) })
                OpaqueInterfaces =
                    hir.OpaqueInterfaces
                    |> List.map (fun opaque ->
                        { opaque with
                            FunctionId = canonicalFunction opaque.FunctionId }) }

        let templatesById =
            importedHirTemplates @ hir.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        // The consumer call that starts each demand chain anchors a GR1 rejection inside a
        // capsule body, which has no source range in this program. Every application the
        // closure creates inherits the anchor of the application that demanded it.
        let origins = Dictionary<FunctionId, TextRange>()

        // The application whose body demanded each application first. An application
        // whose demand chain had no anchor yet when it was created (its outer was still
        // unanchored then) takes the nearest anchored ancestor's at the end, so a store
        // rejected inside a nested capsule body is located at the consumer call that
        // started its chain (C33: Iterator.Collect -> CollectIntoList -> CollectStep).
        let parents = Dictionary<FunctionId, FunctionId>()
        let mutable currentOuter: FunctionId option = None

        // An application the outer body demands that already exists (a seeded or earlier
        // application) keeps its first demander as parent too.
        let demandedBy (outer: FunctionId) (application: FunctionId) =
            if application <> outer then
                parents.TryAdd(application, outer) |> ignore

        for body in hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body) do
            for target, origin in Hir.bodyCallSites body do
                origins.TryAdd(target, origin) |> ignore

        let inheritOrigin (functionId: FunctionId) =
            currentOrigin
            |> Option.iter (fun origin -> origins.TryAdd(functionId, origin) |> ignore)

        let ensureApplication template arguments concrete (seed: HirFunctionApplication option) =
            let key = template, arguments

            match byKey.TryGetValue key with
            | true, existing when concrete && not existing.Concrete ->
                seed
                |> Option.filter (fun application ->
                    application.TemplateFunctionId = template && application.Arguments = arguments)
                |> Option.iter (fun application -> applicationAliases[application.FunctionId] <- existing.FunctionId)

                let upgraded = { existing with Concrete = true }
                byKey[key] <- upgraded
                byId[existing.FunctionId] <- upgraded
                currentOuter |> Option.iter (fun outer -> demandedBy outer existing.FunctionId)
                pending.Enqueue upgraded
                upgraded
            | true, existing ->
                seed
                |> Option.filter (fun application ->
                    application.TemplateFunctionId = template && application.Arguments = arguments)
                |> Option.iter (fun application -> applicationAliases[application.FunctionId] <- existing.FunctionId)

                currentOuter |> Option.iter (fun outer -> demandedBy outer existing.FunctionId)
                existing
            | false, _ ->
                let functionId, bodyId = allocateApplication ()

                let application: HirFunctionApplication =
                    match seed with
                    | Some existing ->
                        { existing with
                            FunctionId = functionId
                            BodyId = bodyId
                            Arguments = arguments
                            Concrete = concrete }
                    | None ->
                        { FunctionId = functionId
                          BodyId = bodyId
                          TemplateFunctionId = template
                          ConcurrencyPrimitive =
                            Map.tryFind template templatesById
                            |> Option.bind (fun template -> template.Body.ConcurrencyPrimitive)
                          Effects =
                            Map.tryFind template templatesById
                            |> Option.map (fun template -> template.Body.Effects)
                            |> Option.defaultValue Set.empty
                          Blocking =
                            Map.tryFind template templatesById
                            |> Option.map (fun template -> template.Body.Blocking)
                            |> Option.defaultValue BlockingUnknown
                          Arguments = arguments
                          GenerativeDomain =
                            Map.tryFind template templatesById
                            |> Option.bind (fun template ->
                                template.GenerativeParameter
                                |> Option.bind (fun parameter ->
                                    template.Parameters
                                    |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                                    |> Option.map (fun index -> arguments[index])))
                          LocalIds = []
                          InstantiationOrigin = currentOrigin
                          Concrete = concrete
                          Relations = RelationDescriptor.unspecified }

                byId.Add(functionId, application)
                byKey.Add(key, application)
                inheritOrigin functionId

                currentOuter
                |> Option.iter (fun outer -> parents.TryAdd(functionId, outer) |> ignore)

                pending.Enqueue application
                application

        let matchConformance available (conformance: SemanticConformance) actual arguments =
            let result =
                TypeNormalization.matchConformanceWithConstraints
                    normalization
                    applicationContext
                    available
                    conformance.ConformanceId
                    actual
                    arguments
                |> finishNormalization

            result

        TypeNormalization.enableAssociatedSelection normalization

        // Unbounded instantiation (GR1): the same rule as the binder's application closure,
        // over this closure's demand chain. A capsule body has no source range in this
        // program, so a rejection anchors at the consumer call that started the chain.
        let growth: InstantiationGrowth.Ledger<FunctionId, FunctionId * FunctionId * TypeId option> =
            InstantiationGrowth.create ()

        let growthDiagnostics = ResizeArray<Diagnostic>()

        let nominalNames =
            [ for definition in prepared.Imports.Types @ program.Module.Types -> definition.TypeId, definition.Name
              for template in prepared.Imports.TypeTemplates @ program.Module.TypeTemplates ->
                  template.Definition.TypeId, template.Definition.Name ]
            |> List.filter (snd >> System.String.IsNullOrEmpty >> not)
            |> Map.ofList

        let renderType =
            TypeDisplay.render
                { Builtins = SemanticContext.builtins program.Module.Context
                  Catalog = typeCatalog
                  SourceApplication = fun _ -> None
                  NominalName = fun typeId -> Map.tryFind typeId nominalNames }

        let renderArguments arguments =
            arguments |> List.map renderType |> String.concat ", "

        // Admits a new application of `template` demanded by `outer` at `site`, or records the
        // located rejection and refuses it. Returns the argument size for the record.
        let admitGrowth (outer: HirFunctionApplication) site template (arguments: TypeId list) =
            let size =
                InstantiationGrowth.size
                    (SemanticTypeCatalog.growthComponents typeCatalog)
                    (SemanticTypeCatalog.growthWeight typeCatalog)
                    arguments

            match InstantiationGrowth.tryGrowingAncestor growth (Some outer.FunctionId) site size with
            | None -> Some size
            | Some(earlier, cycle) ->
                if InstantiationGrowth.claimReport growth cycle then
                    let name =
                        Map.tryFind template templatesById
                        |> Option.map (fun template -> $"{template.Body.ModuleName}.{template.Body.Name}")
                        |> Option.defaultValue "a generic function"

                    growthDiagnostics.Add
                        { Id = "SEM385"
                          Category = Semantic
                          Stage = "binding"
                          FileId = Some program.Module.FileId
                          Range =
                            match origins.TryGetValue outer.FunctionId with
                            | true, origin -> Some origin
                            | _ -> None
                          Message =
                            $"generic instantiation grows without bound: '{name}' is instantiated with [{renderArguments arguments}] after [{renderArguments earlier.Arguments}] in the instantiation this call starts"
                          Related = []
                          Fixes = []
                          Notes = [] }

                None

        // A capsule keeps each explicit type-ascribed arm's selection; an application that
        // normalizes two of them to one member is rejected at the consumer call that
        // started the chain (ERROR-COMPOSE-001). Generated arms carry no selection.
        let duplicateSelectionsReported = HashSet<FunctionId>()

        let checkDuplicateSelections (outer: HirFunctionApplication) (template: HirFunctionTemplate) substitution =
            let duplicate =
                HirFacts.bodyExpressions template.Body
                |> List.tryPick (fun value ->
                    match value.Kind with
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.fold
                            (fun (selected: Set<TypeId>, found) arm ->
                                match found, arm.Selection with
                                | Some _, _
                                | None, None -> selected, found
                                | None, Some written ->
                                    let member' = substituteType substitution written

                                    if selected.Contains member' then selected, Some member'
                                    elif arm.Condition.IsNone then selected.Add member', None
                                    else selected, None)
                            (Set.empty, None)
                        |> snd
                    | _ -> None)

            match duplicate with
            | Some member' when duplicateSelectionsReported.Add outer.FunctionId ->
                growthDiagnostics.Add
                    { Id = "SEM415"
                      Category = Semantic
                      Stage = "binding"
                      FileId = Some program.Module.FileId
                      Range =
                        match origins.TryGetValue outer.FunctionId with
                        | true, origin -> Some origin
                        | _ -> None
                      Message =
                        $"type-ascribed arm selects '{renderType member'}', which an earlier arm already selects when '{template.Body.ModuleName}.{template.Body.Name}' is instantiated with [{renderArguments outer.Arguments}]"
                      Related = []
                      Fixes = []
                      Notes = [] }
            | _ -> ()

        let recordGrowth (outer: HirFunctionApplication) site (application: HirFunctionApplication) size =
            InstantiationGrowth.record
                growth
                application.FunctionId
                (Some outer.FunctionId)
                site
                size
                application.Arguments

            parents.TryAdd(application.FunctionId, outer.FunctionId) |> ignore

            match origins.TryGetValue outer.FunctionId with
            | true, origin -> origins.TryAdd(application.FunctionId, origin) |> ignore
            | _ -> ()

        // Each canonical template/argument key enters in discovery order.
        // New demands may upgrade Concrete from false to true once and
        // re-enqueue the same identity; the upgrade never runs backwards.
        // Type and callee demands therefore close over the canonical set.
        while pending.Count > 0 do
            let outer = pending.Dequeue()
            currentOuter <- Some outer.FunctionId

            currentOrigin <-
                match origins.TryGetValue outer.FunctionId with
                | true, origin -> Some origin
                | _ -> None

            match Map.tryFind outer.TemplateFunctionId templatesById with
            | None -> ()
            | Some template when outer.Arguments.Length = template.Parameters.Length ->
                let substitution =
                    List.zip template.Parameters outer.Arguments
                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                    |> Map.ofList

                Hir.bodyTypes template.Body |> List.iter (substituteType substitution >> ignore)
                checkDuplicateSelections outer template substitution

                Hir.bodyClosureFields template.Body
                |> List.choose (fun field -> Map.tryFind field closureFieldOwners)
                |> List.iter (substituteType substitution >> ignore)

                let available =
                    template.Constraints
                    |> List.map (fun constraint' ->
                        ({ Subject = substituteType substitution constraint'.Subject
                           InterfaceId = constraint'.InterfaceId
                           Arguments = constraint'.Arguments |> List.map (substituteType substitution) }
                        : SemanticConstraint))

                for target in Hir.bodyCallTargets template.Body do
                    match byId.TryGetValue target with
                    | true, nested ->
                        let arguments = nested.Arguments |> List.map (substituteType substitution)

                        let key = nested.TemplateFunctionId, arguments

                        let concrete = arguments |> List.forall isConcreteType

                        match byKey.TryGetValue key with
                        | true, existing when concrete && not existing.Concrete ->
                            demandedBy outer.FunctionId existing.FunctionId
                            let upgraded = { existing with Concrete = true }
                            byKey[key] <- upgraded
                            byId[existing.FunctionId] <- upgraded
                            pending.Enqueue upgraded
                        | false, _ ->
                            let site = outer.TemplateFunctionId, target, None

                            match admitGrowth outer site nested.TemplateFunctionId arguments with
                            | None -> ()
                            | Some size ->
                                let functionId, bodyId = allocateApplication ()

                                let application =
                                    { nested with
                                        FunctionId = functionId
                                        BodyId = bodyId
                                        Arguments = arguments
                                        Concrete = concrete }

                                byId.Add(functionId, application)
                                byKey.Add(key, application)
                                recordGrowth outer site application size
                                pending.Enqueue application
                        | true, existing -> demandedBy outer.FunctionId existing.FunctionId
                    | _ ->
                        match Map.tryFind target templatesById with
                        | Some nestedTemplate ->
                            let arguments =
                                nestedTemplate.Parameters
                                |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                            let key = target, arguments

                            let concrete = arguments |> List.forall isConcreteType

                            match byKey.TryGetValue key with
                            | true, existing when concrete && not existing.Concrete ->
                                demandedBy outer.FunctionId existing.FunctionId
                                let upgraded = { existing with Concrete = true }
                                byKey[key] <- upgraded
                                byId[existing.FunctionId] <- upgraded
                                pending.Enqueue upgraded
                            | false, _ ->
                                let site = outer.TemplateFunctionId, target, None

                                match admitGrowth outer site target arguments with
                                | None -> ()
                                | Some size ->
                                    let functionId, bodyId = allocateApplication ()

                                    let application: HirFunctionApplication =
                                        { FunctionId = functionId
                                          BodyId = bodyId
                                          TemplateFunctionId = target
                                          ConcurrencyPrimitive =
                                            Map.tryFind target templatesById
                                            |> Option.bind (fun template -> template.Body.ConcurrencyPrimitive)
                                          Effects = nestedTemplate.Body.Effects
                                          Blocking = nestedTemplate.Body.Blocking
                                          Arguments = arguments
                                          GenerativeDomain =
                                            nestedTemplate.GenerativeParameter
                                            |> Option.bind (fun parameter ->
                                                nestedTemplate.Parameters
                                                |> List.tryFindIndex (fun candidate -> candidate.TypeId = parameter)
                                                |> Option.map (fun index -> arguments[index]))
                                          LocalIds = []
                                          InstantiationOrigin = currentOrigin
                                          Concrete = concrete
                                          Relations = RelationDescriptor.unspecified }

                                    byId.Add(functionId, application)
                                    byKey.Add(key, application)

                                    recordGrowth outer site application size
                                    pending.Enqueue application
                            | true, existing -> demandedBy outer.FunctionId existing.FunctionId
                        | None -> ()

                for subject, interfaceId, interfaceArguments, slot in Hir.bodyInterfaceCalls template.Body do
                    let templateSlot, methodArguments =
                        match byId.TryGetValue slot with
                        | true, application ->
                            let arguments = application.Arguments |> List.map (substituteType substitution)

                            let concrete = arguments |> List.forall isConcreteType

                            ensureApplication application.TemplateFunctionId arguments concrete (Some application)
                            |> ignore

                            application.TemplateFunctionId, arguments
                        | _ -> slot, []

                    let actualSubject = substituteType substitution subject

                    let actualInterfaceArguments =
                        interfaceArguments |> List.map (substituteType substitution)

                    program.Module.Conformances
                    |> List.choose (fun conformance ->
                        if conformance.InterfaceId = interfaceId then
                            matchConformance available conformance actualSubject actualInterfaceArguments
                            |> Option.map (fun bindings -> conformance, bindings)
                        else
                            None)
                    |> List.iter (fun (conformance, bindings) ->
                        conformance.MethodBindings
                        |> List.tryFind (_.Slot >> (=) templateSlot)
                        |> Option.iter (fun { Target = target } ->
                            let interface' =
                                program.Module.Interfaces
                                |> List.find (fun value -> value.InterfaceId = interfaceId)

                            let method' =
                                interface'.Methods |> List.find (fun value -> value.FunctionId = templateSlot)

                            let target, arguments =
                                match byId.TryGetValue target with
                                | true, application when method'.GenericParameters.Length = methodArguments.Length ->
                                    let bindings =
                                        List.zip method'.GenericParameters methodArguments
                                        |> List.fold
                                            (fun state (parameter, argument) ->
                                                Map.add parameter.TypeId argument state)
                                            bindings

                                    application.TemplateFunctionId,
                                    application.Arguments |> List.map (substituteType bindings)
                                | true, application -> application.TemplateFunctionId, application.Arguments
                                | _ ->
                                    let arguments =
                                        match Map.tryFind target templatesById with
                                        | Some template ->
                                            ConformanceBinding.defaultRecipeArguments
                                                interface'
                                                conformance
                                                (substituteType bindings)
                                                (template.Parameters |> List.map _.TypeId)
                                                method'.GenericParameters.Length
                                                methodArguments
                                            |> Option.defaultValue (
                                                (conformance.Parameters
                                                 |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                                @ methodArguments
                                            )
                                        | None ->
                                            (conformance.Parameters
                                             |> List.map (fun parameter -> bindings[parameter.TypeId]))
                                            @ methodArguments

                                    target, arguments

                            let concrete = arguments |> List.forall isConcreteType

                            let site = outer.TemplateFunctionId, templateSlot, Some subject

                            if templatesById.ContainsKey target then
                                if byKey.ContainsKey((target, arguments)) then
                                    // A memoized implementation neither grows nor re-enters
                                    // the ledger.
                                    ensureApplication target arguments concrete None |> ignore
                                else
                                    match admitGrowth outer site target arguments with
                                    | Some size ->
                                        let application = ensureApplication target arguments concrete None
                                        recordGrowth outer site application size
                                    | None -> ()))
            | Some _ -> ()

        let rec anchoredOrigin visited functionId =
            let own =
                match origins.TryGetValue functionId with
                | true, origin when not (SyntheticOrigin.isSynthetic origin) -> Some origin
                | _ ->
                    match byId.TryGetValue functionId with
                    | true, application -> application.InstantiationOrigin
                    | _ -> None

            match own with
            | Some origin -> Some origin
            | None ->
                match parents.TryGetValue functionId with
                | true, parent when not (Set.contains parent visited) -> anchoredOrigin (Set.add parent visited) parent
                | _ -> None

        let applications =
            byKey.Values
            |> Seq.toList
            |> List.map (fun application ->
                let application =
                    { application with
                        InstantiationOrigin =
                            anchoredOrigin (Set.singleton application.FunctionId) application.FunctionId
                            |> Option.orElse application.InstantiationOrigin }

                match Map.tryFind application.TemplateFunctionId templatesById with
                | Some template when application.LocalIds.IsEmpty ->
                    let localIds =
                        Hir.bodyLocals template.Body
                        |> List.map (fun source ->
                            let target, next = SemanticContext.addLocal applicationContext
                            applicationContext <- next
                            source, target)

                    { application with LocalIds = localIds }
                | _ -> application)

        // A pattern node below a View or MutView subject of an imported template is projected
        // as the lent view of its field type (MirLowering.patternProjectionType). A source
        // template's binder requests that template-level view when it binds the pattern; an
        // imported template has no binder and its capsule carries only expression types, so a
        // binding no expression reads (TV-19b) is requested here from the same
        // PatternProjections facts declaration completion demands for every instance.
        let lentPatternViews =
            let builtins = SemanticContext.builtins applicationContext
            let _, _, definitions = copyFacts ()

            let viewOf typeId =
                match Map.tryFind typeId definitions |> Option.map _.Kind with
                | Some(HirView payload) -> Some(builtins.View, payload)
                | Some(HirMutView payload) -> Some(builtins.MutView, payload)
                | _ ->
                    SemanticTypeCatalog.tryApplicationById typeCatalog typeId
                    |> Option.bind (fun application ->
                        match application.Arguments with
                        | [ payload ] when
                            application.TemplateTypeId = builtins.View
                            || application.TemplateTypeId = builtins.MutView
                            ->
                            Some(application.TemplateTypeId, payload)
                        | _ -> None)

            let fieldType owner step =
                Map.tryFind owner definitions
                |> Option.bind (fun definition ->
                    match step with
                    | ExecutionPatternStep.CasePayload(caseId, index) ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId)
                        |> Option.bind (fun case -> List.tryItem index case.Fields)
                        |> Option.map _.Type
                    | ExecutionPatternStep.ProductField fieldId ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.FieldId = fieldId)
                        |> Option.map _.Type)

            let rec walk lent typeId steps =
                match steps with
                | [] -> Some(lent, typeId)
                | step :: rest ->
                    let template, owner =
                        match lent with
                        | Some template -> Some template, typeId
                        | None ->
                            match viewOf typeId with
                            | Some(template, payload) -> Some template, payload
                            | None -> None, typeId

                    fieldType owner step |> Option.bind (fun field -> walk template field rest)

            prepared.Imports.ExecutionBodies
            |> Map.toList
            |> List.collect (fun (_, dependencies) -> dependencies.PatternProjections)
            |> List.choose (fun (subjectType, steps) ->
                match walk None subjectType steps with
                | Some(Some template, payload) -> Some(template, payload)
                | _ -> None)
            |> List.distinct

        for template, payload in lentPatternViews do
            let _, next =
                SemanticTypeCatalog.requestApplication typeCatalog applicationContext template [ payload ]

            applicationContext <- next

        for application in SemanticTypeCatalog.takeGeneratedApplications typeCatalog do
            generatedTypeApplications.Add
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments
                  FieldIds = []
                  CaseIds = []
                  Concrete = false }

        let typeApplications =
            hir.TypeApplications @ (generatedTypeApplications |> Seq.toList)
            |> List.distinctBy _.TypeId
            |> List.map (fun application ->
                { application with
                    Concrete = application.Arguments |> List.forall isConcreteType })

        if growthDiagnostics.Count > 0 then
            Error(ImportedCompletionDiagnostics(growthDiagnostics |> Seq.toList))
        elif normalizationFailures.Count > 0 then
            Error(ImportedCompletionInvalid(String.concat "\n" normalizationFailures))
        else
            let importedTemplateBodyIds =
                importedHirTemplates
                |> List.map (fun template -> template.Body.FunctionId)
                |> Set.ofList

            let importedTemplateApplicationIds =
                applications
                |> List.choose (fun application ->
                    if importedTemplateBodyIds.Contains application.TemplateFunctionId then
                        Some application.FunctionId
                    else
                        None)
                |> Set.ofList

            // Application aliases relocate only applications. Keep descriptors on the actual
            // declaration/generated headers, then derive completed applications from templates.
            let sourceCoordinates =
                if hir.SourceCoordinates.Own.IsEmpty then
                    BodyReuse.emptySourceCoordinates
                else
                    let declarations =
                        hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body)
                        |> List.map _.FunctionId
                        |> Set.ofList

                    { hir.SourceCoordinates with
                        Own =
                            hir.SourceCoordinates.Own
                            |> Map.filter (fun identity _ -> declarations.Contains identity) }
                    |> BodyReuse.withApplications (
                        applications
                        |> Seq.filter (fun application -> templatesById.ContainsKey application.TemplateFunctionId)
                        |> Seq.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                    )

            { hir with
                Context = applicationContext
                Types = hir.Types @ (generatedTypes |> Seq.toList) |> List.distinctBy _.TypeId
                TypeModules = HirTypeModules.withImported prepared.Imports.DeclarationKeys hir.TypeModules
                StableTypeKeys =
                    SemanticTypeCatalog.stableTypeKeys typeCatalog
                    |> Map.map (fun _ key -> StableKey.value key)
                StableInterfaceKeys =
                    Map.fold
                        (fun keys id key -> Map.add id key keys)
                        hir.StableInterfaceKeys
                        prepared.Imports.DeclarationKeys.Interfaces
                StableFunctionKeys =
                    // Aliases relocate application requests, including IDs that collide with
                    // declarations. Declaration headers keep their IDs; their keys do too.
                    importedHirTemplates
                    |> Seq.map (fun template -> template.Body.FunctionId, template.Body.StableKey)
                    |> fun keys -> FunctionKeys.withFunctionKeys keys hir.StableFunctionKeys
                TypeApplications = typeApplications
                Bodies = hir.Bodies
                FunctionTemplates =
                    importedHirTemplates @ hir.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body = body template.Body })
                ImportedFunctionTemplateBodyIds = Set.union importedTemplateBodyIds importedTemplateApplicationIds
                FunctionApplications = applications
                SourceCoordinates = sourceCoordinates
                ConstantArguments = constantArguments.Values |> Seq.toList
                FixedArrays = hir.FixedArrays @ (generatedFixedArrays |> Seq.toList) }
            |> Hir.extendPrimitiveAuthority
            |> Result.mapError ImportedCompletionInvalid
            |> Result.map (fun completed ->
                { Hir = completed
                  Context = applicationContext })
