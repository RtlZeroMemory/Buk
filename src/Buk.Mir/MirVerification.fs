// What this file is:
// MirVerification owns raw MIR verification sequencing.
// What it does:
// Checks candidate phase, contracts, ownership and control flow before admission.
// Why and how:
// The coordinator prepares effective generic bodies and shared facts, then runs contract, cleanup and function checks in diagnostic order. It returns raw checked data or a MirRejection; admission owns accepted wrappers.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


module internal MirVerification =
    open MirFacts
    open MirMaterialization
    open MirRelationInference
    open MirBorrow
    open MirValueVerification

    /// The locals the planned defer executions and storage reclaims of a body before
    /// specialization read (PLANS' MirReclaimPlan.plannedUses, R23), for await planning: a pure
    /// function of the body and its effective type definitions (`definitions`: its own, and at
    /// SemanticGeneric its materialized applications'), so lowering's planner and the frame
    /// check agree. Projection stores are classified over the body's own functions and
    /// templates.
    let internal semanticPlannedUses
        checkWork
        builtins
        (definitions: Map<TypeId, MirTypeDefinition>)
        (body: UncheckedMir)
        =
        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let copyBound = MirFacts.copyBoundTypes body
        let copy = MirFacts.copyQueries builtins definitions fixedArrays copyBound

        let retirement: MirRetirementFacts =
            { Builtins = builtins
              Definitions = definitions
              FixedArrays = fixedArrays
              ExactCleanupOwners =
                MirCleanupVerification.exactCleanupOwners
                    body
                    (body.Functions @ (body.FunctionTemplates |> List.map _.Function))
              CopyBound = copyBound }

        let facts =
            MirReclaimPlan.plannedEventFacts checkWork builtins definitions fixedArrays copy.Bound (fun _ -> Set.empty)

        fun (function': MirFunction) ->
            let stores =
                MirCleanupVerification.aggregateProjectionStoreLocations body.Phase retirement function'

            MirReclaimPlan.plannedUses
                { facts with
                    MovingStores = fun _ -> stores }
                function'

    // `scope` narrows the per-function checks (flow, cleanup, borrow) to the named functions;
    // every body-wide check still reads the whole body. Instantiation reports the functions
    // whose Instantiated form can differ from SemanticGeneric (MirTransforms.instantiateWithWork).
    let internal verifyScopedWithStructures
        (scope: Set<FunctionId> option)
        (structureFor: MirFunction -> MirFunctionStructure)
        (sourceMetadataFor: UncheckedMir -> MirContracts.SourceMetadata)
        // The request's query families: a SemanticGeneric function's verification is its
        // Verified(function) product (PERF-IDENTITY-001 T4.8); None verifies every function fresh.
        (families: MirVerifiedFamily option)
        // The request's work transport when `checkWork` is its mir-work charge
        // (PERF-PARALLEL-001 T5.3): the per-function loop may dispatch speculative
        // verification tasks at its job width. Verify-work routes pass None and stay serial.
        (dispatchWork: MirWork option)
        (checkWork: unit -> unit)
        // Runs one function's verification as that function's work segment (PERF-IDENTITY-001
        // T4.5, ruling R53); it never changes which functions are verified or their order.
        (functionSegment: MirFunction -> (unit -> Result<unit, MirRejection>) -> Result<unit, MirRejection>)
        (expectedPhase: MirPhase)
        (builtins: BuiltinTypes)
        (concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>)
        (concurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (importedOpaqueBodyIds: Set<FunctionId>)
        (opaqueAccessRows: Map<FunctionId, MirOpaqueAccess>)
        (importedFunctionIds: Set<FunctionId>)
        (fieldProjectionFunctionIds: Map<FunctionId, Set<TypeId * FieldId>>)
        (opaqueOwnerRows: Map<FunctionId, TypeId>)
        (opaqueOwnedTypes: Set<TypeId>)
        (sealedTypes: Set<TypeId>)
        (sealedOwnedTypes: Set<TypeId>)
        (contractStates: Map<FunctionId, MirContractStates>)
        (body: UncheckedMir)
        =
        let constantFailures = ResizeArray<Diagnostic>()

        let constantParameters =
            [ yield! body.TypeTemplates |> List.collect _.Parameters
              yield! body.FunctionTemplates |> List.collect _.Parameters
              yield! body.Conformances |> List.collect _.Parameters
              yield! body.Interfaces |> List.collect _.Parameters
              yield!
                  body.Interfaces
                  |> List.collect (fun value -> value.Methods |> List.collect _.Parameters) ]
            |> List.map (fun parameter -> parameter.TypeId, parameter.Kind)
            |> Map.ofList

        let validSelection (selection: AssociatedConstantSelection) valueType =
            body.Interfaces
            |> List.tryFind (fun interface' -> interface'.InterfaceId = selection.Interface)
            |> Option.exists (fun interface' ->
                interface'.Parameters.Length = selection.Arguments.Length
                && (interface'.AssociatedConsts
                    |> List.exists (fun (name, expected, _) -> name = selection.Name && expected = valueType)))

        match
            Meta.validateConstantInventoryWithSelections
                validSelection
                (Meta.constantBudget ())
                builtins
                constantParameters
                body.ConstantArguments
        with
        | Ok() -> ()
        | Error problem -> constantFailures.Add problem

        let constants =
            body.ConstantArguments
            |> List.map (fun argument -> argument.TypeId, argument.Term)
            |> Map.ofList

        for array in body.FixedArrays do
            match array.Length with
            | KnownExtent _ -> ()
            | DependentExtent identity ->
                let valid =
                    match Map.tryFind identity constants with
                    | Some term -> term.ValueType = builtins.USize
                    | None -> Map.tryFind identity constantParameters = Some(ConstKind builtins.USize)

                if not valid then
                    constantFailures.Add
                        { Id = "MIR015"
                          Category = Semantic
                          Stage = "MIR"
                          FileId = None
                          Range = None
                          Message = "dependent extent is not a declared usize constant identity"
                          Related = []
                          Fixes = []
                          Notes = [] }

        let unresolvedSnapshotTypes =
            Set.ofList
                [ yield!
                      body.FunctionTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      body.TypeTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      body.TypeApplications
                      |> List.filter (fun application -> not application.Concrete)
                      |> List.map _.TypeId ]

        let genericParameterTypes = MirFacts.genericParameterTypes body

        // A type whose write authority only substitution decides: a type parameter, or an
        // application of an associated type or a constructor parameter (`T.Item`). A
        // generic body's access summary reads it as a write token (AccessSummary.instantiate).
        let undeterminedTypes =
            let templates =
                genericParameterTypes
                |> Set.union (body.Interfaces |> List.collect _.AssociatedTypes |> List.map fst |> Set.ofList)

            body.TypeApplications
            |> List.filter (fun application -> templates.Contains application.TemplateTypeId)
            |> List.map _.TypeId
            |> Set.ofList
            |> Set.union genericParameterTypes

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        // Type parameters a `requires T: Copy` bound proves Copy (decision GC4).
        let copyBoundTypes = MirFacts.copyBoundTypes body

        // A malformed value is rejected before any pass reads one (ruling BP-R93).
        let malformed =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            |> List.exists MirValueVerification.malformedFunction

        // A builtin type identity is minted only by the builtins, never by a body: not by a type
        // definition, a type template, a type application (whose materialized definition takes the
        // application's TypeId), a type constructor or a fixed array (the MIR mirror of HIR011;
        // BORROW-QUALIFY-001 BP-R130, review F1).
        let builtinDefinition =
            let builtinIds =
                BuiltinTypeIdentity.all
                |> List.map (fun (identity, _) -> BuiltinTypes.id builtins identity, identity)
                |> Map.ofList

            [ yield!
                  body.Types
                  |> List.map (fun definition -> $"type definition {definition.Name}", definition.TypeId)
              yield!
                  body.TypeTemplates
                  |> List.map (fun template -> $"type template {template.Definition.Name}", template.Definition.TypeId)
              yield!
                  body.TypeApplications
                  |> List.map (fun application -> "type application", application.TypeId)
              yield!
                  body.TypeConstructors
                  |> List.map (fun constructor -> "type constructor", constructor.TypeId)
              yield! body.FixedArrays |> List.map (fun array -> "fixed array", array.TypeId) ]
            |> List.tryPick (fun (minted, typeId) ->
                Map.tryFind typeId builtinIds
                |> Option.map (fun identity -> minted, typeId, identity))

        let invalidSnapshots =
            not malformed && MirContracts.invalidSnapshots expectedPhase body

        if malformed then
            Error [ InvariantViolation MirValueVerification.malformedValueMessage ]
        elif invalidSnapshots then
            Error [ InvariantViolation "MIR015 invalid deferred Copy snapshot" ]
        elif body.Phase <> expectedPhase then
            Error [ InvariantViolation $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}" ]
        elif body.ModuleName = "" then
            Error [ InvariantViolation "MIR008 module has no name" ]
        elif builtinDefinition.IsSome then
            let minted, typeId, identity = builtinDefinition.Value

            Error
                [ InvariantViolation
                      $"MIR019 {minted} (type#{TypeId.value typeId}) carries the builtin type identity {BuiltinTypeIdentity.name identity}" ]
        else
            let materialized =
                if expectedPhase = SemanticGeneric then
                    Some(materializedApplicationsWithWork checkWork builtins constantFailures false body)
                else
                    None

            let materializedTypes, materializedApplications =
                match materialized with
                | Some materialized -> materialized.Types, materialized.Applications
                | None -> [], []

            let effectiveTypes = body.Types @ materializedTypes

            let effectiveTypeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let generatedBodies = HashSet<FunctionId * BodyId>()

            // A body's targets are a pure function of that body; verification asks for
            // the same caller repeatedly (once per generated application's evidence).
            let functionTargets =
                let targetsOf = reachabilityTargets checkWork effectiveTypeDefinitions body

                let known = Dictionary<MirFunction, FunctionId list>(HashIdentity.Reference)

                fun (function': MirFunction) ->
                    match known.TryGetValue function' with
                    | true, targets -> targets
                    | false, _ ->
                        let targets = targetsOf function'
                        known[function'] <- targets
                        targets

            let mutable generatedTypeApplications = []

            let effectiveFunctions =
                if expectedPhase = SemanticGeneric then
                    // Constant typing can leave an application whose call was
                    // short-circuited away. Retain its metadata, but materialize and
                    // verify a symbolic body only when an executable/metadata edge
                    // needs it.
                    let targets = functionTargets
                    let roots = lazy (reachabilityRoots targets body)

                    let applications, internedApplications, _, _ =
                        materializeFunctionsWithWork
                            checkWork
                            None
                            builtins
                            constantFailures
                            false
                            (ReachableApplications(roots, targets))
                            materialized
                            body

                    generatedTypeApplications <- internedApplications

                    for application in applications do
                        generatedBodies.Add(application.FunctionId, application.BodyId) |> ignore

                    // A materialized application's await points are planned from its own
                    // body, over the type facts its frame check reads (T3.4, R63).
                    let awaitTypes =
                        lazy (MirMaterialization.semanticClosureTypes body materialized.Value)

                    let awaitUses =
                        lazy (semanticPlannedUses checkWork builtins effectiveTypeDefinitions body)

                    let applications =
                        applications
                        |> List.map (fun application ->
                            { application with
                                AwaitPlan = MirAsync.semanticPlan awaitTypes awaitUses application })

                    body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications
                else
                    body.Functions

            let exactCleanupOwners =
                MirCleanupVerification.exactCleanupOwners body effectiveFunctions

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let copyQueries =
                MirFacts.copyQueries builtins effectiveTypeDefinitions fixedArrays copyBoundTypes

            let retirementFacts: MirRetirementFacts =
                { Builtins = builtins
                  Definitions = effectiveTypeDefinitions
                  FixedArrays = fixedArrays
                  ExactCleanupOwners = exactCleanupOwners
                  CopyBound = copyBoundTypes }

            let invalidTransferPlacement =
                MirCleanupVerification.invalidTransferPlacement
                    expectedPhase
                    builtins
                    effectiveTypes
                    effectiveTypeDefinitions
                    effectiveFunctions
                    genericParameterTypes
                    retirementFacts
                    copyQueries.Bound

            let invalidGenericMetadata =
                MirContracts.invalidGenericMetadata
                    checkWork
                    expectedPhase
                    builtins
                    body
                    genericParameterTypes
                    typeDefinitions

            let typeApplications =
                (body.TypeApplications @ materializedApplications @ generatedTypeApplications)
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

            let crossingState =
                MirFacts.createCrossingFacts builtins effectiveTypeDefinitions fixedArrays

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

            let substitutionCatalog =
                createSubstitutionCatalog
                    body
                    builtins
                    body.ConstantArguments
                    constantFailures
                    typeApplications
                    typeApplicationsByKey
                    constructors
                    fixedArrays
                    fixedArraysByKey
                    callables
                    callablesByKey
                    tuples
                    tuplesByKey
                    body.Interfaces
                    body.Conformances
                    effectiveTypeDefinitions

            // A symbolic copy owns only the free parameters of its exact template
            // substitution. The witness set contains materializer outputs, not raw bodies.
            let evidence (function': MirFunction) =
                let constraints bindings (template: MirFunctionTemplate) =
                    template.Constraints
                    |> List.map (fun item ->
                        ({ Subject = substituteWithCatalog checkWork substitutionCatalog bindings item.Subject
                           InterfaceId = item.InterfaceId
                           Arguments =
                             item.Arguments
                             |> List.map (substituteWithCatalog checkWork substitutionCatalog bindings) }
                        : MirConstraint))

                if expectedPhase <> SemanticGeneric then
                    [], []
                else
                    match
                        body.FunctionTemplates
                        |> List.tryFind (fun template ->
                            template.Function.FunctionId = function'.FunctionId
                            && template.Function.BodyId = function'.BodyId)
                    with
                    | Some template -> template.Parameters, constraints Map.empty template
                    | None when generatedBodies.Contains(function'.FunctionId, function'.BodyId) ->
                        match
                            body.FunctionApplications
                            |> List.tryFind (fun item ->
                                item.FunctionId = function'.FunctionId
                                && item.BodyId = function'.BodyId
                                && not item.Concrete)
                        with
                        | None -> [], []
                        | Some application ->
                            match
                                body.FunctionTemplates
                                |> List.tryFind (fun template ->
                                    template.Function.FunctionId = application.TemplateFunctionId
                                    && template.Parameters.Length = application.Arguments.Length)
                            with
                            | None -> [], []
                            | Some template ->
                                let bindings =
                                    List.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                                    |> Map.ofList
                                // An argument selection brings only its exact predicate,
                                // proven at every source call site owning this application.
                                let selections = ResizeArray<AssociatedConstantSelection * TypeId>()

                                let references caller =
                                    functionTargets caller |> List.contains application.FunctionId

                                let callers =
                                    body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                                    |> List.filter references

                                let found = Dictionary<TypeId, SemanticGenericKind>()
                                let seen = HashSet<TypeId>()

                                let rec visit id =
                                    checkWork ()

                                    if seen.Add id then
                                        match Map.tryFind id constantParameters with
                                        | Some kind -> found[id] <- kind
                                        | None ->
                                            match
                                                body.ConstantArguments |> List.tryFind (fun row -> row.TypeId = id)
                                            with
                                            | Some row -> visitTerm row.Term
                                            | None ->
                                                match Map.tryFind id typeApplications with
                                                | Some item -> item.Arguments |> List.iter visit
                                                | None -> ()

                                and visitTerm (term: ScalarConstantTerm) =
                                    checkWork ()

                                    match term.Expression with
                                    | ScalarValue _ -> ()
                                    | ScalarParameter id ->
                                        if Map.tryFind id constantParameters = Some(ConstKind term.ValueType) then
                                            found[id] <- ConstKind term.ValueType
                                    | ScalarAssociatedConstant selection ->
                                        selections.Add(selection, term.ValueType)
                                        visit selection.Subject
                                        selection.Arguments |> List.iter visit
                                    | ScalarUnary(_, operand) -> visitTerm operand
                                    | ScalarBinary(left, _, right) ->
                                        visitTerm left
                                        visitTerm right

                                for parameter, argument in List.zip template.Parameters application.Arguments do
                                    match parameter.Kind with
                                    | ConstKind valueType ->
                                        match
                                            normalizeConstant
                                                substitutionCatalog
                                                bindings
                                                { ValueType = valueType
                                                  Expression = ScalarParameter parameter.TypeId }
                                        with
                                        | Ok term -> visitTerm term
                                        | Error problem -> constantFailures.Add problem
                                    | _ -> visit argument

                                let parameters =
                                    found
                                    |> Seq.filter (fun item ->
                                        let owned =
                                            (callers.IsEmpty
                                             && (match item.Value with
                                                 | ConstKind _ -> false
                                                 | _ -> true))
                                            || (not callers.IsEmpty
                                                && (callers
                                                    |> List.forall (fun caller ->
                                                        body.FunctionTemplates
                                                        |> List.exists (fun owner ->
                                                            owner.Function.FunctionId = caller.FunctionId
                                                            && owner.Function.BodyId = caller.BodyId
                                                            && (owner.Parameters
                                                                |> List.exists (fun parameter ->
                                                                    parameter.TypeId = item.Key
                                                                    && parameter.Kind = item.Value))))))

                                        if not owned then
                                            constantFailures.Add
                                                { Id = "MIR006"
                                                  Category = Semantic
                                                  Stage = "MIR"
                                                  Message = "symbolic instance parameter is not owned by every caller"
                                                  FileId = None
                                                  Range = None
                                                  Related = []
                                                  Fixes = []
                                                  Notes = [] }

                                        owned)
                                    |> Seq.map (fun item ->
                                        ({ TypeId = item.Key; Kind = item.Value }: MirGenericParameter))
                                    |> Seq.toList

                                let argumentConstraints =
                                    selections
                                    |> Seq.distinct
                                    |> Seq.choose (fun (selection, valueType) ->
                                        let proved =
                                            not callers.IsEmpty
                                            && (callers
                                                |> List.forall (fun caller ->
                                                    match
                                                        body.FunctionTemplates
                                                        |> List.tryFind (fun owner ->
                                                            owner.Function.FunctionId = caller.FunctionId
                                                            && owner.Function.BodyId = caller.BodyId)
                                                    with
                                                    | None -> false
                                                    | Some owner ->
                                                        validConstantSelection
                                                            substitutionCatalog
                                                            owner.Parameters
                                                            (constraints Map.empty owner)
                                                            selection
                                                            valueType))

                                        if proved then
                                            Some(
                                                { Subject = selection.Subject
                                                  InterfaceId = selection.Interface
                                                  Arguments = selection.Arguments }
                                                : MirConstraint
                                            )
                                        else
                                            None)
                                    |> Seq.toList

                                let required = constraints bindings template

                                let semanticConstraints values =
                                    values
                                    |> List.map (fun (value: MirConstraint) ->
                                        ({ Subject = value.Subject
                                           InterfaceId = value.InterfaceId
                                           Arguments = value.Arguments }
                                        : SemanticConstraint))

                                let proves available =
                                    let proof =
                                        TypeNormalization.provesPrerequisitesWithBudget
                                            substitutionCatalog.Normalization
                                            substitutionCatalog.Context
                                            substitutionCatalog.ConstantBudget
                                            (semanticConstraints available)
                                            Map.empty
                                            (semanticConstraints required)

                                    proof.Value
                                    && proof.Failures.IsEmpty
                                    && proof.Context = substitutionCatalog.Context

                                let proven =
                                    if callers.IsEmpty then
                                        proves []
                                    else
                                        callers
                                        |> List.forall (fun caller ->
                                            body.FunctionTemplates
                                            |> List.tryFind (fun owner ->
                                                owner.Function.FunctionId = caller.FunctionId
                                                && owner.Function.BodyId = caller.BodyId)
                                            |> Option.map (fun owner -> constraints Map.empty owner)
                                            |> Option.defaultValue []
                                            |> proves)

                                if not proven && not callers.IsEmpty then
                                    constantFailures.Add
                                        { Id = "MIR006"
                                          Category = Semantic
                                          Stage = "MIR"
                                          Message = "symbolic instance prerequisites are not proven by every caller"
                                          FileId = None
                                          Range = None
                                          Related = []
                                          Fixes = []
                                          Notes = [] }

                                parameters, ((if proven then required else []) @ argumentConstraints)
                    | None -> [], []

            let evidenceByBody =
                effectiveFunctions
                |> List.map (fun function' -> (function'.FunctionId, function'.BodyId), evidence function')
                |> Map.ofList

            let constantParametersByBody =
                evidenceByBody
                |> Map.map (fun _ (parameters, _) ->
                    parameters
                    |> List.choose (fun parameter ->
                        match parameter.Kind with
                        | ConstKind valueType -> Some(parameter.TypeId, valueType)
                        | _ -> None)
                    |> Map.ofList)

            // Signature-only recipes need the same owning evidence as executable reads.
            let validSignatureConstants (state: MirSubstitutionCatalog) parameters available (roots: TypeId list) =
                let pending = Stack<TypeId>(roots)
                let seen = HashSet<TypeId>()
                let mutable valid = true

                while valid && pending.Count > 0 do
                    if not (Meta.trySpendConstantWork state.ConstantBudget 1) then
                        valid <- false
                    else
                        let identity = pending.Pop()

                        if seen.Add identity then
                            match SemanticTypeCatalog.tryParameter state.SemanticCatalog identity with
                            | Some { Kind = ConstKind valueType } ->
                                valid <-
                                    parameters
                                    |> List.exists (fun (item: MirGenericParameter) ->
                                        item.TypeId = identity && item.Kind = ConstKind valueType)
                            | _ -> ()

                            match SemanticTypeCatalog.tryConstantArgument state.SemanticCatalog identity with
                            | Some argument ->
                                let terms = Stack<ScalarConstantTerm>()
                                terms.Push argument.Term

                                while valid && terms.Count > 0 do
                                    if not (Meta.trySpendConstantWork state.ConstantBudget 1) then
                                        valid <- false
                                    else
                                        let term = terms.Pop()

                                        match term.Expression with
                                        | ScalarValue _ -> ()
                                        | ScalarParameter parameter ->
                                            valid <-
                                                parameters
                                                |> List.exists (fun (item: MirGenericParameter) ->
                                                    item.TypeId = parameter && item.Kind = ConstKind term.ValueType)
                                        | ScalarAssociatedConstant selection ->
                                            valid <-
                                                validConstantSelection
                                                    state
                                                    parameters
                                                    available
                                                    selection
                                                    term.ValueType

                                            (selection.Subject :: selection.Arguments) |> List.iter pending.Push
                                        | ScalarUnary(_, value) -> terms.Push value
                                        | ScalarBinary(left, _, right) ->
                                            terms.Push left
                                            terms.Push right
                            | None ->
                                match SemanticTypeCatalog.tryApplicationById state.SemanticCatalog identity with
                                | Some application -> application.Arguments |> List.iter pending.Push
                                | None ->
                                    match SemanticTypeCatalog.tryFixedArray state.SemanticCatalog identity with
                                    | Some array ->
                                        (array.ElementTypeId :: ConstantExtent.dependencies array.Length)
                                        |> List.iter pending.Push
                                    | None ->
                                        match
                                            SemanticTypeCatalog.tryTuple state.SemanticCatalog identity,
                                            SemanticTypeCatalog.tryCallable state.SemanticCatalog identity
                                        with
                                        | Some elements, _ -> elements |> List.iter pending.Push
                                        | _, Some contract ->
                                            (contract.ResultType
                                             :: (contract.ParameterTypes @ Option.toList contract.FailureType))
                                            |> List.iter pending.Push
                                        | _ -> ()

                valid


            // Scalar executable recipes are legal only in an owning generic
            // body, with its own parameters and constraint evidence. Structural
            // value verification remains separate from these semantic demands.
            // The recipe check is the per-value callback of the closure-capture walk, so
            // each value is visited (and charged) once (PERF-REDUNDANT-001 T1.3).
            let closureCaptures =
                closureCaptureParameters
                    checkWork
                    (fun function' ->
                        let parameters, constraints =
                            evidenceByBody[(function'.FunctionId, function'.BodyId)]

                        if
                            not (
                                validSignatureConstants
                                    substitutionCatalog
                                    parameters
                                    constraints
                                    (function'.ResultType
                                     :: ((function'.Parameters |> List.map _.Type)
                                         @ Option.toList function'.FailureType))
                            )
                        then
                            constantFailures.Add
                                { Id = "MIR015"
                                  Category = Semantic
                                  Stage = "MIR"
                                  FileId = None
                                  Range = None
                                  Message = "signature scalar recipe lacks its owning constraint evidence"
                                  Related = []
                                  Fixes = []
                                  Notes = [] }

                        let owned =
                            parameters
                            |> List.map (fun parameter -> parameter.TypeId, parameter.Kind)
                            |> Map.ofList

                        fun value ->
                            match value.Kind with
                            | MirScalarConstantRecipe term ->
                                let mutable valid = expectedPhase = SemanticGeneric && term.ValueType = value.Type
                                let terms = Stack<ScalarConstantTerm>()
                                terms.Push term

                                while valid && terms.Count > 0 do
                                    checkWork ()

                                    if not (Meta.trySpendConstantWork substitutionCatalog.ConstantBudget 1) then
                                        valid <- false

                                    let current = terms.Pop()

                                    match current.Expression with
                                    | ScalarValue _ -> ()
                                    | ScalarParameter parameter ->
                                        valid <-
                                            valid && Map.tryFind parameter owned = Some(ConstKind current.ValueType)
                                    | ScalarAssociatedConstant selection ->
                                        valid <-
                                            valid
                                            && validConstantSelection
                                                substitutionCatalog
                                                parameters
                                                constraints
                                                selection
                                                current.ValueType
                                    | ScalarUnary(_, nested) -> terms.Push nested
                                    | ScalarBinary(left, _, right) ->
                                        terms.Push left
                                        terms.Push right

                                if valid then
                                    match normalizeConstant substitutionCatalog Map.empty term with
                                    | Ok normalized -> valid <- normalized = term
                                    | Error problem ->
                                        constantFailures.Add problem
                                        valid <- false

                                if not valid then
                                    constantFailures.Add
                                        { Id = "MIR015"
                                          Category = Semantic
                                          Stage = "MIR"
                                          FileId = None
                                          Range = None
                                          Message =
                                            "scalar recipe lacks its owning parameter or associated constraint evidence"
                                          Related = []
                                          Fixes = []
                                          Notes = [] }
                            | _ -> ())
                    body
                    effectiveFunctions

            let validTypes = MirFacts.validTypeInventory builtins body effectiveTypes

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

            let functionEffectApplicationsById =
                body.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application)
                |> Map.ofList

            let boundaryTypes: MirBoundaryTypeFacts =
                { Definitions = typeDefinitions
                  TypeApplications = typeApplications
                  ApplicationTemplates = boundaryApplicationTemplates
                  ConstructorTemplates = boundaryConstructorTemplates
                  Templates = boundaryTemplates
                  FixedArrays = fixedArrays }

            let verifyCleanupFlow =
                MirCleanupVerification.verifyCleanupFlow
                    expectedPhase
                    boundaryTypes
                    exactCleanupOwners
                    copyQueries.Concrete

            let requiresCleanup = MirFacts.cleanupQuery builtins boundaryTypes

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

            let invalidAccessMetadata =
                MirContracts.invalidAccessMetadata body effectiveFunctions boundaryTypes undeterminedTypes.Contains

            let opaqueTypes =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
                |> Map.ofList

            let opaqueInterfaces =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.InterfaceId)
                |> Map.ofList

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
                MirMaterialization.applicationSignatures checkWork substitutionCatalog body functionTemplatesById

            let functionsById =
                effectiveFunctions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            let importedFunctionsById =
                body.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList

            let applicationSignatures =
                applicationSignatures
                |> List.filter (fun (id, _) ->
                    expectedPhase <> SemanticGeneric
                    || Map.containsKey id functionsById
                    || Map.containsKey id importedFunctionsById)

            let neverType = Map.tryFind NeverType body.AuthenticatedTypes

            let collapseFailure failure =
                match failure, neverType with
                | Some source, Some neverId when source = neverId -> None
                | _ -> failure

            let signatures =
                applicationSignatures
                @ (body.ImportedFunctions
                   |> List.map (fun imported ->
                       imported.FunctionId,
                       (imported.ParameterModes,
                        imported.ParameterTypes,
                        imported.ResultType,
                        collapseFailure imported.FailureType)))
                @ (effectiveFunctions
                   |> List.map (fun function' ->
                       function'.FunctionId,
                       (function'.Parameters |> List.map _.Mode,
                        function'.Parameters |> List.map _.Type,
                        function'.ResultType,
                        collapseFailure function'.FailureType)))
                |> Map.ofList

            let compilerPrimitives =
                functionsById |> Map.map (fun _ function' -> function'.CompilerPrimitive)

            let invalidSourceMetadata =
                MirContracts.invalidSourceMetadata
                    structureFor
                    sourceMetadataFor
                    expectedPhase
                    body
                    typeDefinitions
                    functionsById
                    importedFunctionsById

            let typeFacts =
                { Builtins = builtins
                  Body = body
                  ExpectedPhase = expectedPhase
                  Definitions = typeDefinitions
                  FixedArrays = fixedArrays
                  StorageOwnerTypes = lazy (MirStorageOwners.reachingWithWork ignore body.Types body.FixedArrays)
                  Copy = copyQueries
                  RequiresCleanup = requiresCleanup
                  Constructors = constructors
                  TypeApplications = typeApplications
                  Conformances = substitutionCatalog.Conformances
                  Functions = functionsById
                  Imports = importedFunctionsById
                  FunctionApplications = functionEffectApplicationsById
                  InterfaceSlots = MirFacts.interfaceSlotIndex body.Interfaces body.FunctionApplications
                  ValidTypes = validTypes
                  Fields = fields
                  EffectiveFunctions = effectiveFunctions
                  Signatures = signatures
                  // Before specialization the frame check reads the type facts await planning
                  // read (MirMaterialization.semanticClosureTypes, R63).
                  ClosureEnvironments =
                    lazy
                        (match materialized with
                         | Some materialized -> semanticClosureTypes body materialized
                         | None -> MirClosureEnvironments.typesOf typeDefinitions fixedArrays)
                  PlannedUses = lazy (semanticPlannedUses checkWork builtins effectiveTypeDefinitions body) }

            let callFacts = MirCallContracts.analyze typeFacts
            let bodyIds = effectiveFunctions |> List.map _.BodyId |> Set.ofList

            let invalidCleanupRoles = MirContracts.invalidCleanupRoles typeFacts

            // Each function's parameters and declared locals, in that function's own local
            // numbering (PERF-IDENTITY-001 T4.5).
            let localIds =
                effectiveFunctions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _, _) -> Some local
                               | _ -> None)))
                    |> List.map (fun local -> function'.FunctionId, local))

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

            let hiddenFacts =
                MirContracts.hiddenMetadata typeFacts effectiveTypes interfacesById opaqueTypes

            let dispatchFacts: MirDispatchFacts =
                { Types = typeFacts
                  Calls = callFacts
                  Substitution = substitutionCatalog
                  OpaqueTypes = opaqueTypes
                  InterfaceMethods = interfaceMethods
                  UnavailableRelations =
                    contractStates
                    |> Map.filter (fun _ states -> states.RelationState = Unavailable)
                    |> Map.keys
                    |> Set.ofSeq }

            let invalidInterfaceMetadata =
                MirContracts.invalidInterfaceMetadata
                    checkWork
                    dispatchFacts
                    boundaryTypes
                    interfacesById
                    interfaceIds
                    conformanceIds
                    functionTemplatesById

            let structuralFacts = MirContracts.structuralMetadata typeFacts effectiveTypes
            let storageReachableTypes = structuralFacts.StorageReachableTypes

            let programChecks: MirProgramMetadataChecks =
                { InvalidTransferPlacement = invalidTransferPlacement
                  InvalidFailureSetNarrowing =
                    MirCleanupVerification.invalidFailureSetNarrowing effectiveTypeDefinitions effectiveFunctions
                  InvalidGenericMetadata = invalidGenericMetadata
                  InvalidSourceMetadata = invalidSourceMetadata
                  InvalidAccessMetadata = invalidAccessMetadata
                  InvalidInterfaceMetadata = invalidInterfaceMetadata
                  InvalidCleanupRoles = invalidCleanupRoles }

            // The shape pre-pass first (T3.11, ruling R17): every later producer presumes it.
            match
                MirValueVerification.verifyShapes cases effectiveFunctions
                |> Result.bind (fun () ->
                    MirContracts.verifyProgramMetadata
                        typeFacts
                        callFacts
                        structuralFacts
                        hiddenFacts
                        programChecks
                        effectiveTypes
                        cases
                        bodyIds.Count
                        localIds)
            with
            | Error problem -> Error [ InvariantViolation problem ]
            | Ok() ->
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

                let aggregateProjectionStores =
                    effectiveFunctions
                    |> List.map (fun function' ->
                        function'.FunctionId,
                        MirCleanupVerification.aggregateProjectionStoreLocations
                            expectedPhase
                            retirementFacts
                            function')
                    |> Map.ofList

                let functionFacts: MirFunctionVerificationFacts =
                    { Types = typeFacts
                      StructureFor = structureFor
                      Calls = callFacts
                      Dispatch = dispatchFacts
                      BoundaryTypes = boundaryTypes
                      Crossing = crossingState
                      Cases = cases
                      CompilerPrimitives = compilerPrimitives
                      ConcurrencyPrimitives = concurrencyPrimitives
                      ConcurrencySignatures = concurrencySignatures
                      OpaqueInterfaces = opaqueInterfaces
                      GenericParameterTypes = genericParameterTypes
                      ConstantParametersByBody = constantParametersByBody
                      UnresolvedSnapshotTypes = unresolvedSnapshotTypes
                      StorageReachableTypes = storageReachableTypes
                      ExecutionByFunction = executionByFunction
                      ProtectedOwnersByFunction = protectedOwnersByFunction
                      Retirement = retirementFacts
                      ExactCleanupOwners = exactCleanupOwners
                      AllocatorConstrainedTypes = allocatorConstrainedTypes
                      TypeTemplates = typeTemplates
                      ImportedFunctionIds = importedFunctionIds
                      ImportedFunctionTemplateIds = body.ImportedFunctionTemplateIds
                      ImportedOpaqueBodyIds = importedOpaqueBodyIds
                      OpaqueAccessRows = opaqueAccessRows
                      FieldProjectionFunctionIds = fieldProjectionFunctionIds
                      OpaqueOwnerRows = opaqueOwnerRows
                      OpaqueOwnedTypes = opaqueOwnedTypes
                      SealedTypes = sealedTypes
                      SealedOwnedTypes = sealedOwnedTypes
                      ProvenanceTypeApplications =
                        body.TypeApplications
                        |> List.map (fun application -> application.TypeId, application)
                        |> Map.ofList
                      ExactConversionFunctions =
                        Map.tryFind FromProtocol body.AuthenticatedProtocols
                        |> Option.map (fun interfaceId ->
                            let implementations =
                                body.Conformances
                                |> List.filter (_.InterfaceId >> (=) interfaceId)
                                |> List.collect _.MethodBindings
                                |> List.map _.Target
                                |> Set.ofList

                            body.FunctionApplications
                            |> List.choose (fun application ->
                                if implementations.Contains application.TemplateFunctionId then
                                    Some application.FunctionId
                                else
                                    None)
                            |> Set.ofList
                            |> Set.union implementations)
                        |> Option.defaultValue Set.empty
                      BorrowReads = MirReadLog()
                      BoundaryLoans =
                        lazy
                            (let program =
                                BorrowModel.boundaryLoanProgram
                                    expectedPhase
                                    checkWork
                                    structureFor
                                    builtins
                                    constructors
                                    typeApplications
                                    typeDefinitions
                                    fixedArrays
                                    crossingState
                                    functionsById
                                    closureCaptures
                                    importedFunctionsById
                                    interfaceMethods
                                    typeFacts.Conformances
                                    contractStates
                                    (Set.ofList body.SourceLocals)
                                    (Set.ofList body.SourcePatternLocals)
                                    body.ApplicationLocals
                                    (body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList)
                                    body.ImportedFunctionTemplateIds
                                    genericParameterTypes
                                    copyBoundTypes
                                    aggregateProjectionStores
                                    (MirDiagnosticOrder.pointOrder body)

                             { program with Copy = copyQueries }) }

                // With families, the shared program-wide products a function's verification may
                // force are forced here, at one fixed point before any function, so a reused
                // function never leaves their work to another one (MIRID review F3).
                let verifiedRoute =
                    match families with
                    | Some families when expectedPhase = SemanticGeneric -> Some families
                    | _ -> None

                let environment =
                    match verifiedRoute with
                    | Some _ ->
                        typeFacts.StorageOwnerTypes.Force() |> ignore
                        typeFacts.ClosureEnvironments.Force() |> ignore
                        typeFacts.PlannedUses.Force() |> ignore
                        MirFlowVerification.environmentDigest functionFacts
                    | None -> lazy ""

                let verifyFunction =
                    match verifiedRoute with
                    | Some families ->
                        MirFlowVerification.verifiedFunction
                            families
                            body.IdentityPackage
                            environment
                            checkWork
                            functionFacts
                            None
                    | None -> MirFlowVerification.verifyFunction checkWork functionFacts

                // One function's speculative verification task (PERF-PARALLEL-001 T5.3):
                // a private context over copy-on-write catalog forks, a fresh recorded
                // crossing state, a fresh read log and fresh copy/cleanup query memos,
                // charging the worker's recorder and a private constant budget whose
                // captured receipt the caller validates. Nothing shared is written: any
                // fork write (a stable-key Offer included), context advance or new
                // interned identity marks the outcome for discard.
                let speculateFunction (worker: MirWork) (function': MirFunction) : MirVerificationSpeculation =
                    let taskCopy =
                        MirFacts.copyQueries builtins effectiveTypeDefinitions fixedArrays copyBoundTypes

                    let taskTypes =
                        { typeFacts with
                            Copy = taskCopy
                            RequiresCleanup = MirFacts.cleanupQuery builtins boundaryTypes
                            PlannedUses = lazy (semanticPlannedUses worker.Check builtins effectiveTypeDefinitions body) }

                    let catalogFork, catalogWrote =
                        SemanticTypeCatalog.forkSpeculative substitutionCatalog.SemanticCatalog

                    match TypeNormalization.forkSpeculative catalogFork substitutionCatalog.Normalization with
                    | None -> invalidOp "a speculative verification task met a live reconstruction"
                    | Some(stateFork, stateWrote) ->
                        let snapshotContext = substitutionCatalog.Context
                        let failures = ResizeArray<Diagnostic>()
                        let budget = Meta.constantBudget ()

                        let taskCatalog =
                            { substitutionCatalog with
                                Context = snapshotContext
                                SemanticCatalog = catalogFork
                                Normalization = stateFork
                                ConstantIdentities = Dictionary(substitutionCatalog.ConstantIdentities)
                                ConstantBudget = budget
                                ConstantNormalizationRequests = 0L
                                SubstitutionRequests = 0L
                                ConstantFailures = failures
                                InternedById = Dictionary(substitutionCatalog.InternedById)
                                InternedByKey = Dictionary(substitutionCatalog.InternedByKey)
                                InternedCallablesById = Dictionary(substitutionCatalog.InternedCallablesById)
                                InternedCallablesByKey = Dictionary(substitutionCatalog.InternedCallablesByKey)
                                InternedTuplesById = Dictionary(substitutionCatalog.InternedTuplesById)
                                InternedTuplesByKey = Dictionary(substitutionCatalog.InternedTuplesByKey)
                                InternedStructuralTypes = ResizeArray(substitutionCatalog.InternedStructuralTypes)
                                ActiveAssociated = HashSet(substitutionCatalog.ActiveAssociated) }

                        let crossing =
                            MirFacts.createRecordedCrossingFacts builtins effectiveTypeDefinitions fixedArrays

                        let program = functionFacts.BoundaryLoans.Value

                        let taskEvents =
                            program.PlannedEvents
                            |> Option.map (fun events ->
                                { events with
                                    CheckWork = worker.Check
                                    RequiresCleanup =
                                        lazy
                                            (MirFacts.cleanupQuery
                                                builtins
                                                { Definitions = events.Definitions
                                                  TypeApplications = Map.empty
                                                  ApplicationTemplates = Map.empty
                                                  ConstructorTemplates = Map.empty
                                                  Templates = Map.empty
                                                  FixedArrays = program.FixedArrays })
                                    IsCopy =
                                        (MirFacts.copyQueries
                                            builtins
                                            program.TypeDefinitions
                                            program.FixedArrays
                                            program.CopyBound)
                                            .Bound })

                        let taskProgram =
                            { program with
                                Crossing = crossing
                                Copy = taskCopy
                                PlannedEvents = taskEvents }

                        let reads = MirReadLog()

                        let taskContext =
                            { functionFacts with
                                Types = taskTypes
                                Dispatch =
                                    { dispatchFacts with
                                        Types = taskTypes
                                        Substitution = taskCatalog }
                                Crossing = crossing
                                BorrowReads = reads
                                BoundaryLoans = lazy taskProgram }

                        let result, receipt =
                            Meta.captureConstantWork budget (fun () ->
                                MirFlowVerification.verifyFunction worker.Check taskContext function')

                        let wrote =
                            catalogWrote ()
                            || stateWrote ()
                            || taskCatalog.Context <> snapshotContext
                            || taskCatalog.InternedById.Count <> substitutionCatalog.InternedById.Count
                            || taskCatalog.InternedByKey.Count <> substitutionCatalog.InternedByKey.Count
                            || taskCatalog.InternedCallablesById.Count
                               <> substitutionCatalog.InternedCallablesById.Count
                            || taskCatalog.InternedCallablesByKey.Count
                               <> substitutionCatalog.InternedCallablesByKey.Count
                            || taskCatalog.InternedTuplesById.Count
                               <> substitutionCatalog.InternedTuplesById.Count
                            || taskCatalog.InternedTuplesByKey.Count
                               <> substitutionCatalog.InternedTuplesByKey.Count
                            || taskCatalog.InternedStructuralTypes.Count
                               <> substitutionCatalog.InternedStructuralTypes.Count
                            || taskCatalog.ActiveAssociated.Count <> substitutionCatalog.ActiveAssociated.Count

                        { Result = result
                          Charges = []
                          Receipt = receipt
                          ConstantFailures = List.ofSeq failures
                          SubstitutionRequests = taskCatalog.SubstitutionRequests
                          ConstantNormalizationRequests = taskCatalog.ConstantNormalizationRequests
                          CrossingQueries = crossing.Queries
                          CrossingRoots =
                            match crossing.Log with
                            | Some log -> List.ofSeq log
                            | None -> []
                          ContractReads = reads.Contracts
                          BodyReads = reads.Bodies
                          WroteCatalogs = wrote }

                // A dispatched function on the caller: its validated outcome is consumed
                // exactly where the serial result would be produced, inside its product
                // on the families route; a discarded outcome verifies serially.
                let verifyDispatched (work: MirWork) (speculation: MirVerificationSpeculation) function' =
                    match verifiedRoute with
                    | Some families ->
                        MirFlowVerification.verifiedFunction
                            families
                            body.IdentityPackage
                            environment
                            checkWork
                            functionFacts
                            (Some(work, speculation))
                            function'
                    | None ->
                        if MirFlowVerification.applySpeculation work functionFacts speculation then
                            work.Families.Count "functions-verified-speculative"
                            speculation.Result
                        else
                            work.Families.Count "functions-verified-speculative-discarded"
                            MirFlowVerification.verifyFunction checkWork functionFacts function'

                cleanupFlowProblem
                |> Option.map (fun problem -> Error [ InvariantViolation problem ])
                |> Option.defaultWith (fun () ->
                    let scopedFunctions =
                        effectiveFunctions
                        |> List.filter (fun function' ->
                            scope |> Option.forall (fun scope -> scope.Contains function'.FunctionId))

                    // Speculative dispatch (PERF-PARALLEL-001 T5.3): the shared lazies a
                    // task may force are forced here on the caller (charge-neutral
                    // constructions; the families route already froze them above), the
                    // shared catalogs are write-watched while outcomes merge in canonical
                    // order, and the first serial step that writes either catalog
                    // invalidates every outstanding speculation, whose forks predate it.
                    let verifyAll () =
                        match dispatchWork with
                        | Some work when work.Jobs > 1 && scopedFunctions.Length >= 2 ->
                            typeFacts.StorageOwnerTypes.Force() |> ignore
                            typeFacts.ClosureEnvironments.Force() |> ignore

                            let sharedProgram = functionFacts.BoundaryLoans.Value

                            sharedProgram.PlannedEvents
                            |> Option.iter (fun events -> events.StorageOwnerTypes.Force() |> ignore)

                            let catalogChanged =
                                SemanticTypeCatalog.watchWrites substitutionCatalog.SemanticCatalog

                            let stateChanged = TypeNormalization.watchWrites substitutionCatalog.Normalization

                            let snapshot =
                                substitutionCatalog.Context,
                                substitutionCatalog.InternedById.Count,
                                substitutionCatalog.InternedByKey.Count,
                                substitutionCatalog.InternedCallablesById.Count,
                                substitutionCatalog.InternedCallablesByKey.Count,
                                substitutionCatalog.InternedTuplesById.Count,
                                substitutionCatalog.InternedTuplesByKey.Count,
                                substitutionCatalog.InternedStructuralTypes.Count

                            let sharedChanged () =
                                catalogChanged ()
                                || stateChanged ()
                                || snapshot
                                   <> (substitutionCatalog.Context,
                                       substitutionCatalog.InternedById.Count,
                                       substitutionCatalog.InternedByKey.Count,
                                       substitutionCatalog.InternedCallablesById.Count,
                                       substitutionCatalog.InternedCallablesByKey.Count,
                                       substitutionCatalog.InternedTuplesById.Count,
                                       substitutionCatalog.InternedTuplesByKey.Count,
                                       substitutionCatalog.InternedStructuralTypes.Count)

                            try
                                let speculations = MirWorkSpeculation.map work scopedFunctions speculateFunction

                                let mutable live = true

                                [ for function', outcome in List.zip scopedFunctions speculations do
                                      let result =
                                          functionSegment function' (fun () ->
                                              match outcome.Outcome, live with
                                              | Choice1Of2 speculation, true ->
                                                  verifyDispatched
                                                      work
                                                      { speculation with
                                                          Charges = outcome.Charges }
                                                      function'
                                              | _ -> verifyFunction function')

                                      if sharedChanged () then
                                          live <- false

                                      yield function', result ]
                            finally
                                SemanticTypeCatalog.endWatch substitutionCatalog.SemanticCatalog
                                TypeNormalization.endWatch substitutionCatalog.Normalization
                        | _ ->
                            scopedFunctions
                            |> List.map (fun function' ->
                                function', functionSegment function' (fun () -> verifyFunction function'))

                    let problems =
                        verifyAll ()
                        |> List.choose (function
                            | function', Error problem -> Some(function', problem)
                            | _, Ok() -> None)

                    // A rejected source function can leave a caller's facts incomplete, so
                    // the user's located diagnostic is reported before another function's
                    // invariant failure. The program is rejected either way. Within a class
                    // the first failing function in canonical source order is reported
                    // (decision DS1), never the first in list or ID order. Every rejection of
                    // the reported class is returned in that order: the build reports the head,
                    // and `explain borrow` explains the whole verified set
                    // (EXPLAIN-BORROW-QUERY-001, ruling BP-R97).
                    let source, invariant =
                        problems
                        |> List.partition (function
                            | _, SourceViolation _ -> true
                            | _, InvariantViolation _ -> false)

                    match
                        (if source.IsEmpty then invariant else source)
                        |> MirDiagnosticOrder.sortFunctions body fst
                        |> List.map snd
                    with
                    | [] -> Ok()
                    | rejections -> Error rejections)
                |> Result.bind (fun () ->
                    if constantFailures.Count = 0 then
                        Ok body
                    else
                        constantFailures
                        |> Seq.map (fun problem -> $"{problem.Id} {problem.Message}")
                        |> String.concat "\n"
                        |> InvariantViolation
                        |> List.singleton
                        |> Error)

    let internal verifyUncheckedWithStructures
        structureFor
        sourceMetadataFor
        families
        checkWork
        functionSegment
        expectedPhase
        builtins
        concurrencyPrimitives
        concurrencySignatures
        importedOpaqueBodyIds
        opaqueAccessRows
        importedFunctionIds
        fieldProjectionFunctionIds
        opaqueOwnerRows
        opaqueOwnedTypes
        sealedTypes
        sealedOwnedTypes
        contractStates
        body
        =
        verifyScopedWithStructures
            None
            structureFor
            sourceMetadataFor
            families
            None
            checkWork
            functionSegment
            expectedPhase
            builtins
            concurrencyPrimitives
            concurrencySignatures
            importedOpaqueBodyIds
            opaqueAccessRows
            importedFunctionIds
            fieldProjectionFunctionIds
            opaqueOwnerRows
            opaqueOwnedTypes
            sealedTypes
            sealedOwnedTypes
            contractStates
            body
        |> Result.mapError List.head

    // Raw entry points derive fresh observations; only the admission owner can carry
    // exact immutable function products through its opaque phase lineage.
    let internal verifyUncheckedWithWork
        checkWork
        phase
        builtins
        primitives
        signatures
        importedOpaqueBodyIds
        opaqueAccessRows
        importedFunctionIds
        fieldProjectionFunctionIds
        opaqueOwnerRows
        opaqueOwnedTypes
        sealedTypes
        sealedOwnedTypes
        contractStates
        body
        =
        verifyUncheckedWithStructures
            (MirFacts.functionStructures ())
            (MirContracts.sourceMetadata ())
            None
            checkWork
            (fun _ verify -> verify ())
            phase
            builtins
            primitives
            signatures
            importedOpaqueBodyIds
            opaqueAccessRows
            importedFunctionIds
            fieldProjectionFunctionIds
            opaqueOwnerRows
            opaqueOwnedTypes
            sealedTypes
            sealedOwnedTypes
            contractStates
            body

    let internal verifyUnchecked phase builtins primitives signatures body =
        verifyUncheckedWithWork
            ignore
            phase
            builtins
            primitives
            signatures
            Set.empty
            Map.empty
            Set.empty
            Map.empty
            Map.empty
            Set.empty
            Set.empty
            Set.empty
            Map.empty
            body
