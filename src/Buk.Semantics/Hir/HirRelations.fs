// What this file is:
// The HirRelations normalization owner.
// What it does:
// Infers finite body boundary summaries, gives every function application its one relation
// contract (its template's, completed at its substitution), and normalizes exact associated
// descriptors.
// Why and how:
// The current invocation owns convergence counters and diagnostics; pinned summaries remain assertions and nonconvergence remains a rejection.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type internal HirRelationNormalization =
    { InvalidInferredRelations: bool
      InvalidInferredRelationDetails: ResizeArray<string>
      // Return statements of pinned bodies whose backing lies outside the stated
      // relation (SEM358); the first one per body, in source order.
      PinnedRelationMismatches: ResizeArray<TextRange>
      InterfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>
      FunctionApplicationsById: Map<FunctionId, HirFunctionApplication>
      Program: HirProgram
      InterfacesById: Map<InterfaceId, HirInterface> }

module internal HirRelations =
    open HirFacts

    let expandInterfaceConstraintsWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: Map<CallableContract, TypeId>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            interfacesById: Map<InterfaceId, HirInterface>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>
        )
        (available: (TypeId * InterfaceId * TypeId list) list)
        =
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

        Specialization.expandPrerequisites
            (fun (subject, interfaceId, arguments: TypeId list) ->
                match Map.tryFind interfaceId interfacesById with
                | Some interface' when interface'.Parameters.Length = arguments.Length ->
                    let bindings =
                        List.zip (interface'.Parameters |> List.map _.TypeId) arguments
                        |> Map.ofList
                        |> Map.add interface'.SelfTypeId subject

                    interface'.Constraints
                    |> List.map (fun value ->
                        substitute bindings value.Subject,
                        value.InterfaceId,
                        value.Arguments |> List.map (substitute bindings))
                | _ -> [])
            available


    let normalizeProgram
        (
            applications: Map<TypeId, HirTypeApplication>,
            builtins: BuiltinTypes,
            cases: Map<CaseId, HirCaseDefinition>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            fieldNames: Map<FieldId, string>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            program: HirProgram,
            relationTypes: Set<TypeId>,
            substitute: Map<TypeId, TypeId> -> TypeId -> TypeId,
            typeParameters: Set<TypeId>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            viewTypes: Set<TypeId>
        ) : HirRelationNormalization =
        let mutable invalidInferredRelations = false
        let invalidInferredRelationDetails = ResizeArray<string>()
        let pinnedRelationMismatches = ResizeArray<TextRange>()

        let pinnedFunctions =
            (program.Bodies |> List.map (fun body -> body.FunctionId, body.Relations))
            @ (program.FunctionTemplates
               |> List.map (fun template -> template.Body.FunctionId, template.Body.Relations))
            |> List.choose (fun (functionId, relations) ->
                if (RelationDescriptor.relations relations).IsEmpty then
                    None
                else
                    Some functionId)
            |> Set.ofList

        let interfaceMethods =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let ffiFunctions =
            program.ImportedFunctions
            |> List.choose (fun function' -> function'.Ffi |> Option.map (fun _ -> function'.FunctionId))
            |> Set.ofList

        let templatesOf (current: HirProgram) =
            current.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        let templateFunctionIds =
            program.FunctionTemplates |> List.map _.Body.FunctionId |> Set.ofList

        let borrowClassifier =
            HirTypeDefinition.borrowClassifier builtins.StringView typeParameters typeDefinitions fixedArrays

        // The one contract of a function application (GENERIC-CALLABLE-RESULT-001): the
        // template's relations, completed by the EL1 reading of the substituted signature
        // for every result path they leave undescribed (a template whose result depends on
        // its type arguments describes none), a missing reading loaned conservatively. A
        // template whose result's borrowed paths are known without its type arguments and
        // that has relations is not read again: its relations (inferred, or stated and, for
        // a body, checked against inference) describe those same paths, so a path they only
        // back holds no borrow. An application inside a template stays undetermined here
        // and is read at its own substitution. Lowering, MIR materialization and the ABI read this one
        // value.
        let applicationRelations (template: HirFunctionTemplate) (application: HirFunctionApplication) =
            let body = template.Body
            let stated = RelationDescriptor.relations body.Relations

            let invalid detail =
                invalidInferredRelations <- true

                invalidInferredRelationDetails.Add(
                    $"function#{FunctionId.value application.FunctionId}: application {detail}"
                )

                body.Relations

            if template.Parameters.Length <> application.Arguments.Length then
                invalid "arguments do not match its template's parameters"
            elif
                not stated.IsEmpty
                && (BodylessReading.borrowedPaths borrowClassifier.BorrowShape body.ResultType).IsSome
            then
                body.Relations
            else
                let substituted =
                    substitute (
                        List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                        |> Map.ofList
                    )

                let parameterTypes = body.Parameters |> List.map (_.Type >> substituted)

                // A body may return a borrowed field of a source as well as the whole source;
                // a view-struct field is its own precise source, so each borrowed field path
                // of a source is named beside it. A transfer source already carries every
                // dependency of its whole value (BA1), so its fields are not named again.
                let withFieldPaths (sources: BodylessSource list) =
                    sources
                    |> List.collect (fun source ->
                        match source.Authority with
                        | TransferSource _ -> [ source ]
                        | SharedSource
                        | ExclusiveSource
                        | WriteTokenSource ->
                            let fields =
                                BoundarySignature.item body.HasReceiver source.Place parameterTypes
                                |> Option.bind (BodylessReading.borrowedPaths borrowClassifier.BorrowShape)
                                |> Option.defaultValue []
                                |> List.choose (fun (path, _) ->
                                    if path.IsEmpty then
                                        None
                                    else
                                        Some
                                            { source with
                                                Place = { source.Place with Path = path } })

                            source :: fields)

                let sources =
                    BorrowClassifier.parameterSources
                        borrowClassifier
                        body.HasReceiver
                        (body.Parameters |> List.map _.Mode)
                        parameterTypes
                    |> Option.map withFieldPaths

                match
                    BorrowClassifier.conservativeReading borrowClassifier sources stated (substituted body.ResultType)
                with
                | [] -> body.Relations
                | added ->
                    let bound =
                        stated @ BodylessReading.bodyBound (sources |> Option.defaultValue []) added

                    match RelationDescriptor.create bound with
                    | Ok relations -> relations
                    | Error _ -> invalid "reading is not canonical"

        // How a body's callers pass its inputs; BA1 reads transfer sources from it.
        let bodySignature (body: HirBody) =
            BoundarySignature.create body.HasReceiver None (body.Parameters |> List.map _.Mode)

        let callableSignature (contract: CallableContract) =
            BoundarySignature.create false (Some contract.Invocation) contract.ParameterModes

        let callableRelations (current: HirProgram) =
            let templates = templatesOf current

            let declared =
                (current.Bodies
                 |> List.map (fun body -> body.FunctionId, (bodySignature body, body.Relations)))
                @ (current.FunctionTemplates
                   |> List.map (fun template ->
                       template.Body.FunctionId, (bodySignature template.Body, template.Body.Relations)))
                |> Map.ofList

            current.FunctionApplications
            |> List.fold
                (fun relations application ->
                    match Map.tryFind application.TemplateFunctionId templates with
                    | Some template ->
                        Map.add
                            application.FunctionId
                            (bodySignature template.Body, applicationRelations template application)
                            relations
                    | None ->
                        Map.tryFind application.TemplateFunctionId declared
                        |> Option.map (fun relation -> Map.add application.FunctionId relation relations)
                        |> Option.defaultValue relations)
                declared

        let implementationMethods = callableRelations program

        let conformanceRelations =
            program.Conformances
            |> List.collect (fun conformance ->
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = implementation } ->
                    Map.tryFind slot interfaceMethods
                    |> Option.bind (fun (owner, _, method') ->
                        if owner <> conformance.InterfaceId then
                            None
                        else
                            RelationDescriptor.instantiateAssociated
                                conformance.AssociatedRelations
                                method'.RelationApplications
                                method'.Relations
                            |> Result.toOption
                            |> Option.map (fun relations -> implementation, relations))))
            |> Map.ofList

        let selectExactConformance =
            HirTypes.selectExactConformanceWithFacts (applications, constructors, fixedArrays, program, typeDefinitions)

        let effectiveInterfaceMethod subject interfaceId interfaceArguments target =
            Map.tryFind target interfaceMethods
            |> Option.bind (fun (owner, _, _) ->
                if owner <> interfaceId then
                    None
                else
                    selectExactConformance subject interfaceId interfaceArguments
                    |> Option.bind (fun (conformance, _) ->
                        conformance.MethodBindings
                        |> List.tryFind (_.Slot >> (=) target)
                        |> Option.bind (
                            _.Target
                            >> fun implementation -> Map.tryFind implementation implementationMethods
                        )))

        let carriesView = HirTypes.carriesViewWithFacts (builtins, viewTypes)
        let mayCarryRelation = HirTypes.mayCarryRelationWithFacts (relationTypes)

        // The relations a caller applies to a callable call; None when the contract
        // states none and its result cannot carry a borrow.
        let callableCallRelations contract =
            let relations = CallableContract.callerRelations borrowClassifier contract

            if RelationDescriptor.isUnspecified relations then
                None
            else
                Some relations

        // The types that can hold a callable, and with it a closure's capture
        // dependencies, or a type parameter's value, which may carry a borrow once
        // substituted: callables, type parameters and every type whose fields, cases or
        // held payloads can hold one (MIR's MirFacts.callableReachableTypes over MIR's
        // monomorphic catalog).
        let callableHolders =
            let typeIds =
                Seq.append typeDefinitions.Keys fixedArrays.Keys
                |> Seq.append typeParameters
                |> Set.ofSeq

            let children typeId =
                match Map.tryFind typeId typeDefinitions with
                | Some definition ->
                    let payloads =
                        match definition.Kind with
                        | HirTuple elements -> elements
                        | HirView payload
                        | HirMutView payload
                        | HirSpan payload
                        | HirMutableSpan payload
                        | HirList payload
                        | HirSmallList(payload, _, _)
                        | HirSmallListIterator payload
                        | HirOwnedArray payload
                        | HirBox payload
                        | HirShared payload
                        | HirWeak payload
                        | HirAtomic payload -> [ payload ]
                        | _ -> []

                    payloads
                    @ (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                       |> List.map _.Type)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array -> [ array.ElementTypeId ])
                    |> Option.defaultValue []

            SemanticTypeGraph.typesReaching
                typeIds
                children
                (Seq.append
                    typeParameters
                    (typeDefinitions
                     |> Seq.choose (fun entry ->
                         match entry.Value.Kind with
                         | HirCallable _ -> Some entry.Key
                         | _ -> None)))

        // Retention flows (CARRIED-LOAN-CONTAINERS-001): every place a body stores a
        // value into, as (root local, stored value): declarations and assignments,
        // field and element assignments, container mutators, and calls whose contract
        // retains an argument into another (RelationDescriptor.retentions; without an
        // exact conformance a generic subject's slot contract applies, as at MIR call
        // sites). A root local that is not a parameter stands for the inputs stored into
        // it (flow-insensitive, so it only adds sources).
        let retentionFlows directMethods (body: HirBody) =
            let rec rootLocal (expression: HirExpression) =
                match expression.Kind with
                | HirLocal local -> Some local
                | HirField(receiver, _)
                | HirPass(_, _, _, _, receiver)
                | HirBinary(receiver, HirFixedArrayIndex, _) -> rootLocal receiver
                | _ -> None

            let rec statementFlows statements =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(local, _, value, _)
                    | HirAssignment(local, value, _) -> [ local, value ]
                    | HirFieldAssignment(place, value, _) ->
                        rootLocal place |> Option.map (fun local -> local, value) |> Option.toList
                    | HirIf(_, yes, no, _) -> statementFlows yes @ statementFlows no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> statementFlows body
                    | _ -> [])

            let rec statementExpressions statements =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _)
                    | HirUse(_, _, _, value, _) -> [ value ]
                    | HirFieldAssignment(place, value, _) -> [ place; value ]
                    | HirIf(condition, yes, no, _) -> condition :: statementExpressions yes @ statementExpressions no
                    | HirWhile(condition, body, _) -> condition :: statementExpressions body
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> statementExpressions body
                    | HirDefer _
                    | HirBreak _
                    | HirContinue _ -> [])

            let rec expressions (expression: HirExpression) =
                expression :: (HirExpression.children expression |> List.collect expressions)

            let callFlows (signature: BoundarySignature) relations arguments =
                RelationDescriptor.retentions signature relations
                |> List.choose (fun (targetBoundary, sourceBoundary) ->
                    Option.map2
                        (fun targetArgument sourceArgument ->
                            rootLocal targetArgument |> Option.map (fun local -> local, sourceArgument))
                        (BoundarySignature.item signature.HasReceiver targetBoundary arguments)
                        (BoundarySignature.item signature.HasReceiver sourceBoundary arguments)
                    |> Option.flatten)

            let expressionFlows =
                statementExpressions body.Statements
                |> List.collect expressions
                |> List.collect (fun expression ->
                    match expression.Kind with
                    | HirBinary(receiver, HirListAddReserved, value)
                    | HirListAdd(_, receiver, value, _, _, _, _)
                    | HirSmallListSet(receiver, _, value, _, _, _, _) ->
                        rootLocal receiver |> Option.map (fun local -> local, value) |> Option.toList
                    | HirCall(targetFunction, _, _, arguments) ->
                        Map.tryFind targetFunction directMethods
                        |> Option.map (fun (signature, relations) -> callFlows signature relations arguments)
                        |> Option.defaultValue []
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments, interfaceArguments) ->
                        effectiveInterfaceMethod subject interfaceId interfaceArguments targetFunction
                        |> Option.orElseWith (fun () ->
                            Map.tryFind targetFunction interfaceMethods
                            |> Option.filter (fun (owner, _, _) -> owner = interfaceId)
                            |> Option.map (fun (_, _, method') ->
                                BoundarySignature.create method'.HasReceiver None method'.ParameterModes,
                                method'.Relations))
                        |> Option.map (fun (signature, relations) -> callFlows signature relations arguments)
                        |> Option.defaultValue []
                    | _ -> [])

            statementFlows body.Statements @ expressionFlows

        // The locals of a body that receive stored values other than through their own
        // declaration or whole assignment: a container filled by a mutator or a
        // retaining call, or a struct whose field or element is assigned.
        let retainedLocals directMethods (body: HirBody) =
            let wholeStores =
                let rec collect statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(local, _, value, _)
                        | HirAssignment(local, value, _) -> [ local, value ]
                        | HirIf(_, yes, no, _) -> collect yes @ collect no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirAwaitFor(body, _)
                        | HirBlock(body, _) -> collect body
                        | _ -> [])

                collect body.Statements |> Set.ofList

            retentionFlows directMethods body
            |> List.filter (fun flow -> not (wholeStores.Contains flow))
            |> List.map fst
            |> Set.ofList

        // Retention (CARRIED-LOAN-CONTAINERS-001), inferred from a body for its
        // published contract: a Change parameter keeps the Take and Look inputs whose
        // values, or values derived from them (retentionFlows), the body stores into its
        // storage. A value moved between Change parameters is never a source, and a
        // view of a parameter's own storage derives from no input: MIR checks every
        // store against the published contract and rejects the rest (SEM351).
        let inferRetentions directMethods (body: HirBody) =
            let parameters =
                body.Parameters
                |> List.indexed
                |> List.map (fun (index, parameter) ->
                    parameter.LocalId,
                    ({ Root = BoundarySignature.indexRoot body.HasReceiver index
                       Path = [] },
                     parameter))
                |> Map.ofList

            let canHold typeId =
                mayCarryRelation Set.empty typeId || callableHolders.Contains typeId

            let flows = retentionFlows directMethods body
            let mutable derived = Map.empty<LocalId, Set<BoundaryPlace>>

            let rec inputs (expression: HirExpression) =
                if not (canHold expression.Type) then
                    Set.empty
                else
                    match expression.Kind with
                    | HirLocal local ->
                        match Map.tryFind local parameters with
                        | Some(root, parameter) when
                            parameter.Mode = Take
                            || (parameter.Mode = Look
                                && not (HirTypeDefinition.writeToken typeDefinitions parameter.Type))
                            ->
                            Set.singleton root
                        | Some _ -> Set.empty
                        | None -> Map.tryFind local derived |> Option.defaultValue Set.empty
                    | _ -> HirExpression.children expression |> List.map inputs |> Set.unionMany

            let mutable changed = true

            while changed do
                changed <- false

                for local, value in flows do
                    if not (Map.containsKey local parameters) then
                        let current = Map.tryFind local derived |> Option.defaultValue Set.empty
                        let next = Set.union current (inputs value)

                        if next <> current then
                            derived <- Map.add local next derived
                            changed <- true

            flows
            |> List.collect (fun (local, value) ->
                match Map.tryFind local parameters with
                | Some(root, parameter) when parameter.Mode = Change && canHold parameter.Type ->
                    inputs value
                    |> Set.remove root
                    |> Set.toList
                    |> List.map (fun source -> root, source)
                | _ -> [])
            |> List.groupBy fst
            |> List.map (fun (root, pairs) -> BackedBy(root, pairs |> List.map snd |> List.distinct |> List.sort))

        let inferResultRelations final pinned directMethods (body: HirBody) =
            if not (mayCarryRelation Set.empty body.ResultType) then
                body
            else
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

                let boundaryRootType place =
                    match place.Root with
                    | ResultRoot -> Some body.ResultType
                    | ReceiverRoot
                    | ParameterRoot _ ->
                        BoundarySignature.item body.HasReceiver place body.Parameters
                        |> Option.map _.Type
                    | _ -> None

                let boundaryPlaceType place =
                    boundaryRootType place
                    |> Option.bind (fun typeId -> boundaryType typeId place.Path)

                let rec publicPath typeId path =
                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> []
                    | _, Some { Kind = HirOpaque _ } -> []
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> name :: publicPath field.Type rest
                        | None ->
                            match
                                definition.Cases
                                |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            with
                            | Some case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    name :: fieldName :: publicPath case.Fields.Head.Type fieldRest
                                | _ -> name :: publicPath case.Fields.Head.Type rest
                            | None -> path
                    | _ -> path

                let normalizePlace place =
                    boundaryRootType place
                    |> Option.map (fun typeId ->
                        { place with
                            Path = publicPath typeId place.Path })
                    |> Option.defaultValue place

                let opaqueBoundary place =
                    boundaryPlaceType place
                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirOpaque _ -> true
                        | _ -> false)

                // A directly held write token passed by Look lends exclusive authority
                // over its referent (OD2b), so views derived from it are exclusive.
                let writeTokens =
                    HirTypeDefinition.writeTokens typeDefinitions (body.Parameters |> List.map _.Type)

                let mutable origins =
                    List.zip body.Parameters writeTokens
                    |> List.indexed
                    |> List.map (fun (index, (parameter, writeToken)) ->
                        let root = BoundarySignature.indexRoot body.HasReceiver index

                        let mode =
                            if parameter.Mode = Look && writeToken then
                                Change
                            else
                                parameter.Mode

                        parameter.LocalId, ({ Root = root; Path = [] }, AccessOrigin mode))
                    |> Map.ofList

                let mutable localFacts =
                    Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list>

                let mutable splitAliases = Map.empty<LocalId, HirExpression>

                let rec isSplitResult visiting (expression: HirExpression) =
                    match expression.Kind with
                    | HirBinary(_, HirMutableSpanSplitAt, _) -> true
                    | HirLocal local when not (Set.contains local visiting) ->
                        Map.tryFind local splitAliases
                        |> Option.exists (isSplitResult (Set.add local visiting))
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value) -> isSplitResult visiting value
                    | _ -> false

                let rec origin (expression: HirExpression) =
                    match expression.Kind with
                    | HirLocal local ->
                        Map.tryFind local origins
                        |> Option.orElseWith (fun () ->
                            Map.tryFind local localFacts
                            |> Option.bind (function
                                | [ ({ Root = ResultRoot; Path = [] }, source) ] -> Some source
                                | _ -> None))
                    | HirClosedThunk(_, captures, _, _) ->
                        captures
                        |> List.choose (fun (_, capture) ->
                            if mayCarryRelation Set.empty capture.Type then
                                origin capture
                            else
                                None)
                        |> List.distinct
                        |> function
                            | [ source ] -> Some source
                            | _ -> None
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary((HirPointerReinterpret | HirPointerNullable | HirAssumeNonNull), value) -> origin value
                    | HirUnary((HirStringAsBytes | HirMutableSpanAsSpan | HirSpanAsPointer | HirSpanUtf8View), value) ->
                        origin value
                        |> Option.map (fun (place, mode) -> place, InferredBorrowOrigin.derive (AccessOrigin Look) mode)
                    | HirUnary(HirMutableSpanAsPointer, value) -> origin value
                    // A view of an input's own storage: none of a Take input's (BA1).
                    | HirUnary((HirListAsSpan | HirFixedArrayAsSpan | HirSmallListAsSpan), value) ->
                        origin value
                        |> Option.bind (fun (place, mode) ->
                            InferredBorrowOrigin.deriveStorageView (AccessOrigin Look) mode
                            |> Option.map (fun mode -> place, mode))
                    | HirUnary((HirOwnedArrayAsPointer | HirListAsMutableSpan | HirListIntoIter | HirSmallListIntoIter | HirFixedArrayAsMutableSpan | HirSmallListAsMutableSpan),
                               value) ->
                        origin value
                        |> Option.bind (fun (place, mode) ->
                            InferredBorrowOrigin.deriveStorageView mode mode
                            |> Option.map (fun mode -> place, mode))
                    | HirBinary(value,
                                (HirSpanPrefix | HirSpanSuffix | HirSpanSlice | HirMutableSpanSlice | HirMutableSpanSplitAt | HirMutableSpanGetDisjointMut | HirFixedArrayIndex | HirPointerOffset),
                                _)
                    | HirBinary(value, (HirSpanFromRaw _ | HirMutableSpanFromRaw _), _) -> origin value
                    | HirField(value, field) ->
                        origin value
                        |> Option.bind (fun (place, mode) ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                let projectedPath =
                                    match
                                        isSplitResult Set.empty value,
                                        opaqueBoundary place,
                                        Map.tryFind value.Type typeDefinitions
                                    with
                                    | true, _, _ -> place.Path
                                    | false, true, _ -> place.Path
                                    | false, false, Some { Kind = HirOpaque _ }
                                    | false, false, Some { Kind = HirView _ }
                                    | false, false, Some { Kind = HirMutView _ } -> place.Path
                                    | _ -> place.Path @ [ name ]

                                let mode =
                                    match Map.tryFind expression.Type typeDefinitions with
                                    | Some { Kind = HirView _ }
                                    | Some { Kind = HirSpan _ } -> AccessOrigin Look
                                    | Some { Kind = HirMutView _ }
                                    | Some { Kind = HirMutableSpan _ } -> AccessOrigin Change
                                    | _ when
                                        mayCarryRelation Set.empty expression.Type
                                        && not (carriesView Set.empty expression.Type)
                                        ->
                                        BackingOrigin
                                    | _ -> mode
                                    |> fun derived -> InferredBorrowOrigin.derive derived mode

                                { place with Path = projectedPath }, mode))
                    // A single-value owner's creation takes its payload, whose
                    // dependencies the owner carries (BA1; BorrowCalls.ownerCreation).
                    | HirBoxCreate(_, _, ({ Kind = HirPass(_, Take, _, _, _) } as payload) :: _) when
                        mayCarryRelation Set.empty expression.Type
                        ->
                        origin payload
                    | HirCall(targetFunction, _, _, arguments) ->
                        if mayCarryRelation Set.empty expression.Type then
                            Map.tryFind targetFunction directMethods
                            |> Option.bind (fun (signature, relations) -> callOrigin None signature relations arguments)
                        else
                            None
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments, interfaceArguments) ->
                        if mayCarryRelation Set.empty expression.Type then
                            effectiveInterfaceMethod subject interfaceId interfaceArguments targetFunction
                            |> Option.bind (fun (signature, relations) -> callOrigin None signature relations arguments)
                        else
                            None
                    | HirCallableCall(callable, _, _, arguments) ->
                        if mayCarryRelation Set.empty expression.Type then
                            Map.tryFind callable.Type typeDefinitions
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | HirCallable contract ->
                                    callableCallRelations contract
                                    |> Option.bind (fun relations ->
                                        callOrigin (Some callable) (callableSignature contract) relations arguments)
                                | _ -> None)
                        else
                            None
                    | _ -> None

                and callOrigin callable (signature: BoundarySignature) relations arguments =
                    let hasReceiver = signature.HasReceiver

                    let source =
                        InferredBorrowOrigin.resultOrigins signature relations
                        |> List.choose (function
                            | { Path = [] }, Some([ source ], kind) -> Some(source, kind)
                            | _ -> None)

                    match source with
                    | [ boundary, borrowMode ] ->
                        let candidate =
                            BoundarySignature.item hasReceiver boundary arguments
                            |> Option.orElseWith (fun () ->
                                match boundary.Root, boundary.Path, callable with
                                | EnvironmentRoot, [], Some callable -> Some callable
                                | _ -> None)

                        candidate
                        |> Option.bind origin
                        |> Option.map (fun (place, kind) ->
                            { place with
                                Path = place.Path @ boundary.Path },
                            InferredBorrowOrigin.through borrowMode kind)
                    | _ -> None

                let mutable ownedLocals = Set.empty
                let mutable deferredLocals = Set.empty

                // An owned array's creation stores what its initializer returns for
                // each element, so the array carries the initializer's facts
                // (CARRIED-LOAN-CONTAINERS-001); a list's creation owns fresh storage.
                let ownedArrayInitializer (expression: HirExpression) =
                    match expression.Kind with
                    | HirBoxCreate(_, _, [ _; _; _; initializer ]) when
                        Map.tryFind expression.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirOwnedArray _ -> true
                            | _ -> false)
                        ->
                        Some initializer
                    | _ -> None

                let rec independent (expression: HirExpression) =
                    match expression.Kind with
                    | HirAssociatedConstant _
                    | HirConstantParameter _
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant -> true
                    | HirUnary((HirProcessArgumentCount _ | HirProcessArgument _), _) -> true
                    | HirUnary((HirStringByteCount | HirSpanCount | HirMutableSpanCount | HirFixedArrayCount | HirListCount | HirListCapacity | HirListIsEmpty),
                               _) -> true
                    | HirUnary((HirPointerRead | HirPointerTake | HirOutTake | HirAssumeInit), _) -> true
                    | HirLocal local -> Set.contains local ownedLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value) -> independent value
                    | HirField(value, _) -> independent value
                    | HirBinary(left, _, right) -> independent left && independent right
                    | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
                        independent left && independent right
                    | HirProduct(_, fields) -> fields |> List.forall (snd >> independent)
                    | HirFixedArray values -> values |> List.forall independent
                    | HirFixedArrayRepeat(value, _) -> independent value
                    | HirSumCase(_, _, values) -> values |> List.forall independent
                    // A list's creation owns fresh, empty storage; an owned array's
                    // holds what its initializer returns; a single-value owner's takes
                    // its payload (origin, BorrowCalls.ownerCreation).
                    | HirBoxCreate(_, _, { Kind = HirPass(_, Take, _, _, _) } :: _) -> false
                    | HirBoxCreate _ -> ownedArrayInitializer expression |> Option.forall independent
                    | _ -> false

                let rec deferred (expression: HirExpression) =
                    match expression.Kind with
                    | HirCall _
                    | HirCallableCall _
                    | HirInterfaceCall _ -> true
                    | HirLocal local -> Set.contains local deferredLocals
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirAwait(_, value) -> deferred value
                    | _ -> false

                let rec changesExpression (expression: HirExpression) =
                    match expression.Kind with
                    | HirPass(_, Change, _, _, _) -> true
                    | HirClosedThunk(_, values, _, _) -> values |> List.map snd |> List.exists changesExpression
                    | HirCall(_, _, _, values)
                    | HirBoxCreate(_, _, values)
                    | HirInterfaceCall(_, _, _, _, _, values, _)
                    | HirAtomicOperation(_, _, values)
                    | HirIntegerNamed(_, values)
                    | HirStructuredCallbackScope(_, values)
                    | HirSumCase(_, _, values) -> values |> List.exists changesExpression
                    | HirCallableCall(callable, _, _, values) ->
                        changesExpression callable || (values |> List.exists changesExpression)
                    | HirListReserve(receiver, additional, _) ->
                        changesExpression receiver || changesExpression additional
                    | HirListAdd(_, receiver, value, _, _, _, _) ->
                        changesExpression receiver || changesExpression value
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        changesExpression receiver || changesExpression index || changesExpression value
                    | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
                        changesExpression left || changesExpression right
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _) -> changesExpression value
                    | HirBinary(left, _, right) -> changesExpression left || changesExpression right
                    | HirProduct(_, fields) -> fields |> List.exists (snd >> changesExpression)
                    | HirFixedArray values -> values |> List.exists changesExpression
                    | HirFixedArrayRepeat(value, _) -> changesExpression value
                    | HirScratchAllocator _ -> false
                    | HirMatch(subject, _, arms, _) ->
                        changesExpression subject
                        || (arms
                            |> List.exists (fun arm ->
                                (arm.Condition |> Option.exists changesExpression)
                                || changesExpression arm.Value))
                    | HirIs(value, _, _, _, _)
                    | HirFail(_, value, _, _)
                    | HirAttempt(value, _, _, _, _)
                    | HirTryResult(value, _, _, _, _, _, _, _)
                    | HirAwait(_, value) -> changesExpression value
                    | HirCatch(value, _, handler, _) -> changesExpression value || changesExpression handler
                    | HirAssociatedConstant _
                    | HirConstantParameter _
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
                    | HirFunctionAddress _
                    | HirInterfaceMethodAddress _
                    | HirScratchAllocator _
                    | HirLocal _
                    | HirPanic
                    | HirTrap -> false

                let rec changes statements =
                    statements
                    |> List.exists (function
                        | HirAssignment(_, value, _)
                        | HirFieldAssignment(_, value, _) ->
                            mayCarryRelation Set.empty value.Type || changesExpression value
                        | HirLocalDeclaration(_, _, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _) -> changesExpression value
                        | HirIf(condition, yes, no, _) -> changesExpression condition || changes yes || changes no
                        | HirWhile(condition, body, _) -> changesExpression condition || changes body
                        | HirLoop(body, _)
                        | HirAwaitFor(body, _)
                        | HirBlock(body, _) -> changes body
                        | HirDefer(_, _, captures, _) -> captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                        | HirUse(_, _, _, value, _) -> changesExpression value
                        | HirBreak _
                        | HirContinue _ -> false)

                let mutable scalarOrigins = origins |> Map.map (fun _ source -> [ source ])
                let mutable scalarAliases = Map.empty<LocalId, HirExpression>

                let rec outcome (expression: HirExpression) =
                    let strict values =
                        values
                        |> List.fold
                            (fun (prefixSuccess, failure) value ->
                                let success, nestedFailure = outcome value
                                prefixSuccess && success, failure || (prefixSuccess && nestedFailure))
                            (true, false)

                    match expression.Kind with
                    | HirAssociatedConstant _
                    | HirConstantParameter _
                    | HirInt32Constant _
                    | HirInt64Constant _
                    | HirUnsignedConstant _
                    | HirStringConstant _
                    | HirBooleanConstant _
                    | HirUnitConstant
                    | HirFunctionAddress _
                    | HirInterfaceMethodAddress _
                    | HirScratchAllocator _
                    | HirLocal _ -> true, false
                    | HirClosedThunk(_, captures, _, _) -> captures |> List.map snd |> strict
                    | HirPanic
                    | HirTrap -> false, false
                    | HirTransfer(_, _, value)
                    | HirPass(_, _, _, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value)
                    | HirUnary(_, value)
                    | HirField(value, _)
                    | HirIs(value, _, _, _, _)
                    | HirAwait(_, value) -> outcome value
                    | HirBinary(left, _, right) -> strict [ left; right ]
                    | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
                        let success, argumentFailure = strict [ left; right ]
                        success, argumentFailure || success
                    | HirAtomicOperation(_, _, values) -> strict values
                    | HirIntegerNamed(_, values) -> strict values
                    | HirStructuredCallbackScope(_, values) -> strict values
                    | HirProduct(_, fields) -> fields |> List.map snd |> strict
                    | HirFixedArray values -> strict values
                    | HirFixedArrayRepeat(value, _) -> outcome value
                    | HirSumCase(_, _, values) -> strict values
                    | HirCall(_, _, failure, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirCallableCall(callable, _, failure, values) ->
                        let success, argumentFailure = strict (callable :: values)
                        success, argumentFailure || (success && failure.IsSome)
                    | HirInterfaceCall(_, _, _, _, failure, values, _) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || (success && failure.IsSome)
                    | HirBoxCreate(_, _, values) ->
                        let success, argumentFailure = strict values
                        success, argumentFailure || success
                    | HirListReserve(receiver, additional, _) ->
                        let success, argumentFailure = strict [ receiver; additional ]
                        success, argumentFailure || success
                    | HirListAdd(_, receiver, value, _, _, _, _) ->
                        let success, argumentFailure = strict [ receiver; value ]
                        success, argumentFailure || success
                    | HirSmallListSet(receiver, index, value, _, _, _, _) ->
                        let success, argumentFailure = strict [ receiver; index; value ]
                        success, argumentFailure || success
                    | HirFail(_, value, _, _) ->
                        let success, nestedFailure = outcome value
                        false, nestedFailure || success
                    | HirMatch(subject, _, arms, _) ->
                        let subjectSuccess, subjectFailure = outcome subject

                        let armOutcomes =
                            arms
                            |> List.map (fun arm ->
                                match arm.Condition with
                                | Some condition ->
                                    let conditionSuccess, conditionFailure = outcome condition
                                    let valueSuccess, valueFailure = outcome arm.Value

                                    conditionSuccess && valueSuccess,
                                    conditionFailure || (conditionSuccess && valueFailure)
                                | None -> outcome arm.Value)

                        subjectSuccess && (armOutcomes |> List.exists fst),
                        subjectFailure || (subjectSuccess && (armOutcomes |> List.exists snd))
                    | HirCatch(value, _, handler, _) ->
                        let valueSuccess, valueFailure = outcome value
                        let handlerSuccess, handlerFailure = outcome handler
                        valueSuccess || (valueFailure && handlerSuccess), valueFailure && handlerFailure
                    | HirAttempt(value, _, _, _, _) ->
                        let success, failure = outcome value
                        success || failure, false
                    | HirTryResult(value, _, _, _, _, _, _, _) ->
                        let success, failure = outcome value
                        success, failure || success

                let armCanSucceed arm =
                    (arm.Condition |> Option.forall (fun condition -> outcome condition |> fst))
                    && (outcome arm.Value |> fst)

                let rec scalarOriginAt visiting path (expression: HirExpression) =
                    let nested value = scalarOriginAt visiting path value

                    let appendPath sources =
                        sources
                        |> List.map (fun (source, mode) ->
                            { source with
                                Path = source.Path @ path },
                            mode)

                    match expression.Kind with
                    | HirLocal local ->
                        Map.tryFind local scalarOrigins
                        |> Option.map appendPath
                        |> Option.orElseWith (fun () ->
                            if Set.contains local visiting then
                                None
                            else
                                Map.tryFind local scalarAliases
                                |> Option.bind (scalarOriginAt (Set.add local visiting) path))
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value)
                    | HirOpaquePack(_, value)
                    | HirErasedPack(_, _, value) -> nested value
                    | HirField(value, field) ->
                        Map.tryFind field fieldNames
                        |> Option.bind (fun name ->
                            let path =
                                match Map.tryFind value.Type typeDefinitions with
                                | Some { Kind = HirView _ }
                                | Some { Kind = HirMutView _ } -> path
                                | _ -> name :: path

                            scalarOriginAt visiting path value)
                    | HirProduct(_, fields) ->
                        match path with
                        | name :: rest ->
                            fields
                            |> List.tryPick (fun (field, value) ->
                                if Map.tryFind field fieldNames = Some name then
                                    Some(scalarOriginAt visiting rest value)
                                else
                                    None)
                            |> Option.flatten
                        | [] -> origin expression |> Option.map (List.singleton >> appendPath)
                    | HirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            match path with
                            | caseName :: rest when caseName = case.Name && case.Fields.Length = 1 ->
                                values |> List.tryHead |> Option.bind (scalarOriginAt visiting rest)
                            | caseName :: fieldName :: rest when caseName = case.Name ->
                                List.zip case.Fields values
                                |> List.tryPick (fun (field, value) ->
                                    if field.Name = fieldName then
                                        Some(scalarOriginAt visiting rest value)
                                    else
                                        None)
                                |> Option.flatten
                            | _ -> None)
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.filter armCanSucceed
                        |> List.map (fun arm -> scalarOriginAt visiting path arm.Value)
                        |> List.fold (Option.map2 (@)) (Some [])
                        |> Option.map (List.distinct >> List.sort)
                    | HirCatch(value, _, handler, _) ->
                        let valueSuccess, valueFailure = outcome value

                        match valueSuccess, valueFailure with
                        | true, true ->
                            Option.map2 (@) (scalarOriginAt visiting path value) (scalarOriginAt visiting path handler)
                            |> Option.map (List.distinct >> List.sort)
                        | true, false -> scalarOriginAt visiting path value
                        | false, true -> scalarOriginAt visiting path handler
                        | false, false -> None
                    | _ -> origin expression |> Option.map (List.singleton >> appendPath)

                let scalarOrigin = scalarOriginAt Set.empty []

                let projectFacts
                    (path: string list)
                    (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
                    =
                    values
                    |> List.choose (fun (target, (source, mode)) ->
                        let shared = min target.Path.Length path.Length

                        if List.take shared target.Path <> List.take shared path then
                            None
                        elif target.Path.Length <= path.Length then
                            Some(
                                { Root = ResultRoot; Path = [] },
                                ({ source with
                                    Path = source.Path @ (path |> List.skip target.Path.Length) },
                                 mode)
                            )
                        else
                            Some(
                                { Root = ResultRoot
                                  Path = target.Path |> List.skip path.Length },
                                (source, mode)
                            ))
                    |> List.distinct
                    |> List.sort

                let noSuccess expression = outcome expression |> fst |> not

                let rec facts (target: BoundaryPlace) (expression: HirExpression) =
                    match expression.Kind with
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> facts target nested
                    | HirLocal local ->
                        match Map.tryFind local localFacts with
                        | Some values ->
                            values
                            |> List.map (fun (localTarget: BoundaryPlace, source) ->
                                { target with
                                    Path = target.Path @ localTarget.Path },
                                source)
                            |> Some
                        | None -> factsCore target expression
                    | _ -> factsCore target expression

                and factsCore (target: BoundaryPlace) (expression: HirExpression) =
                    match expression.Kind with
                    | _ when not (mayCarryRelation Set.empty expression.Type) -> Some []
                    | HirBoxCreate _ when (ownedArrayInitializer expression).IsSome ->
                        ownedArrayInitializer expression |> Option.bind (facts target)
                    | HirCall(targetFunction, _, _, arguments) ->
                        match
                            Map.tryFind targetFunction directMethods
                            |> Option.bind (fun (signature, relations) ->
                                callFacts None target signature relations arguments)
                        with
                        | Some facts -> Some facts
                        | None when Set.contains targetFunction ffiFunctions -> Some []
                        | None when not (mayCarryRelation Set.empty expression.Type) -> Some []
                        | None -> None
                    | HirInterfaceCall(subject, interfaceId, targetFunction, _, _, arguments, interfaceArguments) ->
                        effectiveInterfaceMethod subject interfaceId interfaceArguments targetFunction
                        |> Option.bind (fun (signature, relations) ->
                            callFacts None target signature relations arguments)
                    | HirCallableCall(callable, _, _, arguments) ->
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                callableCallRelations contract
                                |> Option.bind (fun relations ->
                                    match
                                        callFacts
                                            (Some callable)
                                            target
                                            (callableSignature contract)
                                            relations
                                            arguments
                                    with
                                    | Some facts -> Some facts
                                    | None when RelationDescriptor.relations relations |> List.isEmpty -> Some []
                                    | None -> None)
                            | _ -> None)
                    | HirBinary(source, HirMutableSpanSplitAt, _) ->
                        origin source
                        |> Option.map (fun backing ->
                            [ { target with
                                  Path = target.Path @ [ "0" ] },
                              backing
                              { target with
                                  Path = target.Path @ [ "1" ] },
                              backing ])
                    | HirMutableSpanGetDisjointMutChecked(left, _, _, _, _, _)
                    | HirBinary(left, HirMutableSpanGetDisjointMut, _) -> facts target left
                    | _ ->
                        match origin expression with
                        | Some source when mayCarryRelation Set.empty expression.Type -> Some [ target, source ]
                        | Some _ -> Some []
                        | None when independent expression -> Some []
                        | None -> compositeFacts target expression

                and compositeFacts target (expression: HirExpression) =
                    match expression.Kind with
                    | HirUnary((HirPointerNullable | HirAssumeNonNull | HirPointerReinterpret), source)
                    | HirBinary(source, HirPointerOffset, _) -> facts target source
                    | HirOpaquePack(_, value) ->
                        facts { Root = ResultRoot; Path = [] } value
                        |> Option.map (List.map (fun (_, source) -> target, source))
                    | HirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, value) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    Map.tryFind field fieldNames
                                    |> Option.bind (fun name ->
                                        let target =
                                            if opaqueBoundary target then
                                                target
                                            else
                                                { target with
                                                    Path = target.Path @ [ name ] }

                                        facts target value |> Option.map (fun nested -> accumulated @ nested))))
                            (Some [])
                    | HirFixedArray values ->
                        values
                        |> List.fold (fun state value -> Option.map2 (@) state (facts target value)) (Some [])
                    | HirFixedArrayRepeat(value, _) -> facts target value
                    | HirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            List.zip case.Fields values
                            |> List.fold
                                (fun state (field, value) ->
                                    state
                                    |> Option.bind (fun accumulated ->
                                        let nestedPath =
                                            if case.Fields.Length = 1 then
                                                target.Path @ [ case.Name ]
                                            else
                                                target.Path @ [ case.Name; field.Name ]

                                        facts { target with Path = nestedPath } value
                                        |> Option.map (fun nested -> accumulated @ nested)))
                                (Some []))
                    | HirMatch(_, _, arms, _) ->
                        arms
                        |> List.filter armCanSucceed
                        |> List.fold
                            (fun state arm ->
                                Option.map2
                                    (fun accumulated nested -> accumulated @ nested)
                                    state
                                    (facts target arm.Value))
                            (Some [])
                    | HirCatch(value, _, handler, _) ->
                        match outcome value with
                        | true, true ->
                            Option.map2
                                (fun success failure -> success @ failure)
                                (facts target value)
                                (facts target handler)
                        | true, false -> facts target value
                        | false, true -> facts target handler
                        | false, false -> None
                    | HirBinary(source, operation, _) when
                        operation = HirSpanGetChecked
                        || operation = HirMutableSpanGetChecked
                        || operation = HirMutableSpanGetMutChecked
                        || operation = HirListGetChecked
                        ->
                        origin source
                        |> Option.map (fun origin ->
                            [ { target with
                                  Path = target.Path @ OptionSemanticRoles.payloadPath },
                              origin ])
                    | HirUnary((HirSpanNext | HirMutableSpanNext | HirListNext), source) ->
                        origin source
                        |> Option.map (fun origin ->
                            [ { target with
                                  Path = target.Path @ OptionSemanticRoles.payloadPath },
                              origin ])
                    | _ -> None

                and callFacts callable target (signature: BoundarySignature) relations arguments =
                    let hasReceiver = signature.HasReceiver

                    let boundaryOrigins boundary =
                        let candidate =
                            BoundarySignature.item hasReceiver boundary arguments
                            |> Option.orElseWith (fun () ->
                                match boundary.Root, boundary.Path, callable with
                                | EnvironmentRoot, [], Some callable -> Some callable
                                | _ -> None)

                        candidate
                        |> Option.bind (fun argument ->
                            match
                                if mayCarryRelation Set.empty argument.Type then
                                    origin argument |> Option.map List.singleton
                                else
                                    scalarOrigin argument
                            with
                            | Some sources ->
                                sources
                                |> List.map (fun (source, mode) ->
                                    { source with
                                        Path = source.Path @ boundary.Path },
                                    mode)
                                |> Some
                            | None ->
                                facts { Root = ResultRoot; Path = [] } argument
                                |> Option.map (fun values ->
                                    values
                                    |> List.choose (fun (argumentTarget, (source, mode)) ->
                                        let shared = min argumentTarget.Path.Length boundary.Path.Length

                                        if List.take shared argumentTarget.Path = List.take shared boundary.Path then
                                            let suffix =
                                                if argumentTarget.Path.Length <= boundary.Path.Length then
                                                    boundary.Path |> List.skip argumentTarget.Path.Length
                                                else
                                                    []

                                            Some(
                                                { source with
                                                    Path = source.Path @ suffix },
                                                mode
                                            )
                                        else
                                            None)))

                    let resultRelations = InferredBorrowOrigin.resultOrigins signature relations

                    if resultRelations.IsEmpty then
                        None
                    else
                        resultRelations
                        |> List.fold
                            (fun state (result, origin) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    match origin with
                                    | None -> Some accumulated
                                    | Some(sources, kind) ->
                                        sources
                                        |> List.map boundaryOrigins
                                        |> List.fold
                                            (fun state mapped ->
                                                Option.map2
                                                    (fun current values ->
                                                        (values
                                                         |> List.map (fun (source, original) ->
                                                             { target with
                                                                 Path = target.Path @ result.Path },
                                                             (source, InferredBorrowOrigin.through kind original)))
                                                        @ current)
                                                    state
                                                    mapped)
                                            (Some accumulated)))
                            (Some [])

                let rec declarations statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(local, mutable', value, _) -> [ local, mutable', value ]
                        | HirIf(_, yes, no, _) -> declarations yes @ declarations no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> declarations body
                        | _ -> [])

                let rec assignments statements =
                    statements
                    |> List.collect (function
                        | HirAssignment(local, _, _) -> [ local ]
                        | HirIf(_, yes, no, _) -> assignments yes @ assignments no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> assignments body
                        | _ -> [])

                let assigned = assignments body.Statements |> Set.ofList

                let aliases =
                    declarations body.Statements
                    |> List.choose (fun (local, _, value) ->
                        if not (assigned.Contains local) then
                            Some(local, value)
                        else
                            None)

                splitAliases <- aliases |> Map.ofList

                scalarAliases <- aliases |> Map.ofList

                let rec expressions (expression: HirExpression) =
                    expression
                    :: (match expression.Kind with
                        | HirCall(_, _, _, values)
                        | HirBoxCreate(_, _, values)
                        | HirInterfaceCall(_, _, _, _, _, values, _)
                        | HirSumCase(_, _, values) -> values |> List.collect expressions
                        | HirTransfer(_, _, value)
                        | HirPass(_, _, _, _, value)
                        | HirOpaquePack(_, value)
                        | HirErasedPack(_, _, value)
                        | HirUnary(_, value)
                        | HirField(value, _)
                        | HirIs(value, _, _, _, _)
                        | HirFail(_, value, _, _)
                        | HirAttempt(value, _, _, _, _)
                        | HirTryResult(value, _, _, _, _, _, _, _) -> expressions value
                        | HirBinary(left, _, right)
                        | HirCatch(left, _, right, _) -> expressions left @ expressions right
                        | HirProduct(_, fields) -> fields |> List.collect (snd >> expressions)
                        | HirFixedArray values -> values |> List.collect expressions
                        | HirFixedArrayRepeat(value, _) -> expressions value
                        | HirMatch(subject, _, arms, _) ->
                            expressions subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressions |> Option.defaultValue [])
                                   @ expressions arm.Value))
                        | _ -> [])

                let rec statementExpressions statements =
                    statements
                    |> List.collect (function
                        | HirLocalDeclaration(_, _, value, _)
                        | HirAssignment(_, value, _)
                        | HirExpressionStatement(value, _)
                        | HirReturn(_, value, _)
                        | HirUse(_, _, _, value, _) -> expressions value
                        | HirFieldAssignment(target, value, _) -> expressions target @ expressions value
                        | HirIf(condition, yes, no, _) ->
                            expressions condition @ statementExpressions yes @ statementExpressions no
                        | HirWhile(condition, nested, _) -> expressions condition @ statementExpressions nested
                        | HirLoop(nested, _)
                        | HirAwaitFor(nested, _)
                        | HirBlock(nested, _) -> statementExpressions nested
                        | _ -> [])

                let allExpressions = statementExpressions body.Statements

                let addLocalFacts local values =
                    let combined =
                        values @ (Map.tryFind local localFacts |> Option.defaultValue [])
                        |> List.distinct
                        |> List.sort

                    if Map.tryFind local localFacts <> Some combined then
                        localFacts <- Map.add local combined localFacts
                        true
                    else
                        false

                let rec addPatternFacts
                    (path: string list)
                    (values: (BoundaryPlace * (BoundaryPlace * InferredBorrowOrigin)) list)
                    (pattern: HirPattern)
                    =
                    match pattern with
                    | HirBinding(local, _) ->
                        let projected = projectFacts path values
                        let mutable changed = addLocalFacts local projected

                        match projected with
                        | [ ({ Root = ResultRoot; Path = [] }, source) ] when not (Map.containsKey local origins) ->
                            origins <- Map.add local source origins
                            changed <- true
                        | _ -> ()

                        changed
                    | HirCasePattern(_, caseId, patterns) ->
                        match Map.tryFind caseId cases with
                        | Some case ->
                            List.zip case.Fields patterns
                            |> List.fold
                                (fun changed (field, pattern) ->
                                    let nestedPath =
                                        if case.Fields.Length = 1 then
                                            path @ [ case.Name ]
                                        else
                                            path @ [ case.Name; field.Name ]

                                    addPatternFacts nestedPath values pattern || changed)
                                false
                        | None -> false
                    | HirProductPattern(_, fields) ->
                        fields
                        |> List.fold
                            (fun changed (field, pattern) ->
                                match Map.tryFind field fieldNames with
                                | Some name -> addPatternFacts (path @ [ name ]) values pattern || changed
                                | None -> changed)
                            false
                    | _ -> false

                let mutable changed = true
                let mutable passes = 0
                let passLimit = aliases.Length + allExpressions.Length + 1

                while changed && passes <= passLimit do
                    passes <- passes + 1
                    changed <- false

                    for expression in allExpressions do
                        match expression.Kind with
                        | HirMatch(subject, subjectLocal, arms, _) ->
                            match facts { Root = ResultRoot; Path = [] } subject with
                            | Some values ->
                                changed <- addLocalFacts subjectLocal values || changed

                                for arm in arms do
                                    changed <- addPatternFacts [] values arm.Pattern || changed
                            | None -> ()
                        | HirIs(subject, subjectLocal, pattern, _, _) ->
                            match facts { Root = ResultRoot; Path = [] } subject with
                            | Some values ->
                                changed <- addLocalFacts subjectLocal values || changed
                                changed <- addPatternFacts [] values pattern || changed
                            | None -> ()
                        | _ -> ()

                    for local, value in aliases do
                        if not (mayCarryRelation Set.empty value.Type) then
                            match scalarOrigin value with
                            | Some sources ->
                                let combined =
                                    sources @ (Map.tryFind local scalarOrigins |> Option.defaultValue [])
                                    |> List.distinct
                                    |> List.sort

                                if Map.tryFind local scalarOrigins <> Some combined then
                                    scalarOrigins <- Map.add local combined scalarOrigins
                                    changed <- true
                            | None -> ()

                        match facts { Root = ResultRoot; Path = [] } value with
                        | Some values -> changed <- addLocalFacts local values || changed
                        | None -> ()

                        if
                            not (Map.containsKey local origins)
                            && not (Set.contains local ownedLocals)
                            && not (Set.contains local deferredLocals)
                        then
                            match origin value with
                            | Some source ->
                                origins <- Map.add local source origins
                                changed <- true
                            | None when not (mayCarryRelation Set.empty value.Type) ->
                                ownedLocals <- Set.add local ownedLocals
                                changed <- true
                            | None when independent value ->
                                ownedLocals <- Set.add local ownedLocals
                                changed <- true
                            | None when deferred value ->
                                deferredLocals <- Set.add local deferredLocals
                                changed <- true
                            | None -> ()

                if changed then
                    invalidInferredRelations <- true

                    invalidInferredRelationDetails.Add(
                        $"function#{FunctionId.value body.FunctionId}: inference did not converge"
                    )

                let rec returns statements =
                    statements
                    |> List.collect (function
                        | HirReturn(_, value, _) -> [ value ]
                        | HirIf(_, yes, no, _) -> returns yes @ returns no
                        | HirWhile(_, body, _)
                        | HirLoop(body, _)
                        | HirBlock(body, _) -> returns body
                        | _ -> [])

                let returned = returns body.Statements |> List.filter (noSuccess >> not)

                let declaredDescriptor =
                    if (RelationDescriptor.relations body.Relations).IsEmpty then
                        Map.tryFind body.FunctionId conformanceRelations
                        |> Option.defaultValue body.Relations
                    else
                        body.Relations

                let declared = RelationDescriptor.relations declaredDescriptor
                let result = { Root = ResultRoot; Path = [] }

                // A returned local that received values through a mutator, a retaining
                // call or a field assignment carries every value stored into it.
                let retained = retainedLocals directMethods body

                let rec returnedLocal (expression: HirExpression) =
                    match expression.Kind with
                    | HirLocal local when retained.Contains local -> Some local
                    | HirPass(_, _, _, _, value)
                    | HirTransfer(_, _, value) -> returnedLocal value
                    | _ -> None

                let returnedFacts (expression: HirExpression) =
                    match returnedLocal expression with
                    | Some local ->
                        retentionFlows directMethods body
                        |> List.filter (fst >> (=) local)
                        |> List.map (snd >> facts result)
                        |> List.fold (Option.map2 (@)) (Some [])
                    | None -> facts result expression

                let resolved = returned |> List.map returnedFacts

                if returned.IsEmpty then
                    body
                elif resolved |> List.forall Option.isNone then
                    body
                // A template return that depends on its type arguments leaves the template
                // without a contract; each application is read at its substitution
                // (applicationRelations). A partial template summary would drop that return.
                elif
                    templateFunctionIds.Contains body.FunctionId
                    && (resolved |> List.exists Option.isNone)
                then
                    body
                elif final && not pinned && (resolved |> List.exists Option.isNone) then
                    invalidInferredRelations <- true

                    invalidInferredRelationDetails.Add(
                        $"function#{FunctionId.value body.FunctionId}@{body.Origin.Start}: unresolved return"
                    )

                    body
                else
                    let inferredFacts =
                        resolved
                        |> List.choose id
                        |> List.collect id
                        |> List.map (fun (target, (source, mode)) ->
                            normalizePlace target, (normalizePlace source, mode))
                        |> List.distinct

                    let addressBacked target =
                        match target.Root with
                        | ResultRoot ->
                            boundaryType body.ResultType target.Path
                            |> Option.exists (fun typeId ->
                                let rec backed visiting typeId =
                                    typeId = builtins.StringView
                                    || (not (Set.contains typeId visiting)
                                        && (Map.tryFind typeId typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | HirView _
                                                | HirMutView _
                                                | HirSpan _
                                                | HirMutableSpan _ -> true
                                                | HirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                                                _)
                                                | HirOpaque _ -> true
                                                | HirOwnedArray payload -> backed (Set.add typeId visiting) payload
                                                | _ -> false)))

                                backed Set.empty typeId)
                        | _ -> false

                    // A scalar write does not count as a change (OD1: a single-Change
                    // operation may change its argument and then return a borrow of it).
                    let exclusiveAdmitted =
                        InferredBorrowOrigin.exclusiveAdmitted
                            (changes body.Statements)
                            ((body.ConcurrencyPrimitive
                              |> Option.exists Concurrency.permitsChangedExclusiveReturn)
                             || program.CanonicalDisjointFunctionId = Some body.FunctionId)

                    let inferred =
                        InferredBorrowOrigin.inferredRelations
                            exclusiveAdmitted
                            addressBacked
                            (fun target ->
                                boundaryType body.ResultType target.Path
                                |> Option.exists (mayCarryRelation Set.empty))
                            result
                            inferredFacts

                    match inferred with
                    | None ->
                        if final then
                            invalidInferredRelations <- true

                            invalidInferredRelationDetails.Add(
                                $"function#{FunctionId.value body.FunctionId}: incompatible origins"
                            )

                        body
                    | Some relations ->
                        let covers broader narrower =
                            broader.Root = narrower.Root
                            && broader.Path.Length <= narrower.Path.Length
                            && List.take broader.Path.Length narrower.Path = broader.Path

                        let covered =
                            relations
                            |> List.forall (fun relation ->
                                match relation with
                                | Owned _ -> true
                                | _ ->
                                    declared
                                    |> List.exists (function
                                        | SharedBorrow(target, declaredSources) ->
                                            match relation with
                                            | SharedBorrow(inferredTarget, inferredSources) ->
                                                covers target inferredTarget
                                                && (inferredSources
                                                    |> List.forall (fun source ->
                                                        declaredSources
                                                        |> List.exists (fun declared -> covers declared source)))
                                            | _ -> false
                                        // A declared exclusive source list is an upper bound (RE1)
                                        // and also covers an inferred shared borrow.
                                        | ExclusiveBorrow(target, declaredSources) ->
                                            match relation with
                                            | ExclusiveBorrow(inferredTarget, inferredSources)
                                            | SharedBorrow(inferredTarget, inferredSources) ->
                                                covers target inferredTarget
                                                && (inferredSources
                                                    |> List.forall (fun source ->
                                                        declaredSources
                                                        |> List.exists (fun declared -> covers declared source)))
                                            | _ -> false
                                        | BackedBy(target, declaredSources) ->
                                            match relation with
                                            | BackedBy(inferredTarget, inferredSources) ->
                                                covers target inferredTarget
                                                && (inferredSources
                                                    |> List.forall (fun source ->
                                                        declaredSources
                                                        |> List.exists (fun declared -> covers declared source)))
                                            | _ -> false
                                        | _ -> false))

                        if not pinned then
                            if not declared.IsEmpty && covered then
                                { body with
                                    Relations = declaredDescriptor }
                            else
                                RelationDescriptor.create relations
                                |> Result.toOption
                                |> Option.map (fun relations -> { body with Relations = relations })
                                |> Option.defaultValue body
                        else
                            if final && not covered then
                                invalidInferredRelations <- true

                                invalidInferredRelationDetails.Add(
                                    $"function#{FunctionId.value body.FunctionId}: declared relations do not cover inference"
                                )

                                // Locate the first return whose backing no stated source covers:
                                // the user's error is that return, not the summary.
                                let rec returnsWithRange statements =
                                    statements
                                    |> List.collect (function
                                        | HirReturn(_, value, range) -> [ value, range ]
                                        | HirIf(_, yes, no, _) -> returnsWithRange yes @ returnsWithRange no
                                        | HirWhile(_, body, _)
                                        | HirLoop(body, _)
                                        | HirBlock(body, _) -> returnsWithRange body
                                        | _ -> [])

                                let statedSource target source =
                                    declared
                                    |> List.exists (function
                                        | SharedBorrow(borrowed, sources)
                                        | ExclusiveBorrow(borrowed, sources)
                                        | BackedBy(borrowed, sources) ->
                                            covers borrowed target
                                            && sources |> List.exists (fun stated -> covers stated source)
                                        | _ -> false)

                                returnsWithRange body.Statements
                                |> List.filter (fst >> noSuccess >> not)
                                |> List.tryFind (fun (value, _) ->
                                    facts result value
                                    |> Option.exists (
                                        List.exists (fun (target, (source, _)) ->
                                            not (statedSource (normalizePlace target) (normalizePlace source)))
                                    ))
                                |> Option.iter (snd >> pinnedRelationMismatches.Add)

                            body

        // A body's published relations: its result relations and, unless its relations
        // are stated (pinned: MIR then verifies each store against them), its inferred
        // retention, replacing the previous pass's.
        let inferRelations final pinned directMethods (body: HirBody) =
            let inferred = inferResultRelations final pinned directMethods body

            if pinned then
                inferred
            else
                let kept =
                    RelationDescriptor.relations inferred.Relations
                    |> List.filter (RelationDescriptor.isRetention >> not)

                match RelationDescriptor.create (kept @ inferRetentions directMethods body) with
                | Ok relations -> { inferred with Relations = relations }
                | Error errors ->
                    if final then
                        invalidInferredRelations <- true

                        invalidInferredRelationDetails.Add(
                            $"function#{FunctionId.value body.FunctionId}: invalid retention {errors}"
                        )

                    inferred

        let inferProgram final current =
            let directMethods = callableRelations current

            let verificationMethods =
                current.ImportedFunctions
                |> List.fold
                    (fun methods function' ->
                        Map.add
                            function'.FunctionId
                            (BoundarySignature.create function'.HasReceiver None function'.ParameterModes,
                             function'.Relations)
                            methods)
                    directMethods

            { current with
                Bodies =
                    current.Bodies
                    |> List.map (fun body ->
                        inferRelations final (Set.contains body.FunctionId pinnedFunctions) verificationMethods body)
                FunctionTemplates =
                    current.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Body =
                                inferRelations
                                    final
                                    (Set.contains template.Body.FunctionId pinnedFunctions)
                                    verificationMethods
                                    template.Body }) }

        let mutable program = program
        let mutable relationsChanged = true
        let callableCount = program.Bodies.Length + program.FunctionTemplates.Length

        let sourceCount =
            (program.Bodies |> List.sumBy (fun body -> body.Parameters.Length + 1))
            + (program.FunctionTemplates
               |> List.sumBy (fun template -> template.Body.Parameters.Length + 1))

        let relationPassLimit = max 1 (callableCount * sourceCount + 1)
        let mutable relationPasses = 0

        while relationsChanged && relationPasses <= relationPassLimit do
            relationPasses <- relationPasses + 1
            let inferred = inferProgram false program
            relationsChanged <- inferred <> program
            program <- inferred

        if relationsChanged then
            invalidInferredRelations <- true
            invalidInferredRelationDetails.Add("program relation inference did not converge")

        program <- inferProgram true program

        for body in program.Bodies @ (program.FunctionTemplates |> List.map _.Body) do
            if RelationDescriptor.hasOverlappingExclusiveWithoutDisjoint body.Relations then
                invalidInferredRelations <- true

                invalidInferredRelationDetails.Add(
                    $"function#{FunctionId.value body.FunctionId}: overlapping exclusive results lack Disjoint"
                )

        let functionsById =
            program.Bodies @ (program.FunctionTemplates |> List.map _.Body)
            |> List.map (fun body -> body.FunctionId, body)
            |> Map.ofList
            |> fun bodies ->
                program.FunctionApplications
                |> List.fold
                    (fun state application ->
                        match Map.tryFind application.TemplateFunctionId bodies with
                        | Some body -> Map.add application.FunctionId body state
                        | None -> state)
                    bodies

        let interfacesById =
            program.Interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList

        let normalizeAssociatedRelations (conformance: HirConformance) =
            let rec returnedExpressions (statements: HirStatement list) =
                statements
                |> List.collect (function
                    | HirReturn(_, value, _) -> [ value ]
                    | HirIf(_, yes, no, _) -> returnedExpressions yes @ returnedExpressions no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> returnedExpressions body
                    | _ -> [])

            let rec declarations (statements: HirStatement list) =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(local, false, value, _) -> [ local, value ]
                    | HirIf(_, yes, no, _) -> declarations yes @ declarations no
                    | HirWhile(_, body, _)
                    | HirLoop(body, _)
                    | HirBlock(body, _) -> declarations body
                    | _ -> [])

            let authenticDescriptor (body: HirBody) expression =
                let parameters =
                    body.Parameters
                    |> List.indexed
                    |> List.map (fun (index, parameter) ->
                        parameter.LocalId,
                        { Root = BoundarySignature.indexRoot body.HasReceiver index
                          Path = [] })
                    |> Map.ofList

                let aliases = declarations body.Statements |> Map.ofList

                let rec origin visiting (value: HirExpression) =
                    match value.Kind with
                    | HirLocal local when not (Set.contains local visiting) ->
                        Map.tryFind local parameters
                        |> Option.orElseWith (fun () ->
                            Map.tryFind local aliases |> Option.bind (origin (Set.add local visiting)))
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> origin visiting nested
                    | HirField(receiver, field) ->
                        origin visiting receiver
                        |> Option.bind (fun place ->
                            Map.tryFind field fieldNames
                            |> Option.map (fun name ->
                                { place with
                                    Path = place.Path @ [ name ] }))
                    | _ -> None

                let call signature relations arguments =
                    let hasReceiver = fst signature

                    let place value =
                        match value.Root with
                        | ResultRoot -> Some value
                        | ReceiverRoot when hasReceiver ->
                            arguments
                            |> List.tryHead
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ value.Path })
                        | ParameterRoot _ ->
                            BoundarySignature.item hasReceiver value arguments
                            |> Option.bind (origin Set.empty)
                            |> Option.map (fun source ->
                                { source with
                                    Path = source.Path @ value.Path })
                        | _ -> None

                    let event =
                        function
                        | NextChange value -> place value |> Option.map NextChange
                        | Reset value -> place value |> Option.map Reset
                        | Rewind value -> place value |> Option.map Rewind
                        | Release value -> place value |> Option.map Release

                    let places values =
                        values
                        |> List.fold
                            (fun state value -> Option.map2 (fun mapped value -> value :: mapped) state (place value))
                            (Some [])
                        |> Option.map List.rev

                    RelationDescriptor.relations relations
                    |> List.fold
                        (fun state relation ->
                            state
                            |> Option.bind (fun mapped ->
                                let add value =
                                    value |> Option.map (fun value -> value :: mapped)

                                match relation with
                                | Owned value -> place value |> Option.map Owned |> add
                                | SharedBorrow(value, sources) ->
                                    Option.map2
                                        (fun value sources -> SharedBorrow(value, sources))
                                        (place value)
                                        (places sources)
                                    |> add
                                | ExclusiveBorrow(value, sources) ->
                                    Option.map2
                                        (fun value sources -> ExclusiveBorrow(value, sources))
                                        (place value)
                                        (places sources)
                                    |> add
                                | BackedBy(value, sources) ->
                                    Option.map2
                                        (fun value sources -> BackedBy(value, sources))
                                        (place value)
                                        (places sources)
                                    |> add
                                | InvalidatedBy(value, invalidator) ->
                                    Option.map2
                                        (fun value invalidator -> InvalidatedBy(value, invalidator))
                                        (place value)
                                        (event invalidator)
                                    |> add
                                | RetainedUntil(value, invalidator) ->
                                    Option.map2
                                        (fun value invalidator -> RetainedUntil(value, invalidator))
                                        (place value)
                                        (event invalidator)
                                    |> add
                                | GenerationBound(value, source) ->
                                    Option.map2
                                        (fun value source -> GenerationBound(value, source))
                                        (place value)
                                        (place source)
                                    |> add
                                | Disjoint(left, right) ->
                                    Option.map2 (fun left right -> Disjoint(left, right)) (place left) (place right)
                                    |> add
                                | NoSuspendWhileLive value -> place value |> Option.map NoSuspendWhileLive |> add
                                | CrossingRequirement(value, fact) ->
                                    place value |> Option.map (fun value -> CrossingRequirement(value, fact)) |> add))
                        (Some [])
                    |> Option.bind (List.rev >> RelationDescriptor.create >> Result.toOption)

                let rec descriptor visiting (value: HirExpression) =
                    match value.Kind with
                    | HirLocal local when not (Set.contains local visiting) ->
                        Map.tryFind local aliases |> Option.bind (descriptor (Set.add local visiting))
                    | HirPass(_, _, _, _, nested)
                    | HirTransfer(_, _, nested) -> descriptor visiting nested
                    | HirCall(target, _, _, arguments) ->
                        Map.tryFind target functionsById
                        |> Option.bind (fun callee ->
                            call (callee.HasReceiver, callee.ResultType) callee.Relations arguments)
                    | HirInterfaceCall(subject, interfaceId, target, _, _, arguments, _) ->
                        Map.tryFind interfaceId interfacesById
                        |> Option.bind (fun interface' ->
                            interface'.Methods
                            |> List.tryFind (fun method' -> method'.FunctionId = target)
                            |> Option.bind (fun method' ->
                                program.Conformances
                                |> List.tryFind (fun candidate ->
                                    candidate.TargetTypeId = subject && candidate.InterfaceId = interfaceId)
                                |> Option.bind (fun candidate ->
                                    RelationDescriptor.instantiateAssociated
                                        candidate.AssociatedRelations
                                        method'.RelationApplications
                                        method'.Relations
                                    |> Result.toOption
                                    |> Option.bind (fun relations ->
                                        call (method'.HasReceiver, method'.ResultType) relations arguments))))
                    | HirCallableCall(callable, _, _, arguments) ->
                        Map.tryFind callable.Type typeDefinitions
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | HirCallable contract ->
                                callableCallRelations contract
                                |> Option.bind (fun relations -> call (false, contract.ResultType) relations arguments)
                            | _ -> None)
                    | _ -> None

                descriptor Set.empty expression

            let authenticallyForwards (body: HirBody) =
                match returnedExpressions body.Statements with
                | [] -> false
                | returned ->
                    returned
                    |> List.map (authenticDescriptor body >> Option.map RelationDescriptor.relations)
                    |> List.fold (Option.map2 (@)) (Some [])
                    |> Option.bind (RelationDescriptor.create >> Result.toOption)
                    |> Option.exists ((=) body.Relations)

            let matches selected =
                conformance.MethodBindings
                |> List.forall (fun { Slot = slot; Target = target } ->
                    match Map.tryFind conformance.InterfaceId interfacesById, Map.tryFind target functionsById with
                    | Some interface', Some targetBody ->
                        interface'.Methods
                        |> List.tryFind (fun method' -> method'.FunctionId = slot)
                        |> Option.bind (fun method' ->
                            RelationDescriptor.instantiateAssociated
                                selected
                                method'.RelationApplications
                                method'.Relations
                            |> Result.toOption
                            |> Option.bind (fun expected ->
                                if method'.HasReceiver && not targetBody.HasReceiver then
                                    RelationDescriptor.receiverAsFirstParameter expected |> Result.toOption
                                else
                                    Some expected)
                            |> Option.map (fun expected -> RelationDescriptor.refines expected targetBody.Relations))
                        |> Option.defaultValue false
                    | _ -> false)

            let selected = conformance.AssociatedRelations |> Map.ofList

            let derive name =
                conformance.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    match Map.tryFind conformance.InterfaceId interfacesById, Map.tryFind target functionsById with
                    | Some interface', Some targetBody when
                        targetBody.Relations = RelationDescriptor.independent
                        || authenticallyForwards targetBody
                        ->
                        interface'.Methods
                        |> List.tryFind (fun method' -> method'.FunctionId = slot)
                        |> Option.bind (fun method' ->
                            match method'.RelationApplications |> List.filter (fun value -> value.Name = name) with
                            | [ application ] when
                                method'.RelationApplications
                                |> List.forall (fun candidate ->
                                    candidate.Name = name
                                    || Map.tryFind candidate.Name selected
                                       |> Option.exists (function
                                           | ExactRelation _ -> true
                                           | ForwardedRelation -> false))
                                ->
                                let knownApplications =
                                    method'.RelationApplications |> List.filter (fun value -> value.Name <> name)

                                RelationDescriptor.instantiateAssociated
                                    conformance.AssociatedRelations
                                    knownApplications
                                    method'.Relations
                                |> Result.bind (fun known ->
                                    (if method'.HasReceiver && not targetBody.HasReceiver then
                                         RelationDescriptor.firstParameterAsReceiver targetBody.Relations
                                     else
                                         Ok targetBody.Relations)
                                    |> Result.bind (fun actual ->
                                        RelationDescriptor.relations actual
                                        |> List.except (RelationDescriptor.relations known)
                                        |> RelationDescriptor.create))
                                |> Result.bind (RelationDescriptor.unapply application.Target application.Source)
                                |> Result.toOption
                            | _ -> None)
                    | _ -> None)
                |> List.distinct
                |> function
                    | [ descriptor ] -> Some descriptor
                    | _ -> None

            let normalized =
                conformance.AssociatedRelations
                |> List.map (fun (name, value) ->
                    match value with
                    | ExactRelation _ -> name, value
                    | ForwardedRelation ->
                        derive name
                        |> Option.orElseWith (fun () ->
                            [ RelationDescriptor.independent
                              RelationDescriptor.stableShared
                              RelationDescriptor.sharedLend
                              RelationDescriptor.exclusiveLend ]
                            |> List.filter (fun descriptor ->
                                selected |> Map.add name (ExactRelation descriptor) |> Map.toList |> matches)
                            |> List.distinct
                            |> function
                                | [ descriptor ] -> Some descriptor
                                | _ -> None)
                        |> Option.map (fun descriptor -> name, ExactRelation descriptor)
                        |> Option.defaultValue (name, value))

            if normalized |> List.exists (snd >> (=) ForwardedRelation) then
                conformance.AssociatedRelations
            elif matches normalized then
                normalized
            else
                conformance.AssociatedRelations

        program <-
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        Map.tryFind definition.TypeId typeDefinitions |> Option.defaultValue definition)
                TypeTemplates =
                    program.TypeTemplates
                    |> List.map (fun template ->
                        match template.Definition.Kind with
                        | HirCallable contract when contract.Invocation = Take ->
                            { template with
                                Definition =
                                    { template.Definition with
                                        MoveOnlyRoot = true } }
                        | _ -> template)
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedRelations = normalizeAssociatedRelations conformance }) }

        // Every application carries its one contract to lowering and MIR.
        let applicationTemplates = templatesOf program

        program <-
            { program with
                FunctionApplications =
                    program.FunctionApplications
                    |> List.map (fun application ->
                        match Map.tryFind application.TemplateFunctionId applicationTemplates with
                        | Some template ->
                            { application with
                                Relations = applicationRelations template application }
                        | None -> application) }

        { InvalidInferredRelations = invalidInferredRelations
          InvalidInferredRelationDetails = invalidInferredRelationDetails
          PinnedRelationMismatches = pinnedRelationMismatches
          InterfaceMethods = interfaceMethods
          FunctionApplicationsById =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList
          Program = program
          InterfacesById = interfacesById }
