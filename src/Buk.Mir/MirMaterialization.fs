// What this file is:
// MirMaterialization owns raw generic type and function materialization.
// What it does:
// Substitutes existing application identities and produces effective raw MIR bodies.
// Why and how:
// Generic recipes are substituted into raw types and functions through explicit ID maps. The caller admits their results; materialization cannot certify its own output.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


// One materialization/verifier invocation owns these concrete catalogs and its
// associated-resolution guard. No substitution callback or partial result cache is stored.
type internal MirSubstitutionCatalog =
    { Builtins: BuiltinTypes
      Constants: Map<TypeId, ScalarConstantTerm>
      mutable Context: SemanticContext
      SemanticCatalog: SemanticTypeCatalog.Catalog
      Normalization: TypeNormalization.State
      Interfaces: Map<InterfaceId, MirInterface>
      ConstantIdentities: Dictionary<ScalarConstantTerm, TypeId>
      ConstantBudget: ConstantEvaluationBudget
      // Counts entry, including failed/zero-charge normalization: budget deltas
      // alone cannot prove that a query avoided mutable normalization state.
      mutable ConstantNormalizationRequests: int64
      // Entry includes substitutions that mutate catalogs without normalizing a constant.
      mutable SubstitutionRequests: int64
      ConstantFailures: ResizeArray<Diagnostic>
      Applications: Map<TypeId, MirTypeApplication>
      ApplicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>
      mutable InternMissingApplications: bool
      InternedById: Dictionary<TypeId, MirTypeApplication>
      InternedByKey: Dictionary<TypeId * TypeId list, MirTypeApplication>
      InternedCallablesById: Dictionary<TypeId, CallableContract>
      InternedCallablesByKey: Dictionary<CallableContract, TypeId>
      InternedTuplesById: Dictionary<TypeId, TypeId list>
      InternedTuplesByKey: Dictionary<TypeId list, TypeId>
      InternedStructuralTypes: ResizeArray<MirTypeDefinition>
      Constructors: Map<TypeId, MirTypeConstructor>
      FixedArrays: Map<TypeId, MirFixedArray>
      FixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>
      Callables: Map<TypeId, CallableContract>
      CallablesByKey: Map<CallableContract, TypeId>
      Tuples: Map<TypeId, TypeId list>
      TuplesByKey: Map<TypeId list, TypeId>
      Conformances: MirConformanceIndex
      Definitions: Map<TypeId, MirTypeDefinition>
      AssociatedSlots: Map<TypeId, MirInterface * int>
      SymbolicAssociated: Set<TypeId * TypeId list>
      ActiveAssociated: HashSet<TypeId * TypeId list> }

/// Which function applications a materialization produces. ReachableApplications
/// materializes only those a root or an already materialized body targets; its roots are
/// read only when the body has an application to materialize.
type internal MaterializationSelection =
    | AllApplications
    | ReachableApplications of roots: Lazy<FunctionId list> * targets: (MirFunction -> FunctionId list)

/// A body's materialized type applications (definitions, interned applications, the
/// context after interning) and the constant failures that materialization added. One
/// phase computes it once; function materialization extends the body with it and
/// replays its failures, as its former recomputation added them.
type internal MaterializedApplications =
    { Types: MirTypeDefinition list
      Applications: MirTypeApplication list
      Context: SemanticContext
      ConstantFailures: Diagnostic list }

/// The mutable cluster one function materialization reads and writes
/// (PERF-PARALLEL-001 T5.3): its substitution catalog, the interned-application
/// tables, the pending interned demands and the next dense identities, under its own
/// work charge. The serial driver owns one state; a speculative task materializes one
/// application against a private state forked from it and is accepted only when it
/// allocated and interned nothing.
type private FunctionMaterializationState =
    { Catalog: MirSubstitutionCatalog
      InternedApplications: Dictionary<FunctionId * TypeId list, FunctionId>
      InternedFailures: Dictionary<FunctionId, TypeId option>
      PendingApplications: Queue<MirFunctionApplication>
      mutable NextIdentity: int * int
      CheckWork: unit -> unit }

/// One application's speculative materialization outcome (PERF-PARALLEL-001 T5.3),
/// validated against the serial state at its canonical point or discarded whole.
type private FunctionMaterializationSpeculation =
    { Result: MirFunction option
      Receipt: ConstantWorkReceipt
      ConstantFailures: Diagnostic list
      SubstitutionRequests: int64
      ConstantNormalizationRequests: int64
      WroteCatalogs: bool }

module internal MirMaterialization =
    open MirFacts

    let createSubstitutionCatalog
        (body: UncheckedMir)
        builtins
        (constantArguments: SemanticConstantArgument list)
        (constantFailures: ResizeArray<Diagnostic>)
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>)
        (callables: Map<TypeId, CallableContract>)
        (callablesByKey: Map<CallableContract, TypeId>)
        (tuples: Map<TypeId, TypeId list>)
        (tuplesByKey: Map<TypeId list, TypeId>)
        (interfaces: MirInterface list)
        (conformances: MirConformance list)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        =
        let associatedSlots =
            interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.mapi (fun index (slot, _) -> slot, (interface', index)))
            |> Map.ofList

        let symbolicAssociated =
            body.FunctionTemplates
            |> List.collect (fun functionTemplate ->
                functionTemplate.Constraints
                |> List.collect (fun constraint' ->
                    interfaces
                    |> List.tryFind (fun interface' -> interface'.InterfaceId = constraint'.InterfaceId)
                    |> Option.map (fun interface' ->
                        interface'.AssociatedTypes
                        |> List.choose (fun (slot, _) ->
                            if
                                functionTemplate.Parameters
                                |> List.exists (fun parameter -> parameter.TypeId = slot)
                            then
                                Some(slot, constraint'.Subject :: constraint'.Arguments)
                            else
                                None))
                    |> Option.defaultValue []))
            |> Set.ofList

        let semanticConstructors: SemanticTypeConstructor list =
            constructors.Values
            |> Seq.map (fun constructor ->
                { TypeId = constructor.TypeId
                  TemplateTypeId = constructor.TemplateTypeId
                  Arguments = constructor.Arguments
                  HoleCount = constructor.Arguments |> List.filter Option.isNone |> List.length })
            |> Seq.toList

        let semanticCatalog = SemanticTypeCatalog.create [] [] semanticConstructors

        for KeyValue(identity, key) in body.StableTypeKeys do
            SemanticTypeCatalog.registerStableTypeKey
                semanticCatalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for KeyValue(identity, key) in body.StableInterfaceKeys do
            SemanticTypeCatalog.registerStableInterfaceKey
                semanticCatalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for definition in body.Types do
            match definition.Kind with
            | MirFailureSet members ->
                SemanticTypeCatalog.registerFailureSetIdentity semanticCatalog definition.TypeId members
            | _ -> ()

        for template in body.TypeTemplates do
            SemanticTypeCatalog.registerDeclaredTemplate semanticCatalog template.Definition.TypeId

            SemanticTypeCatalog.registerTemplateParameters
                semanticCatalog
                template.Definition.TypeId
                (template.Parameters |> List.map _.TypeId)

            SemanticTypeCatalog.registerBorrowType
                semanticCatalog
                template.Definition.TypeId
                (MirParameterPassing.borrowView template.Definition)

        // MIR's views of its types key callable identity as the binder's do (EL1).
        for KeyValue(typeId, definition) in typeDefinitions do
            SemanticTypeCatalog.registerBorrowType semanticCatalog typeId (MirParameterPassing.borrowView definition)

        for array in fixedArrays.Values do
            SemanticTypeCatalog.registerFixedArray
                semanticCatalog
                { TypeId = array.TypeId
                  ElementTypeId = array.ElementTypeId
                  Length = array.Length }

        for application in applications.Values do
            SemanticTypeCatalog.registerApplication
                semanticCatalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        for KeyValue(identity, contract) in callables do
            SemanticTypeCatalog.registerCallableIdentity semanticCatalog identity contract

        for KeyValue(identity, elements) in tuples do
            SemanticTypeCatalog.registerTupleIdentity semanticCatalog identity elements

        for argument in constantArguments do
            SemanticTypeCatalog.registerConstantArgument semanticCatalog argument

        let parameter (value: MirGenericParameter) : SemanticGenericParameter =
            { TypeId = value.TypeId
              Kind = value.Kind
              Name = "" }

        let constraint' (value: MirConstraint) : SemanticConstraint =
            { Subject = value.Subject
              InterfaceId = value.InterfaceId
              Arguments = value.Arguments }

        [ yield! body.TypeTemplates |> List.collect _.Parameters
          yield! body.FunctionTemplates |> List.collect _.Parameters
          yield! conformances |> List.collect _.Parameters
          yield!
              interfaces
              |> List.collect (fun interface' ->
                  interface'.Parameters @ (interface'.Methods |> List.collect _.Parameters)) ]
        |> List.iter (parameter >> SemanticTypeCatalog.registerParameter semanticCatalog)

        let normalization = TypeNormalization.create semanticCatalog

        Map.tryFind NeverType body.AuthenticatedTypes
        |> Option.iter (TypeNormalization.registerNeverType normalization)

        let scalar (value: MirValue) =
            let term expression =
                Some
                    { ValueType = value.Type
                      Expression = expression }

            match value.Kind with
            | MirInt32Constant number -> term (ScalarValue(ScalarInt32 number))
            | MirFloatConstant number -> term (ScalarValue(ScalarFloatBits number))
            | MirInt64Constant number -> term (ScalarValue(ScalarInt64 number))
            | MirUnsignedConstant number -> term (ScalarValue(ScalarUnsigned number))
            | MirBooleanConstant value -> term (ScalarValue(ScalarBoolean value))
            | MirScalarConstantRecipe term -> Some term
            | _ -> None

        for interface' in interfaces do
            TypeNormalization.registerInterfaceHead
                normalization
                interface'.InterfaceId
                interface'.SelfTypeId
                (interface'.Parameters |> List.map parameter)
                (interface'.Constraints |> List.map constraint')

            if interface'.FailureConversion && interface'.Parameters.Length = 1 then
                TypeNormalization.registerFromInterface normalization interface'.InterfaceId

            SemanticTypeCatalog.registerParameter
                semanticCatalog
                { TypeId = interface'.SelfTypeId
                  Kind = interface'.SelfKind
                  Name = "Self" }

            for name, valueType, _ in interface'.AssociatedConsts do
                SemanticTypeCatalog.registerAssociatedConstantSignature
                    semanticCatalog
                    interface'.InterfaceId
                    name
                    interface'.Parameters.Length
                    valueType

            let defaults = ResizeArray<string * ScalarConstantTerm>()

            for name, _, value in interface'.AssociatedConsts do
                match value with
                | None -> ()
                | Some value ->
                    match scalar value with
                    | Some term -> defaults.Add(name, term)
                    | None ->
                        constantFailures.Add
                            { Id = "MIR027"
                              Category = Semantic
                              Stage = "MIR"
                              FileId = None
                              Range = None
                              Message = "associated default contains an invalid scalar recipe"
                              Related = []
                              Fixes = []
                              Notes = [] }

            TypeNormalization.registerAssociatedConstantDefaults
                normalization
                interface'.InterfaceId
                (Seq.toList defaults)

        for conformance in conformances do
            TypeNormalization.registerRule
                normalization
                TypeNormalization.ImportedRule
                { ConformanceId = conformance.ConformanceId
                  Parent = conformance.ParentConformanceId
                  Parameters = conformance.Parameters |> List.map parameter
                  Target = conformance.TargetTypeId
                  InterfaceId = conformance.InterfaceId
                  Arguments = conformance.InterfaceArguments
                  Prerequisites = conformance.Constraints |> List.map constraint'
                  AssociatedTypes = None }

            match
                interfaces
                |> List.tryFind (fun interface' -> interface'.InterfaceId = conformance.InterfaceId)
            with
            | Some interface' when interface'.AssociatedConsts.Length = conformance.AssociatedConsts.Length ->
                let values =
                    List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                    |> List.map (fun ((name, _, _), value) -> scalar value |> Option.map (fun term -> name, term))

                if values |> List.forall Option.isSome then
                    TypeNormalization.completeAssociatedConstants
                        normalization
                        conformance.ConformanceId
                        (values |> List.choose id)
                else
                    constantFailures.Add
                        { Id = "MIR027"
                          Category = Semantic
                          Stage = "MIR"
                          FileId = None
                          Range = None
                          Message = "associated conformance contains an invalid scalar recipe"
                          Related = []
                          Fixes = []
                          Notes = [] }
            | _ -> ()

        TypeNormalization.enableAssociatedSelection normalization

        TypeNormalization.registerCopyProof normalization (fun constraints subject ->
            let copyBound = GenericBounds.copyBounds constraints
            let queries = copyQueries builtins typeDefinitions fixedArrays copyBound
            queries.Bound subject)

        { Builtins = builtins
          Context = body.Context
          SemanticCatalog = semanticCatalog
          Normalization = normalization
          Interfaces =
            interfaces
            |> List.map (fun interface' -> interface'.InterfaceId, interface')
            |> Map.ofList
          Constants =
            constantArguments
            |> List.map (fun argument -> argument.TypeId, argument.Term)
            |> Map.ofList
          ConstantIdentities =
            Dictionary<ScalarConstantTerm, TypeId>(
                constantArguments
                |> List.map (fun argument -> argument.Term, argument.TypeId)
                |> Map.ofList
                |> Seq.map (fun entry -> KeyValuePair(entry.Key, entry.Value))
            )
          ConstantBudget = Meta.constantBudget ()
          ConstantNormalizationRequests = 0L
          SubstitutionRequests = 0L
          ConstantFailures = constantFailures
          Applications = applications
          ApplicationsByKey = applicationsByKey
          InternMissingApplications = false
          InternedById = Dictionary()
          InternedByKey = Dictionary()
          InternedCallablesById = Dictionary()
          InternedCallablesByKey = Dictionary()
          InternedTuplesById = Dictionary()
          InternedTuplesByKey = Dictionary()
          InternedStructuralTypes = ResizeArray()
          Constructors = constructors
          FixedArrays = fixedArrays
          FixedArraysByKey = fixedArraysByKey
          Callables = callables
          CallablesByKey = callablesByKey
          Tuples = tuples
          TuplesByKey = tuplesByKey
          Conformances = conformanceIndex conformances
          Definitions = typeDefinitions
          AssociatedSlots = associatedSlots
          SymbolicAssociated = symbolicAssociated
          ActiveAssociated = HashSet<TypeId * TypeId list>() }

    let private addConstantFailure (failures: ResizeArray<Diagnostic>) message =
        failures.Add
            { Id = "MIR015"
              Category = Semantic
              Stage = "MIR"
              FileId = None
              Range = None
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

    // The independent verifier uses the same normalized conformance proof as
    // declaration completion and HIR, against this phase's frozen raw catalog.
    let prerequisitesSatisfied
        (catalog: MirSubstitutionCatalog)
        (available: MirConstraint list)
        (required: MirConstraint list)
        =
        let semantic (value: MirConstraint) : SemanticConstraint =
            { Subject = value.Subject
              InterfaceId = value.InterfaceId
              Arguments = value.Arguments }

        let context = catalog.Context

        let proof =
            TypeNormalization.provesPrerequisitesWithBudget
                catalog.Normalization
                context
                catalog.ConstantBudget
                (available |> List.map semantic)
                Map.empty
                (required |> List.map semantic)

        proof.Value && proof.Failures.IsEmpty && proof.Context = context

    let private constantFailure (catalog: MirSubstitutionCatalog) id message =
        catalog.ConstantFailures.Add
            { Id = id
              Category = Semantic
              Stage = "MIR"
              FileId = None
              Range = None
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

    let normalizeConstant (catalog: MirSubstitutionCatalog) substitution term =
        catalog.ConstantNormalizationRequests <- catalog.ConstantNormalizationRequests + 1L

        let result =
            TypeNormalization.normalizeConstantWithBudget
                catalog.Normalization
                catalog.Context
                catalog.ConstantBudget
                substitution
                term

        match result.Value with
        | Error problem -> Error problem
        | Ok normalized when result.Context = catalog.Context && result.Failures.IsEmpty -> Ok normalized
        | Ok _ ->
            Error
                { Id = "MIR015"
                  Category = Semantic
                  Stage = "MIR"
                  FileId = None
                  Range = None
                  Message = "associated constant requires missing semantic reconstruction facts"
                  Related = []
                  Fixes = []
                  Notes = [] }

    // Signature, parameter ownership and prerequisite evidence are independent
    // admission obligations. A sibling function's parameter is never authority.
    let validConstantSelection
        (state: MirSubstitutionCatalog)
        (parameters: MirGenericParameter list)
        (available: MirConstraint list)
        (selection: AssociatedConstantSelection)
        valueType
        =
        let owned = parameters |> List.map _.TypeId |> Set.ofList
        let pending = Stack<TypeId>(selection.Subject :: selection.Arguments)
        let seen = HashSet<TypeId>()

        let mutable valid =
            SemanticTypeCatalog.validAssociatedConstantSelection state.SemanticCatalog selection valueType

        while valid && pending.Count > 0 do
            if not (Meta.trySpendConstantWork state.ConstantBudget 1) then
                valid <- false
            else
                let identity = pending.Pop()

                if seen.Add identity then
                    match SemanticTypeCatalog.tryParameter state.SemanticCatalog identity with
                    | Some _ -> valid <- owned.Contains identity
                    | None ->
                        match SemanticTypeCatalog.tryApplicationById state.SemanticCatalog identity with
                        | Some application -> application.Arguments |> List.iter pending.Push
                        | None ->
                            match SemanticTypeCatalog.tryFixedArray state.SemanticCatalog identity with
                            | Some array ->
                                (array.ElementTypeId :: ConstantExtent.dependencies array.Length)
                                |> List.iter pending.Push
                            | None ->
                                match SemanticTypeCatalog.tryConstantArgument state.SemanticCatalog identity with
                                | Some argument ->
                                    let terms = Stack<ScalarConstantTerm>()
                                    terms.Push argument.Term

                                    while valid && terms.Count > 0 do
                                        if not (Meta.trySpendConstantWork state.ConstantBudget 1) then
                                            valid <- false
                                        else
                                            match terms.Pop().Expression with
                                            | ScalarValue _ -> ()
                                            | ScalarParameter parameter -> pending.Push parameter
                                            | ScalarAssociatedConstant nested ->
                                                (nested.Subject :: nested.Arguments) |> List.iter pending.Push
                                            | ScalarUnary(_, nested) -> terms.Push nested
                                            | ScalarBinary(left, _, right) ->
                                                terms.Push left
                                                terms.Push right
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

        let correctKinds =
            match Map.tryFind selection.Interface state.Interfaces with
            | Some interface' when interface'.Parameters.Length = selection.Arguments.Length ->
                List.zip interface'.Parameters selection.Arguments
                |> List.forall (fun (parameter, argument) ->
                    match parameter.Kind with
                    | ConstKind expected ->
                        match SemanticTypeCatalog.tryConstantArgument state.SemanticCatalog argument with
                        | Some term -> term.Term.ValueType = expected
                        | None ->
                            SemanticTypeCatalog.tryParameter state.SemanticCatalog argument
                            |> Option.exists (fun value -> value.Kind = ConstKind expected)
                    | ConcreteTypeKind ->
                        (SemanticTypeCatalog.tryConstantArgument state.SemanticCatalog argument).IsNone
                        && (SemanticTypeCatalog.tryConstructor state.SemanticCatalog argument).IsNone
                        && (SemanticTypeCatalog.tryParameter state.SemanticCatalog argument
                            |> Option.forall (fun value -> value.Kind = ConcreteTypeKind))
                    | ConstructorKind arity ->
                        (SemanticTypeCatalog.tryConstructor state.SemanticCatalog argument
                         |> Option.exists (fun value -> value.HoleCount = arity))
                        || (SemanticTypeCatalog.tryParameter state.SemanticCatalog argument
                            |> Option.exists (fun value -> value.Kind = ConstructorKind arity)))
            | _ -> false

        if not valid || not correctKinds then
            false
        else
            let constraints =
                available
                |> List.map (fun value ->
                    ({ Subject = value.Subject
                       InterfaceId = value.InterfaceId
                       Arguments = value.Arguments }
                    : SemanticConstraint))

            let required: SemanticConstraint =
                { Subject = selection.Subject
                  InterfaceId = selection.Interface
                  Arguments = selection.Arguments }

            let proof =
                TypeNormalization.provesPrerequisitesWithBudget
                    state.Normalization
                    state.Context
                    state.ConstantBudget
                    constraints
                    Map.empty
                    [ required ]

            proof.Value && proof.Failures.IsEmpty && proof.Context = state.Context

    let private constantIdentity (catalog: MirSubstitutionCatalog) substitution typeId term =
        match normalizeConstant catalog substitution term with
        | Error problem ->
            catalog.ConstantFailures.Add problem
            typeId
        | Ok normalized ->
            match catalog.ConstantIdentities.TryGetValue normalized with
            | true, identity -> identity
            | _ ->
                constantFailure catalog "MIR015" "normalized constant identity is missing after semantic reconstruction"
                typeId

    let private extentIdentity (catalog: MirSubstitutionCatalog) identity =
        match Map.tryFind identity catalog.Constants with
        | Some { ValueType = valueType
                 Expression = ScalarValue(ScalarUnsigned value) } when valueType = catalog.Builtins.USize ->
            KnownExtent value
        | Some { ValueType = valueType } when valueType = catalog.Builtins.USize -> DependentExtent identity
        | _ ->
            constantFailure catalog "MIR015" "array extent does not reference an exact usize constant recipe"
            DependentExtent identity

    // Each root substitution gets fresh resolved/active traversal tables. The shared
    // associated guard is removed in finally, including failed/cancelled work; only
    // existing application identities are selected and every original charge remains.
    let tryCatalogApplication (catalog: MirSubstitutionCatalog) typeId =
        match Map.tryFind typeId catalog.Applications with
        | Some application -> Some application
        | None ->
            match catalog.InternedById.TryGetValue typeId with
            | true, application -> Some application
            | _ -> None

    let tryCatalogApplicationKey (catalog: MirSubstitutionCatalog) key =
        match Map.tryFind key catalog.ApplicationsByKey with
        | Some application -> Some application
        | None ->
            match catalog.InternedByKey.TryGetValue key with
            | true, application -> Some application
            | _ -> None

    let internCatalogApplication (catalog: MirSubstitutionCatalog) (source: MirTypeApplication) template arguments =
        match tryCatalogApplicationKey catalog (template, arguments) with
        | Some application -> application.TypeId
        | None ->
            let residual =
                arguments
                |> List.exists (fun argument ->
                    SemanticTypeCatalog.tryParameter catalog.SemanticCatalog argument
                    |> Option.isSome)

            if residual then
                source.TypeId
            else
                let typeId, context = SemanticContext.addType catalog.Context
                catalog.Context <- context

                let fields =
                    source.FieldIds
                    |> List.map (fun (templateField, _) ->
                        let field, context = SemanticContext.addField catalog.Context
                        catalog.Context <- context
                        templateField, field)

                let cases =
                    source.CaseIds
                    |> List.map (fun (templateCase, _) ->
                        let caseId, context = SemanticContext.addCase catalog.Context
                        catalog.Context <- context
                        templateCase, caseId)

                let application: MirTypeApplication =
                    { TypeId = typeId
                      TemplateTypeId = template
                      Arguments = arguments
                      FieldIds = fields
                      CaseIds = cases
                      Concrete = true }

                catalog.InternedById[typeId] <- application
                catalog.InternedByKey[(template, arguments)] <- application

                SemanticTypeCatalog.registerApplication
                    catalog.SemanticCatalog
                    { TypeId = typeId
                      TemplateTypeId = template
                      Arguments = arguments }

                SemanticTypeCatalog.registerRepresentation
                    catalog.SemanticCatalog
                    { TypeId = typeId
                      TemplateTypeId = template
                      Arguments = arguments
                      FieldIds = fields
                      CaseIds = cases
                      Concrete = true }

                typeId

    // Callable identity is keyed by the completed contract (EL1), as the semantic catalog
    // keys it: a substituted spelling meets the concrete one.
    let completedCallable (catalog: MirSubstitutionCatalog) (contract: CallableContract) =
        SemanticTypeCatalog.completedCallable
            catalog.SemanticCatalog
            (SemanticContext.builtins catalog.Context)
            contract

    let internCallable (catalog: MirSubstitutionCatalog) (contract: CallableContract) =
        let contract = completedCallable catalog contract

        match catalog.InternedCallablesByKey.TryGetValue contract with
        | true, typeId -> typeId
        | _ ->
            match Map.tryFind contract catalog.CallablesByKey with
            | Some typeId -> typeId
            | None ->
                let typeId, context =
                    SemanticTypeCatalog.requestCallable catalog.SemanticCatalog catalog.Context contract

                catalog.Context <- context
                catalog.InternedCallablesByKey[contract] <- typeId
                catalog.InternedCallablesById[typeId] <- contract

                if not (Map.containsKey typeId catalog.Definitions) then
                    let definition: MirTypeDefinition =
                        { TypeId = typeId
                          Name = "<callable>"
                          Kind = MirCallable contract
                          Representation = None
                          Sealed = false
                          InlineOpaque = false
                          ModuleOwned = false
                          MoveOnlyRoot = CallableContract.moveOnlyRoot contract
                          MustDropRoot = CallableContract.mustDropRoot contract
                          NoSendRoot = false
                          NoSuspendRoot = false
                          EmptyCaseUpdateEligible = false
                          Fields = []
                          Cases = []
                          FiniteScalar = None }

                    catalog.InternedStructuralTypes.Add definition

                typeId

    let internTuple (catalog: MirSubstitutionCatalog) elements =
        match catalog.InternedTuplesByKey.TryGetValue elements with
        | true, typeId -> typeId
        | _ ->
            match Map.tryFind elements catalog.TuplesByKey with
            | Some typeId -> typeId
            | None ->
                let typeId, context = SemanticContext.addType catalog.Context
                catalog.Context <- context

                let fields: MirFieldDefinition list =
                    elements
                    |> List.mapi (fun index element ->
                        let fieldId, context = SemanticContext.addField catalog.Context
                        catalog.Context <- context

                        { FieldId = fieldId
                          Name = string index
                          Type = element })

                catalog.InternedTuplesByKey[elements] <- typeId
                catalog.InternedTuplesById[typeId] <- elements
                SemanticTypeCatalog.registerTupleIdentity catalog.SemanticCatalog typeId elements

                let definition: MirTypeDefinition =
                    { TypeId = typeId
                      Name = "<tuple>"
                      Kind = MirTuple elements
                      Representation = None
                      Sealed = false
                      InlineOpaque = false
                      ModuleOwned = false
                      MoveOnlyRoot = false
                      MustDropRoot = false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      EmptyCaseUpdateEligible = false
                      Fields = fields
                      Cases = []
                      FiniteScalar = None }

                catalog.InternedStructuralTypes.Add definition
                typeId

    let private substituteFailureSet (catalog: MirSubstitutionCatalog) original members =
        let never = TypeNormalization.neverType catalog.Normalization

        let members =
            SemanticTypeCatalog.normalizeFailureMembers catalog.SemanticCatalog never members

        match members with
        | [] ->
            never
            |> Option.defaultWith (fun () -> invalidOp "failure-set normalization requires authenticated Never")
        | [ member' ] -> member'
        | _ ->
            match SemanticTypeCatalog.tryFailureSetByShape catalog.SemanticCatalog members with
            | Some identity -> identity
            | None when not catalog.InternMissingApplications -> original
            | None ->
                let identity, next =
                    SemanticTypeCatalog.requestFailureSet catalog.SemanticCatalog catalog.Context never members

                catalog.Context <- next

                let created =
                    SemanticTypeCatalog.failureSetDefinitions catalog.SemanticCatalog
                    |> Seq.find (fun definition -> definition.TypeId = identity)

                let definition: MirTypeDefinition =
                    { TypeId = identity
                      Name = created.Name
                      Kind = MirFailureSet members
                      Representation = None
                      Sealed = false
                      InlineOpaque = false
                      ModuleOwned = false
                      MoveOnlyRoot = false
                      MustDropRoot = false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      EmptyCaseUpdateEligible = false
                      Fields = []
                      FiniteScalar = None
                      Cases =
                        created.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Name = case.Name
                              DiscriminantBits = case.DiscriminantBits
                              FlagsRole = case.FlagsRole
                              Fields =
                                case.Fields
                                |> List.map (fun field ->
                                    { FieldId = field.FieldId
                                      Name = field.Name
                                      Type = field.Type }) }) }

                catalog.InternedStructuralTypes.Add definition
                identity

    let substituteWithCatalog (checkWork: unit -> unit) (catalog: MirSubstitutionCatalog) substitution root =
        catalog.SubstitutionRequests <- catalog.SubstitutionRequests + 1L
        let applications = catalog.Applications
        let constructors = catalog.Constructors
        let fixedArrays = catalog.FixedArrays
        let fixedArraysByKey = catalog.FixedArraysByKey
        let callables = catalog.Callables
        let callablesByKey = catalog.CallablesByKey
        let tuples = catalog.Tuples
        let tuplesByKey = catalog.TuplesByKey
        let conformances = catalog.Conformances
        let typeDefinitions = catalog.Definitions
        let associatedSlots = catalog.AssociatedSlots
        let symbolicAssociated = catalog.SymbolicAssociated
        let activeAssociated = catalog.ActiveAssociated

        let rec substitute substitution root =
            let resolved = Dictionary<TypeId, TypeId>()
            let active = HashSet<TypeId>()
            let pending = Stack<TypeId * bool>()
            pending.Push(root, false)

            let value typeId =
                checkWork ()

                match resolved.TryGetValue typeId with
                | true, replacement -> replacement
                | false, _ -> typeId

            while pending.Count > 0 do
                checkWork ()
                let typeId, expanded = pending.Pop()

                match Map.tryFind typeId substitution with
                | Some replacement -> resolved[typeId] <- replacement
                | None when resolved.ContainsKey typeId -> ()
                | None when catalog.Constants.ContainsKey typeId ->
                    resolved[typeId] <- constantIdentity catalog substitution typeId catalog.Constants[typeId]
                | None when
                    expanded
                    && (SemanticTypeCatalog.tryFailureSet catalog.SemanticCatalog typeId).IsSome
                    ->
                    active.Remove typeId |> ignore

                    let members =
                        (SemanticTypeCatalog.tryFailureSet catalog.SemanticCatalog typeId).Value
                        |> List.map value

                    resolved[typeId] <- substituteFailureSet catalog typeId members
                | None when expanded ->
                    active.Remove typeId |> ignore

                    match
                        (match Map.tryFind typeId tuples with
                         | Some elements -> Some elements
                         | None ->
                             match catalog.InternedTuplesById.TryGetValue typeId with
                             | true, elements -> Some elements
                             | _ -> None),
                        (match Map.tryFind typeId callables with
                         | Some contract -> Some contract
                         | None ->
                             match catalog.InternedCallablesById.TryGetValue typeId with
                             | true, contract -> Some contract
                             | _ -> None)
                    with
                    | Some elements, _ ->
                        let replacement = elements |> List.map value

                        resolved[typeId] <-
                            if replacement = elements then
                                typeId
                            else
                                match Map.tryFind replacement tuplesByKey with
                                | Some identity -> identity
                                | None when catalog.InternMissingApplications -> internTuple catalog replacement
                                | None ->
                                    match catalog.InternedTuplesByKey.TryGetValue replacement with
                                    | true, identity -> identity
                                    | _ -> typeId
                    | _, Some original ->
                        let failureType = original.FailureType |> Option.map value

                        let failureType =
                            match failureType, TypeNormalization.neverType catalog.Normalization with
                            | Some source, Some neverId when source = neverId -> None
                            | _ -> failureType

                        let replacement =
                            { original with
                                ParameterTypes = original.ParameterTypes |> List.map value
                                ResultType = value original.ResultType
                                FailureType = failureType }

                        resolved[typeId] <-
                            if replacement = original then
                                typeId
                            else
                                let replacement = completedCallable catalog replacement

                                match Map.tryFind replacement callablesByKey with
                                | Some identity -> identity
                                | None when catalog.InternMissingApplications -> internCallable catalog replacement
                                | None ->
                                    match catalog.InternedCallablesByKey.TryGetValue replacement with
                                    | true, identity -> identity
                                    | _ -> typeId
                    | _ ->
                        match tryCatalogApplication catalog typeId, Map.tryFind typeId fixedArrays with
                        | None, None ->
                            // Bare associated slots may stand in interface
                            // signatures. Resolve them from the substituted
                            // Self, never by rewriting the slot identity used
                            // as an application template.
                            resolved[typeId] <-
                                Map.tryFind typeId associatedSlots
                                |> Option.bind (fun (interface', _) ->
                                    Map.tryFind interface'.SelfTypeId substitution
                                    |> Option.bind (fun subject ->
                                        associated
                                            typeId
                                            (subject
                                             :: (interface'.Parameters
                                                 |> List.map (fun parameter ->
                                                     Map.tryFind parameter.TypeId substitution
                                                     |> Option.defaultValue parameter.TypeId)))))
                                |> Option.defaultValue typeId
                        | None, Some array ->
                            let element = value array.ElementTypeId

                            let length =
                                match array.Length with
                                | KnownExtent _ -> array.Length
                                | DependentExtent id ->
                                    let replacement = substitute substitution id

                                    if replacement = id && not (catalog.Constants.ContainsKey id) then
                                        array.Length
                                    else
                                        extentIdentity catalog replacement

                            resolved[typeId] <-
                                if element = array.ElementTypeId && length = array.Length then
                                    typeId
                                else
                                    match Map.tryFind (element, length) fixedArraysByKey with
                                    | Some identity -> identity
                                    | None ->
                                        constantFailure
                                            catalog
                                            "MIR015"
                                            "normalized array shape is missing after semantic reconstruction"

                                        typeId
                        | Some application, _ ->
                            let arguments = application.Arguments |> List.map value
                            // Associated slots are templates, not values. If
                            // Self is in the substitution, walking the slot as
                            // a value would replace Iterator.Error with one
                            // subject's projection and then fail to rebuild
                            // App[Error, otherSubject]. Keep the slot and
                            // substitute only the subject arguments.
                            let template =
                                if Map.containsKey application.TemplateTypeId associatedSlots then
                                    application.TemplateTypeId
                                else
                                    value application.TemplateTypeId

                            let template, arguments =
                                match Map.tryFind template constructors with
                                | Some constructor when
                                    (constructor.Arguments
                                     |> Seq.sumBy (fun argument ->
                                         checkWork ()
                                         if Option.isNone argument then 1 else 0)) = arguments.Length
                                    ->
                                    let supplied = System.Collections.Generic.Queue<TypeId>(arguments)

                                    constructor.TemplateTypeId,
                                    (constructor.Arguments
                                     |> List.map (function
                                         | Some fixedType -> value fixedType
                                         | None ->
                                             checkWork ()
                                             supplied.Dequeue()))
                                | _ -> template, arguments

                            resolved[typeId] <-
                                match associated template arguments with
                                | Some typeId -> typeId
                                | None when template = application.TemplateTypeId && arguments = application.Arguments ->
                                    typeId
                                | None ->
                                    match tryCatalogApplicationKey catalog (template, arguments) with
                                    | Some replacement -> replacement.TypeId
                                    | None when catalog.InternMissingApplications ->
                                        internCatalogApplication catalog application template arguments
                                    | None -> typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match Map.tryFind typeId tuples, Map.tryFind typeId callables with
                    | _ when (SemanticTypeCatalog.tryFailureSet catalog.SemanticCatalog typeId).IsSome ->
                        (SemanticTypeCatalog.tryFailureSet catalog.SemanticCatalog typeId).Value
                        |> List.rev
                        |> List.iter (fun member' -> pending.Push(member', false))
                    | Some elements, _ ->
                        elements
                        |> List.fold
                            (fun reversed dependency ->
                                checkWork ()
                                dependency :: reversed)
                            []
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _, Some contract ->
                        (contract.ParameterTypes
                         @ [ contract.ResultType ]
                         @ (contract.FailureType |> Option.toList))
                        |> List.fold
                            (fun reversed dependency ->
                                checkWork ()
                                dependency :: reversed)
                            []
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _ ->
                        match tryCatalogApplication catalog typeId, Map.tryFind typeId fixedArrays with
                        | Some application, _ ->
                            if not (Map.containsKey application.TemplateTypeId associatedSlots) then
                                pending.Push(application.TemplateTypeId, false)

                            application.Arguments
                            |> List.fold
                                (fun reversed dependency ->
                                    checkWork ()
                                    dependency :: reversed)
                                []
                            |> List.iter (fun dependency -> pending.Push(dependency, false))
                        | None, Some array -> pending.Push(array.ElementTypeId, false)
                        | _ -> ()
                | None -> ()

            value root

        and associated slot arguments =
            // Conformance substitutions already name the selected associated
            // type for this Self. Honor that mapping when it is not the slot
            // identity. App[Slot, unsubstituted Self] is the generic default
            // projection; once the slot is specialized it must follow.
            let mapped =
                match Map.tryFind slot associatedSlots, Map.tryFind slot substitution with
                | Some(interface', _), Some replacement when replacement <> slot ->
                    let expectedSubject =
                        Map.tryFind interface'.SelfTypeId substitution
                        |> Option.defaultValue interface'.SelfTypeId

                    match arguments |> List.tryHead with
                    | Some subject when subject = expectedSubject || subject = interface'.SelfTypeId -> Some replacement
                    | _ -> None
                | _ -> None

            match mapped with
            | Some typeId -> Some typeId
            | None when Set.contains (slot, arguments) symbolicAssociated ->
                tryCatalogApplicationKey catalog (slot, arguments) |> Option.map _.TypeId
            | None ->
                match Map.tryFind slot associatedSlots, arguments with
                | Some(interface', index), subject :: interfaceArguments when activeAssociated.Add(slot, arguments) ->
                    try
                        match
                            selectExactConformance
                                constructors
                                applications
                                typeDefinitions
                                fixedArrays
                                conformances
                                subject
                                interface'.InterfaceId
                                interfaceArguments
                        with
                        | ExactConformance(conformance, bindings) ->
                            conformance.AssociatedTypes
                            |> List.tryItem index
                            |> Option.map (substitute bindings)
                        | _ -> tryCatalogApplicationKey catalog (slot, arguments) |> Option.map _.TypeId
                    finally
                        activeAssociated.Remove(slot, arguments) |> ignore
                | _ -> None

        substitute substitution root

    let substituteStructuralType
        (body: UncheckedMir)
        builtins
        constantArguments
        constantFailures
        (checkWork: unit -> unit)
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>)
        (callables: Map<TypeId, CallableContract>)
        (callablesByKey: Map<CallableContract, TypeId>)
        (tuples: Map<TypeId, TypeId list>)
        (tuplesByKey: Map<TypeId list, TypeId>)
        (interfaces: MirInterface list)
        (conformances: MirConformance list)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        internMissing
        =
        let catalog =
            { (createSubstitutionCatalog
                  body
                  builtins
                  constantArguments
                  constantFailures
                  applications
                  applicationsByKey
                  constructors
                  fixedArrays
                  fixedArraysByKey
                  callables
                  callablesByKey
                  tuples
                  tuplesByKey
                  interfaces
                  conformances
                  typeDefinitions) with
                InternMissingApplications = internMissing }

        substituteWithCatalog checkWork catalog, catalog

    let internal structuralTypeSubstitutionCatalogWithWork checkWork builtins constantFailures (body: UncheckedMir) =
        let applications =
            body.TypeApplications
            |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let applicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun value -> (value.TemplateTypeId, value.Arguments), value)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let arrays =
            body.FixedArrays |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let arraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun value -> (value.ElementTypeId, value.Length), value.TypeId)

        let callables =
            body.Types
            |> List.choose (fun value ->
                match value.Kind with
                | MirCallable contract -> Some(value.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let tuples =
            body.Types
            |> List.choose (fun value ->
                match value.Kind with
                | MirTuple elements -> Some(value.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        substituteStructuralType
            body
            builtins
            body.ConstantArguments
            constantFailures
            checkWork
            applications
            applicationsByKey
            constructors
            arrays
            arraysByKey
            callables
            (callables
             |> Map.toList
             |> List.map (fun (key, value) -> value, key)
             |> Map.ofList)
            tuples
            (tuples |> Map.toList |> List.map (fun (key, value) -> value, key) |> Map.ofList)
            body.Interfaces
            body.Conformances
            (body.Types |> mapWithWork checkWork (fun value -> value.TypeId, value))
            false

    let internal structuralTypeSubstitutionWithWork checkWork builtins constantFailures body =
        structuralTypeSubstitutionCatalogWithWork checkWork builtins constantFailures body
        |> fst

    // Binding may keep a method-generic default as a bare template so Map's
    // unsubstituted Error: From is not proved at conformance time (SEM095).
    // The producer still requests the complete application
    // [Self; interface args; associated types; method args]. Explicit and
    // inherent prefixes stay conformance.Parameters @ methodArguments.
    // @default_noop Discharge/Cleanup bind DefaultFulfillment to a synthesized
    // concrete function with no DefaultImplementation; that target is already
    // executable and must not demand the Echo owner-prefix recipe.
    // Current MIR has no selected associated constructors; this default
    // reconstruction requires an empty constructor list and keeps the
    // full-recipe branch for any later selected constructor arguments.
    let internal resolveAppliedConformanceTarget
        (body: UncheckedMir)
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (conformance: MirConformance)
        (bindings: Map<TypeId, TypeId>)
        (method': MirInterfaceMethod)
        methodArguments
        target
        =
        let applications = body.FunctionApplications

        let defaultBinding =
            conformance.MethodBindings
            |> List.tryFind (fun binding ->
                binding.Slot = method'.FunctionId
                && binding.Target = target
                && binding.Kind = DefaultFulfillment)

        let authenticateOwnerlessDefault (selected: MirFunctionApplication) templateId =
            let owner = substitute bindings conformance.TargetTypeId

            match
                body.Functions
                |> List.tryFind (fun function' -> function'.FunctionId = selected.FunctionId)
            with
            | Some function' when function'.OwnerTypeId = Some owner -> Ok selected.FunctionId
            | Some function' when
                function'.OwnerTypeId.IsNone
                && method'.DefaultImplementation = Some templateId
                && List.tryHead selected.Arguments = Some owner
                && defaultBinding.IsSome
                ->
                Ok selected.FunctionId
            | _ -> Error "MIR031 conformance application has no exact owner implementation"

        match
            applications
            |> List.tryFind (fun application -> application.FunctionId = target)
        with
        | None ->
            let interface' =
                body.Interfaces
                |> List.tryFind (fun value -> value.InterfaceId = conformance.InterfaceId)

            match defaultBinding, interface', method'.DefaultImplementation with
            | Some _, Some interface', Some defaultId when defaultId = target ->
                if
                    not (
                        interface'.Methods
                        |> List.exists (fun candidate -> candidate.FunctionId = method'.FunctionId)
                    )
                    || interface'.Parameters.Length <> conformance.InterfaceArguments.Length
                    || interface'.AssociatedTypes.Length <> conformance.AssociatedTypes.Length
                    || method'.Parameters.Length <> List.length methodArguments
                then
                    Error "MIR031 conformance application method arity mismatch"
                elif not interface'.AssociatedConstructors.IsEmpty then
                    Error "MIR031 conformance application has no concrete implementation"
                else
                    let owner = substitute bindings conformance.TargetTypeId

                    let arguments =
                        owner :: (conformance.InterfaceArguments |> List.map (substitute bindings))
                        @ (conformance.AssociatedTypes |> List.map (substitute bindings))
                        @ methodArguments

                    match
                        applications
                        |> List.tryFind (fun application ->
                            application.TemplateFunctionId = target
                            && application.Arguments = arguments
                            && application.Concrete)
                    with
                    | Some selected -> authenticateOwnerlessDefault selected target
                    | None -> Error "MIR031 conformance application has no concrete implementation"
            | _ ->
                let arguments =
                    (conformance.Parameters |> List.map (fun parameter -> bindings[parameter.TypeId]))
                    @ methodArguments

                applications
                |> List.tryFind (fun application ->
                    application.TemplateFunctionId = target && application.Arguments = arguments)
                |> function
                    | Some application -> Ok application.FunctionId
                    | None ->
                        let hasApplications =
                            applications
                            |> List.exists (fun application -> application.TemplateFunctionId = target)

                        if
                            not hasApplications
                            && ((body.Functions |> List.exists (fun function' -> function'.FunctionId = target))
                                || (body.ImportedFunctions
                                    |> List.exists (fun imported -> imported.FunctionId = target)))
                        then
                            Ok target
                        elif body.FunctionTemplates.IsEmpty then
                            Error "MIR031 conformance application has no concrete implementation"
                        else
                            Ok target
        | Some recipe when method'.Parameters.Length = List.length methodArguments ->
            let bindings =
                List.zip method'.Parameters methodArguments
                |> List.fold (fun state (parameter, argument) -> Map.add parameter.TypeId argument state) bindings

            let arguments = recipe.Arguments |> List.map (substitute bindings)

            match
                applications
                |> List.tryFind (fun application ->
                    application.TemplateFunctionId = recipe.TemplateFunctionId
                    && application.Arguments = arguments
                    && application.Concrete)
            with
            | Some selected -> authenticateOwnerlessDefault selected recipe.TemplateFunctionId
            | None -> Error "MIR031 conformance application has no concrete implementation"
        | Some _ -> Error "MIR031 conformance application method arity mismatch"

    let internal materializeApplicationsWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        (constantFailures: ResizeArray<Diagnostic>)
        concreteOnly
        (body: UncheckedMir)
        : MirTypeDefinition list * MirTypeApplication list * SemanticContext =
        let templates: Map<TypeId, MirTypeTemplate> =
            body.TypeTemplates
            |> mapWithWork checkWork (fun template -> template.Definition.TypeId, template)

        let applications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let applicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateTypeId, application.Arguments), application)

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let fixedArraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun array -> (array.ElementTypeId, array.Length), array.TypeId)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let callables =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofSeq

        let callablesByKey =
            callables
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, contract) -> contract, typeId)

        let tuples =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofSeq

        let tuplesByKey =
            tuples
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, elements) -> elements, typeId)

        let substitute, catalog =
            substituteStructuralType
                body
                builtins
                body.ConstantArguments
                constantFailures
                checkWork
                applications
                applicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey
                body.Interfaces
                body.Conformances
                (body.Types
                 |> List.map (fun definition -> definition.TypeId, definition)
                 |> Map.ofList)
                concreteOnly

        body.TypeApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            checkWork ()

            let builtin =
                if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                    Some("Box", MirBox application.Arguments.Head)
                elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                    Some("View", MirView application.Arguments.Head)
                elif
                    application.TemplateTypeId = builtins.MutView
                    && application.Arguments.Length = 1
                then
                    Some("MutView", MirMutView application.Arguments.Head)
                elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                    Some("Span", MirSpan application.Arguments.Head)
                elif
                    application.TemplateTypeId = builtins.MutableSpan
                    && application.Arguments.Length = 1
                then
                    Some("MutableSpan", MirMutableSpan application.Arguments.Head)
                elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                    Some("List", MirList application.Arguments.Head)
                elif
                    application.TemplateTypeId = builtins.SmallListIterator
                    && application.Arguments.Length = 1
                then
                    Some("<SmallList.IntoIter>", MirSmallListIterator application.Arguments.Head)
                elif
                    application.TemplateTypeId = builtins.OwnedArray
                    && application.Arguments.Length = 1
                then
                    Some("OwnedArray", MirOwnedArray application.Arguments.Head)
                elif application.TemplateTypeId = builtins.Shared && application.Arguments.Length = 1 then
                    Some("Shared", MirShared application.Arguments.Head)
                elif application.TemplateTypeId = builtins.Weak && application.Arguments.Length = 1 then
                    Some("Weak", MirWeak application.Arguments.Head)
                elif application.TemplateTypeId = builtins.Atomic && application.Arguments.Length = 1 then
                    Some("Atomic", MirAtomic application.Arguments.Head)
                elif application.TemplateTypeId = builtins.Ptr && application.Arguments.Length = 1 then
                    Some("Ptr", MirRawPointer(ReadPointer, application.Arguments.Head))
                elif application.TemplateTypeId = builtins.MutPtr && application.Arguments.Length = 1 then
                    Some("MutPtr", MirRawPointer(MutablePointer, application.Arguments.Head))
                elif
                    application.TemplateTypeId = builtins.NullablePtr
                    && application.Arguments.Length = 1
                then
                    Some("NullablePtr", MirRawPointer(NullableReadPointer, application.Arguments.Head))
                elif
                    application.TemplateTypeId = builtins.NullableMutPtr
                    && application.Arguments.Length = 1
                then
                    Some("NullableMutPtr", MirRawPointer(NullableMutablePointer, application.Arguments.Head))
                elif application.TemplateTypeId = builtins.Out && application.Arguments.Length = 1 then
                    Some("Out", MirRawPointer(OutValue, application.Arguments.Head))
                elif application.TemplateTypeId = builtins.OutPtr && application.Arguments.Length = 1 then
                    Some("OutPtr", MirRawPointer(OutPointer, application.Arguments.Head))
                elif application.TemplateTypeId = builtins.Uninit && application.Arguments.Length = 1 then
                    Some("Uninit", MirRawPointer(Uninitialized, application.Arguments.Head))
                elif
                    application.TemplateTypeId = builtins.SmallList
                    && application.Arguments.Length = 2
                then
                    body.FixedArrays
                    |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                    |> Option.map (fun storage ->
                        "SmallList", MirSmallList(application.Arguments[0], storage.TypeId, storage.Length))
                else
                    None

            if builtin.IsSome then
                let name, kind = builtin.Value

                // The root flags come from the one builtin ownership table (BA4).
                let moveOnlyRoot, mustDropRoot =
                    match ownershipRepresentation kind false with
                    | BuiltinRepresentation(identity, _) ->
                        OwnershipObligations.builtinMoveOnlyRoot identity,
                        OwnershipObligations.builtinMustDropRoot identity
                    | ErasedRepresentation
                    | OpaqueRepresentation _
                    | DeclaredRepresentation -> true, false

                Some(
                    { TypeId = application.TypeId
                      Name = name
                      Kind = kind
                      Representation = None
                      Sealed = false
                      InlineOpaque = false
                      ModuleOwned = false
                      MoveOnlyRoot = moveOnlyRoot
                      MustDropRoot = mustDropRoot
                      NoSendRoot = false
                      NoSuspendRoot = false
                      EmptyCaseUpdateEligible = false
                      Fields = []
                      Cases = []
                      FiniteScalar = None }
                    : MirTypeDefinition
                )
            else
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.bind (fun template ->
                    let fields =
                        Seq.append
                            template.Definition.Fields
                            (template.Definition.Cases
                             |> Seq.collect (fun case ->
                                 checkWork ()
                                 case.Fields))
                        |> Seq.map (fun field ->
                            checkWork ()
                            field.FieldId)
                        |> Set.ofSeq

                    let cases =
                        template.Definition.Cases
                        |> Seq.map (fun case ->
                            checkWork ()
                            case.CaseId)
                        |> Set.ofSeq

                    let fieldIds = application.FieldIds |> mapWithWork checkWork id
                    let caseIds = application.CaseIds |> mapWithWork checkWork id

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
                            Seq.zip template.Parameters application.Arguments
                            |> mapWithWork checkWork (fun (parameter, argument) -> parameter.TypeId, argument)

                        let lowerField (field: MirFieldDefinition) =
                            checkWork ()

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
                                    (match
                                        body.FixedArrays
                                        |> List.tryFind (fun array -> array.TypeId = substitute substitution storage)
                                     with
                                     | Some array -> array.Length
                                     | None ->
                                         addConstantFailure
                                             constantFailures
                                             "SmallList materialization has no normalized storage array"

                                         capacity)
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
                                        checkWork ()

                                        { case with
                                            CaseId = caseIds[case.CaseId]
                                            Fields = case.Fields |> List.map lowerField }) }

                        match definition.Kind with
                        | MirCallable contract ->
                            { definition with
                                MoveOnlyRoot = CallableContract.moveOnlyRoot contract
                                MustDropRoot = CallableContract.mustDropRoot contract }
                        | _ -> definition
                        |> Some))
        |> fun definitions ->
            definitions @ List.ofSeq catalog.InternedStructuralTypes,
            List.ofSeq catalog.InternedById.Values,
            catalog.Context

    let internal materializeApplications builtins concreteOnly body =
        let failures = ResizeArray<Diagnostic>()

        let values, _, _ =
            materializeApplicationsWithWork ignore builtins failures concreteOnly body

        if failures.Count = 0 then
            Ok values
        else
            Error(failures |> Seq.map _.Message |> String.concat "\n")

    /// One phase's materialization of a body's type applications, with the constant
    /// failures it added, for a caller that also materializes the body's functions: it
    /// passes this to materializeFunctionsWithWork instead of having it recompute them.
    let internal materializedApplicationsWithWork
        checkWork
        builtins
        (constantFailures: ResizeArray<Diagnostic>)
        concreteOnly
        (body: UncheckedMir)
        : MaterializedApplications =
        let reported = constantFailures.Count

        let types, applications, context =
            materializeApplicationsWithWork checkWork builtins constantFailures concreteOnly body

        { Types = types
          Applications = applications
          Context = context
          ConstantFailures = constantFailures |> Seq.skip reported |> List.ofSeq }

    /// The type facts of await planning before specialization, and with them of the
    /// SemanticGeneric frame check: a body's own definitions and its materialized type
    /// applications' definitions, the definitions SemanticGeneric verification reads. The
    /// producer at lowering and the checker read this one function, so a type application
    /// that holds a closure (`Holder[i64]`) is resolved alike on both sides (T3.4, R63).
    let internal semanticClosureTypes (body: UncheckedMir) (materialized: MaterializedApplications) =
        MirClosureEnvironments.types (body.Types @ materialized.Types) body.FixedArrays

    /// The body with its materialized applications: their context, interned applications
    /// and definitions appended.
    let internal withMaterializedApplications (materialized: MaterializedApplications) (body: UncheckedMir) =
        { body with
            Context = materialized.Context
            TypeApplications = body.TypeApplications @ materialized.Applications
            Types = body.Types @ materialized.Types }

    // These applications are discovered by materialization. Their lowered call sites
    // already use the template contract; discovery has no additional source origin.
    let private concreteFunctionApplication
        (catalog: MirSubstitutionCatalog)
        functionId
        bodyId
        templateId
        arguments
        (template: MirFunctionTemplate)
        : MirFunctionApplication =
        // Each discovered application numbers its own locals (PERF-IDENTITY-001 T4.5): the
        // template's parameters, then its declarations (snapshots introduced by MIR lowering
        // included) in block order, from 1.
        let locals =
            [ yield! template.Function.Parameters |> List.map _.LocalId
              for block in template.Function.Blocks do
                  yield!
                      block.Instructions
                      |> List.choose (MirInstruction.declaration >> Option.map (fun (local, _, _) -> local)) ]
            |> List.distinct
            |> List.mapi (fun index source -> source, LocalId.create (index + 1))

        { FunctionId = functionId
          // The instance key over this catalog's type keys, by the one rule MirTypeKeys.instance
          // also spells (FunctionKeys.instance over SemanticTypeCatalog.stableTypeKey). Not routed
          // through MirTypeKeys.resolver: that module follows this one (its program resolver builds
          // its catalog with this module's builder), and this catalog grows while it interns, so
          // its walker's own memo (the catalog's StableTypeKeys) is the resolver here.
          StableKey =
            FunctionKeys.instance
                template.Function.StableKey
                (arguments
                 |> List.map (SemanticTypeCatalog.stableTypeKey catalog.SemanticCatalog))
          BodyId = bodyId
          TemplateFunctionId = templateId
          ConcurrencyPrimitive = template.Function.ConcurrencyPrimitive
          Effects = template.Function.Effects
          Blocking = template.Function.Blocking
          Arguments = arguments
          GenerativeDomain = None
          LocalIds = locals
          InstantiationOrigin = None
          Concrete = true
          Relations = template.Function.Relations }

    // Intern generic recipes for receivers that actually appear at interface-invoke
    // sites in executable functions and the applications they call, including
    // nested adapter methods such as MapIterator.Next. Do not guess owner prefixes
    // for inherent/method-generic templates (Scope.Spawn[T] is not Self), intern
    // concurrency/compiler primitives, seed every imported FunctionApplication, or
    // retain a conformance after intern fails. Selectable adapter recipes such as
    // Iterator.Next must still intern so Instantiated can rewrite the invoke.
    let internal internConcreteConformanceMethods checkWork builtins constantFailures (body: UncheckedMir) =
        let functionTemplates =
            body.FunctionTemplates
            |> mapWithWork checkWork (fun template -> template.Function.FunctionId, template)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let typeApplications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let typeDefinitions =
            body.Types
            |> mapWithWork checkWork (fun definition -> definition.TypeId, definition)

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let existing =
            HashSet(
                body.FunctionApplications
                |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
            )

        let residualGeneric arguments =
            arguments
            |> List.exists (fun argument ->
                functionTemplates
                |> Map.exists (fun _ template ->
                    template.Parameters
                    |> List.exists (fun parameter -> parameter.TypeId = argument))
                || body.TypeTemplates
                   |> List.exists (fun template ->
                       template.Parameters
                       |> List.exists (fun parameter -> parameter.TypeId = argument))
                || body.Conformances
                   |> List.exists (fun conformance ->
                       conformance.Parameters
                       |> List.exists (fun parameter -> parameter.TypeId = argument))
                || body.Interfaces
                   |> List.exists (fun interface' ->
                       interface'.SelfTypeId = argument
                       || interface'.Parameters
                          |> List.exists (fun parameter -> parameter.TypeId = argument)))

        let mutable nextIdentity =
            let functionIds =
                [ yield 0
                  yield!
                      body.Functions
                      |> List.map (fun function' -> FunctionId.value function'.FunctionId)
                  yield!
                      body.FunctionTemplates
                      |> List.map (fun template -> FunctionId.value template.Function.FunctionId)
                  yield!
                      body.FunctionApplications
                      |> List.map (fun application -> FunctionId.value application.FunctionId)
                  yield!
                      body.ImportedFunctions
                      |> List.map (fun imported -> FunctionId.value imported.FunctionId) ]

            let bodyIds =
                [ yield 0
                  yield! body.Functions |> List.map (fun function' -> BodyId.value function'.BodyId)
                  yield!
                      body.FunctionTemplates
                      |> List.map (fun template -> BodyId.value template.Function.BodyId)
                  yield!
                      body.FunctionApplications
                      |> List.map (fun application -> BodyId.value application.BodyId) ]

            List.max functionIds + 1, List.max bodyIds + 1

        let conformances = conformanceIndex body.Conformances
        let internedConformances = HashSet<ConformanceId>()
        let extras = ResizeArray<MirFunctionApplication>()

        let skipInternTemplate (template: MirFunctionTemplate) =
            template.Function.ConcurrencyPrimitive.IsSome
            || template.Function.CompilerPrimitive.IsSome

        let intern catalog templateId arguments (template: MirFunctionTemplate) =
            if skipInternTemplate template then
                false
            elif not (residualGeneric arguments) && existing.Add((templateId, arguments)) then
                let functionId = FunctionId.create (fst nextIdentity)
                let bodyId = BodyId.create (snd nextIdentity)
                nextIdentity <- fst nextIdentity + 1, snd nextIdentity + 1

                extras.Add(concreteFunctionApplication catalog functionId bodyId templateId arguments template)

                true
            else
                false

        let interfacesById =
            body.Interfaces
            |> mapWithWork checkWork (fun interface' -> interface'.InterfaceId, interface')

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let interfaceApplications =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application -> application.FunctionId, application)

        // Nested receivers may first become concrete while following a generic
        // method body. Use the materialization catalog to intern their identities
        // before selecting the conformance; returning these facts keeps later
        // function materialization on the same identities and semantic context.
        let _, catalog =
            structuralTypeSubstitutionCatalogWithWork checkWork builtins constantFailures body

        catalog.InternMissingApplications <- true
        let substitute = substituteWithCatalog checkWork catalog

        let applicationFacts () =
            catalog.InternedById.Values
            |> Seq.fold
                (fun facts application ->
                    checkWork ()
                    Map.add application.TypeId application facts)
                typeApplications

        let interfaceValueCall (value: MirValue) =
            match value.Kind with
            | MirInterfaceCall(receiver, interfaceId, slot, _, interfaceArguments)
            | MirInterfaceMethodAddress(receiver, interfaceId, slot, interfaceArguments) ->
                Some(receiver, interfaceId, slot, interfaceArguments)
            | _ -> None

        let terminatorCall terminator =
            match terminator with
            | Some(MirInterfaceInvoke(receiver, interfaceId, slot, _, _, _, interfaceArguments))
            | Some(MirInterfaceInvokeNoPanic(receiver, interfaceId, slot, _, _, interfaceArguments))
            | Some(MirInterfaceInvokePanic(receiver, interfaceId, slot, _, _, _, interfaceArguments))
            | Some(MirInterfaceInvokeFailurePanic(receiver, interfaceId, slot, _, _, _, _, interfaceArguments)) ->
                Some(receiver, interfaceId, slot, interfaceArguments)
            | _ -> None

        let collectInvokes subst (function': MirFunction) =
            // Method-generic slots are applications, not binding slot identities.
            // Preserve their substituted arguments when following a selected body;
            // otherwise nested dispatch loses W and its concrete implementation.
            let selected (receiver, interfaceId, slot, interfaceArguments) =
                selectInterfaceMethod interfaceMethods interfaceApplications slot
                |> Option.bind (fun ((owner, _, method'), arguments) ->
                    if owner = interfaceId && method'.Parameters.Length = arguments.Length then
                        Some(
                            substitute subst receiver,
                            interfaceId,
                            method'.FunctionId,
                            interfaceArguments |> List.map (substitute subst),
                            arguments |> List.map (substitute subst)
                        )
                    else
                        None)

            let rec collect (value: MirValue) =
                [ match interfaceValueCall value |> Option.bind selected with
                  | Some invoke -> yield invoke
                  | None -> ()
                  yield! MirValue.children value |> List.collect collect ]

            function'.Blocks
            |> List.collect (fun block ->
                (block.Instructions |> List.collect MirInstruction.values |> List.collect collect)
                @ (MirTerminator.blockValues block.Terminator |> List.collect collect)
                @ (match terminatorCall block.Terminator |> Option.bind selected with
                   | Some invoke -> [ invoke ]
                   | None -> []))

        let pending = Queue<TypeId * InterfaceId * FunctionId * TypeId list * TypeId list>()
        let seen = HashSet<TypeId * InterfaceId * FunctionId * TypeId list * TypeId list>()
        let opaqueSubjects = body.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

        let erasedSubjects = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let pendingFunctions = Queue<Map<TypeId, TypeId> * MirFunction>()
        let seenFunctions = HashSet<FunctionId * Map<TypeId, TypeId>>()

        let enqueueFunction subst (function': MirFunction) =
            if seenFunctions.Add(function'.FunctionId, subst) then
                pendingFunctions.Enqueue(subst, function')

        // Follow only applications reached from executable bodies. A generic
        // caller may call a concrete generic method directly, whose own body
        // dispatches through a slot. Looking only at the first caller misses
        // that slot; seeding every imported recipe reaches unused adapters.
        let drainFunctions () =
            while pendingFunctions.Count > 0 do
                checkWork ()
                let subst, function' = pendingFunctions.Dequeue()

                for invoke in collectInvokes subst function' do
                    pending.Enqueue invoke

                for target in functionFunctionTargets checkWork typeDefinitions Map.empty function' do
                    match Map.tryFind target interfaceApplications with
                    | Some application ->
                        match Map.tryFind application.TemplateFunctionId functionTemplates with
                        | Some template when
                            not (skipInternTemplate template)
                            && template.Parameters.Length = application.Arguments.Length
                            ->
                            let arguments = application.Arguments |> List.map (substitute subst)

                            if not (residualGeneric arguments) then
                                let selected =
                                    List.zip (template.Parameters |> List.map _.TypeId) arguments |> Map.ofList

                                enqueueFunction selected template.Function
                        | _ -> ()
                    | None -> ()

        for function' in body.Functions do
            if function'.ConcurrencyPrimitive.IsNone && function'.CompilerPrimitive.IsNone then
                enqueueFunction Map.empty function'

        drainFunctions ()

        while pending.Count > 0 do
            checkWork ()

            let subject, interfaceId, slot, interfaceArguments, methodArguments =
                pending.Dequeue()

            if
                residualGeneric (subject :: interfaceArguments @ methodArguments)
                || opaqueSubjects.Contains subject
                || erasedSubjects.Contains subject
                || not (seen.Add(subject, interfaceId, slot, interfaceArguments, methodArguments))
            then
                ()
            else
                match Map.tryFind interfaceId interfacesById with
                | Some interface' when interface'.Parameters.Length = interfaceArguments.Length ->
                    match
                        selectExactConformance
                            constructors
                            (applicationFacts ())
                            typeDefinitions
                            fixedArrays
                            conformances
                            subject
                            interface'.InterfaceId
                            interfaceArguments
                    with
                    | ExactConformance(conformance, bindings) ->
                        match conformance.MethodBindings |> List.tryFind (fun binding -> binding.Slot = slot) with
                        | Some binding ->
                            match Map.tryFind binding.Target functionTemplates with
                            | Some template when not (skipInternTemplate template) ->
                                let mapped typeId =
                                    Map.tryFind typeId bindings |> Option.defaultValue typeId

                                let conformanceArgs =
                                    conformance.Parameters |> List.map (fun parameter -> mapped parameter.TypeId)

                                let explicitArguments = conformanceArgs @ methodArguments

                                let internArgs =
                                    if template.Parameters.Length = explicitArguments.Length then
                                        Some explicitArguments
                                    elif binding.Kind = DefaultFulfillment then
                                        let ownerPrefix =
                                            substitute bindings conformance.TargetTypeId
                                            :: (conformance.InterfaceArguments |> List.map (substitute bindings))
                                            @ (conformance.AssociatedTypes |> List.map (substitute bindings))
                                            @ methodArguments

                                        if template.Parameters.Length = ownerPrefix.Length then
                                            Some ownerPrefix
                                        else
                                            None
                                    else
                                        None

                                match internArgs with
                                | Some arguments ->
                                    if intern catalog binding.Target arguments template then
                                        internedConformances.Add conformance.ConformanceId |> ignore

                                    let subst =
                                        List.zip (template.Parameters |> List.map _.TypeId) arguments |> Map.ofList

                                    enqueueFunction subst template.Function
                                    drainFunctions ()
                                | None -> ()
                            | _ -> ()
                        | _ -> ()
                    | _ -> ()
                | _ -> ()

        { body with
            Context = catalog.Context
            TypeApplications = body.TypeApplications @ List.ofSeq catalog.InternedById.Values
            Types = body.Types @ List.ofSeq catalog.InternedStructuralTypes
            FunctionApplications = body.FunctionApplications @ List.ofSeq extras },
        Set.ofSeq internedConformances

    /// The function targets application reachability follows from one body (calls,
    /// addresses, cleanups of its types, imported cleanups), over `typeDefinitions`.
    let internal reachabilityTargets checkWork (typeDefinitions: Map<TypeId, MirTypeDefinition>) (body: UncheckedMir) =
        let cleanupTargets =
            body.ImportedFunctions
            |> List.choose (fun function' ->
                if function'.IsCleanup then
                    function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                else
                    None)
            |> List.groupBy fst
            |> List.map (fun (owner, values) -> owner, List.map snd values)
            |> Map.ofList

        functionFunctionTargets checkWork typeDefinitions cleanupTargets

    /// The roots of application reachability (ReachableApplications): every target of a
    /// body's functions and templates, its concrete applications, the entry point and its
    /// failure reporter and cleanup, C exports, conformance method bindings, interface
    /// methods and imported take-failure dispositions. SemanticGeneric verification and
    /// instantiation share it, so instantiation materializes only the applications
    /// SemanticGeneric verified (PERF-VERIFY-001 T3.4(c)).
    let internal reachabilityRoots (targets: MirFunction -> FunctionId list) (body: UncheckedMir) =
        let originals = body.Functions @ (body.FunctionTemplates |> List.map _.Function)

        [ yield! originals |> List.collect targets
          yield!
              body.FunctionApplications
              |> List.filter _.Concrete
              |> List.map _.FunctionId
              |> Set.ofList
          yield! body.MainFunctionId |> Option.toList
          yield!
              body.EntryFailureReports
              |> Map.toList
              |> List.collect (fun (_, plan) -> Option.toList plan.Reporter @ Option.toList plan.Cleanup)
          yield! body.CExports |> List.map fst
          yield!
              body.Conformances
              |> List.collect _.MethodBindings
              |> List.collect (fun { Slot = slot; Target = target } -> [ slot; target ])
          yield! body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId
          yield!
              body.ImportedFunctions
              |> List.collect (fun function' ->
                  function'.TakeFailureDispositions
                  |> List.collect snd
                  |> List.choose (function
                      | Discharged target
                      | Committed target -> Some target
                      | _ -> None)) ]

    let internal materializeFunctionsWithWork
        (checkWork: unit -> unit)
        // The request's work transport when `checkWork` is its mir-work charge
        // (PERF-PARALLEL-001 T5.3): eligible applications may materialize speculatively
        // against private state forks at its job width. Other routes pass None.
        (dispatchWork: MirWork option)
        builtins
        (constantFailures: ResizeArray<Diagnostic>)
        concreteOnly
        (selection: MaterializationSelection)
        (precomputed: MaterializedApplications option)
        (body: UncheckedMir)
        =
        // A caller that already materialized this body's applications hands them over.
        // Their failures are replayed here, at the point where the former recomputation
        // added its own. For the verification and admission callers that recomputation
        // read the same body, builtins and `concreteOnly` with a fresh catalog and budget,
        // so it produced the same values and failures. The instantiation route is narrower
        // (see materializeExtendedFunctionsWithWork).
        let materialized =
            match precomputed with
            | Some materialized ->
                constantFailures.AddRange materialized.ConstantFailures
                materialized
            | None -> materializedApplicationsWithWork checkWork builtins constantFailures concreteOnly body

        let body = withMaterializedApplications materialized body

        let typeApplications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let typeApplicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateTypeId, application.Arguments), application)

        let functionTemplates =
            body.FunctionTemplates
            |> mapWithWork checkWork (fun template -> template.Function.FunctionId, template)

        let functionApplications =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application -> application.FunctionId, application)

        let functionApplicationsByKey =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateFunctionId, application.Arguments), application)

        // A cleanup that is neither a template nor an application is selected by its owner
        // type alone (the binder's storage cleanups, StorageBinding): substituting the owner
        // selects the owner's own cleanup, so a `use` discharge fact names the concrete target.
        let ownerCleanups =
            (body.Functions
             |> List.map (fun function' -> function'.FunctionId, function'.IsCleanup, function'.OwnerTypeId))
            @ (body.ImportedFunctions
               |> List.map (fun imported -> imported.FunctionId, imported.IsCleanup, imported.OwnerTypeId))
            |> List.choose (fun (functionId, isCleanup, owner) ->
                match owner with
                | Some owner when
                    isCleanup
                    && not (functionTemplates.ContainsKey functionId)
                    && not (functionApplications.ContainsKey functionId)
                    ->
                    Some(owner, functionId)
                | _ -> None)
            |> List.distinct

        let cleanupOwners =
            ownerCleanups |> List.map (fun (owner, cleanup) -> cleanup, owner) |> Map.ofList

        let cleanupsByOwner =
            ownerCleanups
            |> List.groupBy fst
            |> List.choose (fun (owner, candidates) ->
                match candidates with
                | [ _, cleanup ] -> Some(owner, cleanup)
                | _ -> None)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let fixedArraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun array -> (array.ElementTypeId, array.Length), array.TypeId)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let concreteTypes =
            body.Types
            |> mapWithWork checkWork (fun definition -> definition.TypeId, definition)

        let fieldOwners =
            seq {
                for definition in Seq.append body.Types (body.TypeTemplates |> Seq.map _.Definition) do
                    checkWork ()

                    for field in definition.Fields do
                        yield field.FieldId, definition.TypeId

                    for case in definition.Cases do
                        checkWork ()

                        for field in case.Fields do
                            yield field.FieldId, definition.TypeId

                for application in body.TypeApplications do
                    checkWork ()

                    for _, field in application.FieldIds do
                        yield field, application.TypeId
            }
            |> mapWithWork checkWork id

        let callables =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofSeq

        let callablesByKey =
            callables
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, contract) -> contract, typeId)

        let tuples =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofSeq

        let tuplesByKey =
            tuples
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, elements) -> elements, typeId)

        let substitutionCatalog =
            { (createSubstitutionCatalog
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
                  (body.Types
                   |> List.map (fun definition -> definition.TypeId, definition)
                   |> Map.ofList)) with
                InternMissingApplications = concreteOnly }

        let substituteType (state: FunctionMaterializationState) =
            substituteWithCatalog state.CheckWork state.Catalog

        let dispositionCopy typeId =
            isDispositionCopyTypeUnder builtins concreteTypes fixedArrays CopyBounds.concrete typeId

        // An application keeps the Take-failure rows its substituted parameters still need
        // under the body's Copy bound, the scope rows are verified under (IE-04).
        let rowDispositionCopy =
            isDispositionCopyTypeUnder builtins concreteTypes fixedArrays (MirFacts.copyBoundTypes body)

        let intrinsicCleanup typeId =
            match Map.tryFind typeId concreteTypes with
            | Some { Kind = MirList _ }
            | Some { Kind = MirOwnedArray _ } -> Some MirListDischargeRemaining
            | Some { Kind = MirSmallList _ } -> Some MirSmallListDischargeRemaining
            | Some { Kind = MirShared _ } -> Some MirSharedRelease
            | Some { Kind = MirWeak _ } -> Some MirWeakRelease
            | Some { Kind = MirSmallListIterator _ } -> Some MirSmallListDischargeRemaining
            | _ -> None

        let internedApplications = Dictionary<FunctionId * TypeId list, FunctionId>()
        let internedFailures = Dictionary<FunctionId, TypeId option>()

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let interfaceMethodsById =
            interfaceMethods |> Map.map (fun _ (_, _, method') -> method')

        let functionApplicationsById =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let collapseNever failure =
            match failure, Map.tryFind NeverType body.AuthenticatedTypes with
            | Some source, Some neverId when source = neverId -> None
            | _ -> failure

        for application in body.FunctionApplications do
            if application.Concrete then
                internedApplications[(application.TemplateFunctionId, application.Arguments)] <- application.FunctionId

        let pendingApplications = Queue<MirFunctionApplication>()

        let initialIdentity =
            let functionIds =
                [ yield 0
                  yield!
                      body.Functions
                      |> List.map (fun function' -> FunctionId.value function'.FunctionId)
                  yield!
                      body.FunctionTemplates
                      |> List.map (fun template -> FunctionId.value template.Function.FunctionId)
                  yield!
                      body.FunctionApplications
                      |> List.map (fun application -> FunctionId.value application.FunctionId)
                  yield!
                      body.ImportedFunctions
                      |> List.map (fun imported -> FunctionId.value imported.FunctionId) ]

            let bodyIds =
                [ yield 0
                  yield! body.Functions |> List.map (fun function' -> BodyId.value function'.BodyId)
                  yield!
                      body.FunctionTemplates
                      |> List.map (fun template -> BodyId.value template.Function.BodyId)
                  yield!
                      body.FunctionApplications
                      |> List.map (fun application -> BodyId.value application.BodyId) ]

            List.max functionIds + 1, List.max bodyIds + 1

        // The serial materialization state (T5.3): the canonical owner of every identity
        // this materialization allocates, in the schedule's demand order.
        let serialState: FunctionMaterializationState =
            { Catalog = substitutionCatalog
              InternedApplications = internedApplications
              InternedFailures = internedFailures
              PendingApplications = pendingApplications
              NextIdentity = initialIdentity
              CheckWork = checkWork }

        let internConcreteApplication
            (state: FunctionMaterializationState)
            templateId
            arguments
            (template: MirFunctionTemplate)
            =
            match state.InternedApplications.TryGetValue((templateId, arguments)) with
            | true, functionId -> functionId
            | false, _ ->
                let functionId = FunctionId.create (fst state.NextIdentity)
                let bodyId = BodyId.create (snd state.NextIdentity)
                state.NextIdentity <- fst state.NextIdentity + 1, snd state.NextIdentity + 1
                state.InternedApplications[(templateId, arguments)] <- functionId

                let substitution =
                    List.zip template.Parameters arguments
                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                    |> Map.ofList

                state.InternedFailures[functionId] <-
                    collapseNever (template.Function.FailureType |> Option.map (substituteType state substitution))

                state.PendingApplications.Enqueue(
                    concreteFunctionApplication state.Catalog functionId bodyId templateId arguments template
                )

                functionId

        let residualGeneric arguments =
            arguments
            |> List.exists (fun argument ->
                functionTemplates
                |> Map.exists (fun _ template ->
                    template.Parameters
                    |> List.exists (fun parameter -> parameter.TypeId = argument))
                || body.TypeTemplates
                   |> List.exists (fun template ->
                       template.Parameters
                       |> List.exists (fun parameter -> parameter.TypeId = argument))
                || body.Conformances
                   |> List.exists (fun conformance ->
                       conformance.Parameters
                       |> List.exists (fun parameter -> parameter.TypeId = argument)))

        let specializedApplication (state: FunctionMaterializationState) templateId arguments template functionId =
            match state.InternedApplications.TryGetValue((templateId, arguments)) with
            | true, interned -> interned
            | false, _ ->
                match
                    functionApplicationsByKey
                    |> Map.tryFind (templateId, arguments)
                    |> Option.filter (fun application -> not concreteOnly || application.Concrete)
                with
                | Some application -> application.FunctionId
                | None ->
                    if concreteOnly && not (residualGeneric arguments) then
                        internConcreteApplication state templateId arguments template
                    else
                        functionId

        let substituteFunction (state: FunctionMaterializationState) substitution functionId =
            match Map.tryFind functionId functionApplications with
            | None ->
                match Map.tryFind functionId functionTemplates with
                | Some template ->
                    let arguments =
                        template.Parameters
                        |> List.map (fun parameter -> substituteType state substitution parameter.TypeId)

                    specializedApplication state functionId arguments template functionId
                | None when cleanupOwners.ContainsKey functionId ->
                    Map.tryFind (substituteType state substitution cleanupOwners[functionId]) cleanupsByOwner
                    |> Option.defaultValue functionId
                | None ->
                    functionApplicationsByKey
                    |> Map.toSeq
                    |> Seq.choose (fun ((template, _), application) ->
                        state.CheckWork()

                        if template = functionId && application.Concrete then
                            Some application.FunctionId
                        else
                            None)
                    |> Seq.distinct
                    |> Seq.tryExactlyOne
                    |> Option.defaultValue functionId
            | Some application ->
                let arguments =
                    application.Arguments |> List.map (substituteType state substitution)

                match Map.tryFind application.TemplateFunctionId functionTemplates with
                | Some template ->
                    specializedApplication state application.TemplateFunctionId arguments template functionId
                | None ->
                    functionApplicationsByKey
                    |> Map.tryFind (application.TemplateFunctionId, arguments)
                    |> Option.filter (fun candidate -> not concreteOnly || candidate.Concrete)
                    |> Option.map _.FunctionId
                    |> Option.defaultValue functionId

        let rec substituteField (state: FunctionMaterializationState) originalOwner replacementOwner fieldId =
            match
                tryCatalogApplication state.Catalog originalOwner, tryCatalogApplication state.Catalog replacementOwner
            with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteField state original.Arguments.Head replacement.Arguments.Head fieldId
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

        let rec substituteCase (state: FunctionMaterializationState) originalOwner replacementOwner caseId =
            match
                tryCatalogApplication state.Catalog originalOwner, tryCatalogApplication state.Catalog replacementOwner
            with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteCase state original.Arguments.Head replacement.Arguments.Head caseId
            | Some original, Some replacement ->
                original.CaseIds
                |> List.tryFind (snd >> (=) caseId)
                |> Option.bind (fun (templateCase, _) -> replacement.CaseIds |> List.tryFind (fst >> (=) templateCase))
                |> Option.map snd
                |> Option.defaultValue caseId
            | _ -> caseId

        let tryMaterialize (state: FunctionMaterializationState) (application: MirFunctionApplication) =
            let checkWork = state.CheckWork
            let substitutionCatalog = state.Catalog
            let constantFailures = state.Catalog.ConstantFailures
            let substituteType = substituteType state
            let substituteFunction = substituteFunction state
            let substituteField = substituteField state
            let substituteCase = substituteCase state
            let internedFailures = state.InternedFailures
            checkWork ()

            functionTemplates
            |> Map.tryFind application.TemplateFunctionId
            |> Option.bind (fun template ->
                if application.Arguments.Length <> template.Parameters.Length then
                    None
                else
                    let directSubstitution =
                        Seq.zip template.Parameters application.Arguments
                        |> mapWithWork checkWork (fun (parameter, argument) -> parameter.TypeId, argument)

                    let internMissing = substitutionCatalog.InternMissingApplications
                    substitutionCatalog.InternMissingApplications <- false

                    let structuralSubstitution =
                        body.TypeApplications
                        |> List.fold
                            (fun substitution typeApplication ->
                                let replacement = substituteType directSubstitution typeApplication.TypeId

                                if replacement = typeApplication.TypeId then
                                    substitution
                                else
                                    Map.add typeApplication.TypeId replacement substitution)
                            directSubstitution

                    substitutionCatalog.InternMissingApplications <- internMissing

                    let substitution =
                        template.Constraints
                        |> List.fold
                            (fun substitution constraint' ->
                                match Map.tryFind constraint'.InterfaceId substitutionCatalog.Interfaces with
                                | Some interface' ->
                                    let arguments =
                                        substituteType directSubstitution constraint'.Subject
                                        :: (constraint'.Arguments |> List.map (substituteType directSubstitution))

                                    let genericArguments =
                                        interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)

                                    interface'.AssociatedTypes
                                    |> List.mapi (fun index (slot, _) -> slot, index)
                                    |> List.fold
                                        (fun substitution (slot, index) ->
                                            let specialized =
                                                match arguments with
                                                | subject :: interfaceArguments ->
                                                    match
                                                        selectExactConformance
                                                            constructors
                                                            typeApplications
                                                            concreteTypes
                                                            fixedArrays
                                                            substitutionCatalog.Conformances
                                                            subject
                                                            interface'.InterfaceId
                                                            interfaceArguments
                                                    with
                                                    | ExactConformance(conformance, bindings) ->
                                                        conformance.AssociatedTypes
                                                        |> List.tryItem index
                                                        |> Option.map (substituteType bindings)
                                                    | _ -> None
                                                | _ -> None
                                                |> Option.orElseWith (fun () ->
                                                    tryCatalogApplicationKey substitutionCatalog (slot, arguments)
                                                    |> Option.map _.TypeId)

                                            match specialized with
                                            | None -> substitution
                                            | Some associated ->
                                                let substitution = Map.add slot associated substitution

                                                match
                                                    tryCatalogApplicationKey
                                                        substitutionCatalog
                                                        (slot, genericArguments)
                                                with
                                                | Some generic when generic.TypeId <> associated ->
                                                    Map.add generic.TypeId associated substitution
                                                | _ -> substitution)
                                        substitution
                                | None -> substitution)
                            structuralSubstitution

                    let locals = application.LocalIds |> mapWithWork checkWork id

                    let snapshotAliases =
                        template.Function.Blocks
                        |> instructionsWithWork checkWork
                        |> Seq.choose (function
                            | MirSnapshotLocal(destination, ({ Kind = MirLoadLocal source } as operand)) when
                                application.Concrete
                                && not (dispositionCopy (substituteType substitution operand.Type))
                                ->
                                Some(destination, source)
                            | _ -> None)
                        |> Map.ofSeq

                    let rec alias visiting localId =
                        checkWork ()

                        match Map.tryFind localId snapshotAliases with
                        | Some source when not (Set.contains localId visiting) ->
                            alias (Set.add localId visiting) source
                        | _ -> localId

                    let local localId =
                        MirApplicationLocals.copyOf application.FunctionId locals localId

                    let rollbackPlace (place: MirRollbackPlace) : MirRollbackPlace =
                        { Root = local place.Root
                          FieldPath =
                            place.FieldPath
                            |> List.map (fun (owner, fieldId) ->
                                checkWork ()
                                let replacement = substituteType substitution owner
                                replacement, substituteField owner replacement fieldId)
                          Type = substituteType substitution place.Type }

                    let rec value (input: MirValue) =
                        checkWork ()
                        let replacementType = substituteType substitution input.Type

                        let setMember owner caseId =
                            Map.tryFind owner concreteTypes
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | MirFailureSet _ ->
                                    definition.Cases
                                    |> List.tryFind (fun case -> case.CaseId = caseId)
                                    |> Option.bind (fun case -> case.Fields |> List.tryExactlyOne)
                                    |> Option.map (fun field -> substituteType substitution field.Type)
                                | _ -> None)

                        let memberCase owner member' =
                            Map.tryFind owner concreteTypes
                            |> Option.orElseWith (fun () ->
                                substitutionCatalog.InternedStructuralTypes
                                |> Seq.tryFind (fun definition -> definition.TypeId = owner))
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | MirFailureSet _ ->
                                    definition.Cases
                                    |> List.tryFind (fun case -> case.Fields |> List.map _.Type = [ member' ])
                                | _ -> None)

                        // A member that this application substitutes by a whole set has no case
                        // of its own after flattening; its operations become set casts/tests.
                        let failureSetMembers typeId =
                            Map.tryFind typeId concreteTypes
                            |> Option.orElseWith (fun () ->
                                substitutionCatalog.InternedStructuralTypes
                                |> Seq.tryFind (fun definition -> definition.TypeId = typeId))
                            |> Option.bind (fun definition ->
                                match definition.Kind with
                                | MirFailureSet members -> Some members
                                | _ -> None)

                        let kind =
                            match input.Kind with
                            | MirScalarConstantRecipe term ->
                                match normalizeConstant substitutionCatalog substitution term with
                                | Ok { Expression = ScalarValue literal } ->
                                    match literal with
                                    | ScalarInt32 number -> MirInt32Constant number
                                    | ScalarFloatBits number -> MirFloatConstant number
                                    | ScalarInt64 number -> MirInt64Constant number
                                    | ScalarUnsigned number -> MirUnsignedConstant number
                                    | ScalarBoolean flag -> MirBooleanConstant flag
                                | Ok normalized ->
                                    if concreteOnly then
                                        addConstantFailure
                                            constantFailures
                                            "associated constant remains unresolved in executable materialization"

                                    MirScalarConstantRecipe normalized
                                | Error problem ->
                                    constantFailures.Add problem
                                    MirScalarConstantRecipe term
                            | MirConstantParameter parameter ->
                                // A forwarded argument can itself be a dependent recipe.
                                // Normalize that recipe instead of treating its identity as
                                // a newly owned parameter of the instantiated function.
                                let term =
                                    { ValueType = input.Type
                                      Expression = ScalarParameter parameter }

                                match normalizeConstant substitutionCatalog substitution term with
                                | Ok { Expression = ScalarValue literal } ->
                                    match literal with
                                    | ScalarInt32 number -> MirInt32Constant number
                                    | ScalarFloatBits number -> MirFloatConstant number
                                    | ScalarInt64 number -> MirInt64Constant number
                                    | ScalarUnsigned number -> MirUnsignedConstant number
                                    | ScalarBoolean flag -> MirBooleanConstant flag
                                | Ok normalized ->
                                    if concreteOnly then
                                        addConstantFailure
                                            constantFailures
                                            "constant parameter remains unresolved in executable materialization"

                                    match normalized.Expression with
                                    | ScalarParameter identity -> MirConstantParameter identity
                                    | _ -> MirScalarConstantRecipe normalized
                                | Error problem ->
                                    constantFailures.Add problem
                                    MirConstantParameter parameter
                            | MirLoadLocal localId -> MirLoadLocal(local (alias Set.empty localId))
                            | MirFunctionAddress target -> MirFunctionAddress(substituteFunction substitution target)
                            | MirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                                // Keep the interface method identity. A specialized
                                // application of the same slot is not a distinct method.
                                MirInterfaceMethodAddress(
                                    substituteType substitution subject,
                                    interfaceId,
                                    interfaceMethodSlot interfaceMethodsById functionApplicationsById target,
                                    List.map (substituteType substitution) arguments
                                )
                            | MirTransfer(retires, disarm, transferred) ->
                                let replaced: MirValue = value transferred

                                match transferred.Kind, replaced.Kind with
                                // A member projection that became a set cast already moves
                                // (or copies) its owner into a fresh value.
                                | MirCasePayload _, MirUnary(MirFailureSetCast, operand) ->
                                    match operand.Kind with
                                    | MirTransfer _ -> replaced.Kind
                                    | _ when dispositionCopy operand.Type -> replaced.Kind
                                    | _ ->
                                        MirUnary(
                                            MirFailureSetCast,
                                            { Kind = MirTransfer(retires, disarm, operand)
                                              Type = operand.Type }
                                        )
                                | _ -> MirTransfer(retires, disarm, replaced)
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
                                            checkWork ()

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
                                                        checkWork ()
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
                                                        checkWork ()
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
                                            checkWork ()
                                            field capture, substituteType substitution typeId) }

                                MirClosedThunk(
                                    substituteFunction substitution functionId,
                                    captures
                                    |> List.map (fun (field, capture) ->
                                        checkWork ()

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
                                let subject = substituteType substitution subject

                                let interfaceArguments =
                                    interfaceArguments |> List.map (substituteType substitution)

                                let arguments = arguments |> List.map value

                                match
                                    Map.tryFind FromProtocol body.AuthenticatedProtocols, interfaceArguments, arguments
                                with
                                | Some fromId, [ source ], [ argument ] when interfaceId = fromId && source = subject ->
                                    match argument.Kind with
                                    | MirPass(_, _, _, _, passed) -> passed.Kind
                                    | kind -> kind
                                | _ ->
                                    MirInterfaceCall(
                                        subject,
                                        interfaceId,
                                        substituteFunction substitution functionId,
                                        arguments,
                                        interfaceArguments
                                    )
                            | MirUnary(MirRetainedCallbackFinish target, operand) ->
                                MirUnary(
                                    MirRetainedCallbackFinish(substituteFunction substitution target),
                                    value operand
                                )
                            | MirUnary(MirProcessArgumentCount target, operand) ->
                                MirUnary(
                                    MirProcessArgumentCount(substituteFunction substitution target),
                                    value operand
                                )
                            | MirUnary(MirProcessArgument target, operand) ->
                                MirUnary(MirProcessArgument(substituteFunction substitution target), value operand)
                            | MirUnary(MirFailureSetTest members, operand) ->
                                let operand = value operand

                                let selected =
                                    members
                                    |> List.collect (fun member' ->
                                        let member' = substituteType substitution member'
                                        failureSetMembers member' |> Option.defaultValue [ member' ])

                                match failureSetMembers operand.Type with
                                | Some owned ->
                                    MirUnary(
                                        MirFailureSetTest(
                                            owned |> List.filter (fun member' -> List.contains member' selected)
                                        ),
                                        operand
                                    )
                                | None -> MirBooleanConstant(List.contains operand.Type selected)
                            | MirUnary(MirFailureSetCast, operand) ->
                                let operand = value operand

                                if operand.Type = replacementType then
                                    operand.Kind
                                else
                                    MirUnary(MirFailureSetCast, operand)
                            | MirUnary(operation, operand) -> MirUnary(operation, value operand)
                            | MirBinary(left, MirScopeSpawn target, right) ->
                                MirBinary(
                                    value left,
                                    MirScopeSpawn(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, MirRetainedCallbackStart target, right) ->
                                MirBinary(
                                    value left,
                                    MirRetainedCallbackStart(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, MirStructuredChildStart target, right) ->
                                MirBinary(
                                    value left,
                                    MirStructuredChildStart(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, operation, right) -> MirBinary(value left, operation, value right)
                            | MirAtomicOperation(operation, plan, arguments) ->
                                MirAtomicOperation(operation, plan, arguments |> List.map value)
                            | MirFloatOperation(operation, arguments) ->
                                MirFloatOperation(operation, arguments |> List.map value)
                            | MirIntegerNamed(operation, arguments) ->
                                MirIntegerNamed(operation, arguments |> List.map value)
                            | MirStructuredCallbackScope(target, arguments) ->
                                MirStructuredCallbackScope(
                                    substituteFunction substitution target,
                                    arguments |> List.map value
                                )
                            | MirProduct(typeId, fields) ->
                                let owner = substituteType substitution typeId

                                MirProduct(
                                    owner,
                                    fields
                                    |> List.map (fun (fieldId, fieldValue) ->
                                        checkWork ()
                                        substituteField typeId owner fieldId, value fieldValue)
                                )
                            | MirFixedArrayValue values -> MirFixedArrayValue(values |> List.map value)
                            | MirFixedArrayRepeat(item, length) ->
                                let owner = substituteType substitution input.Type

                                match Map.tryFind owner fixedArrays with
                                | Some array -> MirFixedArrayRepeat(value item, array.Length)
                                | None ->
                                    addConstantFailure
                                        constantFailures
                                        "repeat materialization has no normalized array type"

                                    MirFixedArrayRepeat(value item, length)
                            | MirScratchAllocator(localId, capacity) ->
                                let capacity =
                                    match capacity with
                                    | KnownExtent _ -> capacity
                                    | DependentExtent identity ->
                                        extentIdentity substitutionCatalog (substituteType substitution identity)

                                MirScratchAllocator(local localId, capacity)
                            | MirField(receiver, fieldId) ->
                                let replacement = value receiver
                                MirField(replacement, substituteField receiver.Type replacement.Type fieldId)
                            | MirSumCase(typeId, caseId, payload) ->
                                let owner = substituteType substitution typeId
                                let payload = payload |> List.map value

                                match setMember typeId caseId with
                                | Some member' ->
                                    match memberCase owner member', payload with
                                    | Some case, _ -> MirSumCase(owner, case.CaseId, payload)
                                    | None, [ payload ] when member' = owner -> payload.Kind
                                    | None, [ payload ] when (failureSetMembers member').IsSome ->
                                        MirUnary(MirFailureSetCast, payload)
                                    | _ -> MirSumCase(owner, caseId, payload)
                                | None -> MirSumCase(owner, substituteCase typeId owner caseId, payload)
                            | MirCaseTest(receiver, caseId) ->
                                let replacement = value receiver

                                match setMember receiver.Type caseId with
                                | Some member' ->
                                    match memberCase replacement.Type member', failureSetMembers member' with
                                    | Some case, _ -> MirCaseTest(replacement, case.CaseId)
                                    | None, Some members when member' <> replacement.Type ->
                                        MirUnary(MirFailureSetTest members, replacement)
                                    | None, _ -> MirBooleanConstant(member' = replacement.Type)
                                | None ->
                                    MirCaseTest(replacement, substituteCase receiver.Type replacement.Type caseId)
                            | MirCasePayload(receiver, caseId, fieldId, consuming) ->
                                let replacement = value receiver

                                match setMember receiver.Type caseId with
                                | Some member' ->
                                    match memberCase replacement.Type member' with
                                    | Some case ->
                                        MirCasePayload(replacement, case.CaseId, case.Fields.Head.FieldId, consuming)
                                    | None when member' <> replacement.Type && (failureSetMembers member').IsSome ->
                                        if consuming && not (dispositionCopy replacement.Type) then
                                            MirUnary(
                                                MirFailureSetCast,
                                                { Kind = MirTransfer(true, None, replacement)
                                                  Type = replacement.Type }
                                            )
                                        else
                                            MirUnary(MirFailureSetCast, replacement)
                                    | None when member' = replacement.Type ->
                                        if consuming && not (dispositionCopy replacement.Type) then
                                            MirTransfer(true, None, replacement)
                                        else
                                            replacement.Kind
                                    | None -> MirCasePayload(replacement, caseId, fieldId, consuming)
                                | None ->
                                    MirCasePayload(
                                        replacement,
                                        substituteCase receiver.Type replacement.Type caseId,
                                        substituteField receiver.Type replacement.Type fieldId,
                                        consuming
                                    )
                            | MirOpaquePack(implementer, packed) ->
                                MirOpaquePack(substituteType substitution implementer, value packed)
                            | MirErasedPack(implementer, interfaceId, packed) ->
                                MirErasedPack(substituteType substitution implementer, interfaceId, value packed)
                            | MirAwait awaited -> MirAwait(value awaited)
                            | constant -> constant

                        { Kind = kind; Type = replacementType }

                    // A failure set that this application normalizes to one member has no
                    // aggregate left: its member payload projection became the whole owner
                    // (copied or transferred), so the owner's retirement marker is dropped.
                    let collapsedSetRetirement item =
                        match item with
                        | MirRetireLocal(_, typeId) ->
                            match Map.tryFind typeId concreteTypes |> Option.map _.Kind with
                            | Some(MirFailureSet members) ->
                                let replacement = substituteType substitution typeId

                                members
                                |> List.exists (fun member' -> substituteType substitution member' = replacement)
                            | _ -> false
                        | _ -> false

                    // A member projection that became a narrowing set cast moves the whole
                    // owner, so that owner's later retirement marker in the block is dropped.
                    let castRetiredOwners (instructions: MirInstruction list) =
                        let moved = HashSet<LocalId>()

                        instructions
                        |> List.filter (fun item ->
                            match item with
                            | MirRetireLocal(local, _) when moved.Contains local -> false
                            | _ ->
                                let rec values (value: MirValue) =
                                    value :: (MirValue.children value |> List.collect values)

                                MirInstruction.values item
                                |> List.collect values
                                |> List.iter (fun nested ->
                                    match nested.Kind with
                                    | MirUnary(MirFailureSetCast,
                                               ({ Kind = MirTransfer(true, _, { Kind = MirLoadLocal local }) } | { Kind = MirLoadLocal local })) ->
                                        moved.Add local |> ignore
                                    | _ -> ())

                                true)

                    let instruction =
                        let cleanupAction =
                            function
                            | MirDeferredThunk(target, captures) ->
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        checkWork ()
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
                        | MirDeclareLocal(localId, _, _) when snapshotAliases.ContainsKey localId ->
                            MirEvaluate
                                { Kind = MirUnitConstant
                                  Type = builtins.Unit }
                        | MirDeclareLocal(localId, mutable', typeId) ->
                            MirDeclareLocal(local localId, mutable', substituteType substitution typeId)
                        | MirSnapshotLocal(localId, _) when snapshotAliases.ContainsKey localId ->
                            MirEvaluate
                                { Kind = MirUnitConstant
                                  Type = builtins.Unit }
                        | MirSnapshotLocal(localId, stored) ->
                            let stored = value stored
                            MirSnapshotLocal(local localId, stored)
                        | MirInitializeLocal(localId, stored) -> MirInitializeLocal(local localId, value stored)
                        | MirStoreLocal(localId, stored) -> MirStoreLocal(local localId, value stored)
                        | MirStoreField(localId, path, stored) ->
                            MirStoreField(
                                local localId,
                                path
                                |> List.map (fun (owner, field) ->
                                    checkWork ()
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
                                        checkWork ()
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            )
                        | MirRegisterCleanup(cleanupId, MirStaticCleanup(owner, ownerType, target)) ->
                            let ownerType = substituteType substitution ownerType

                            let action =
                                intrinsicCleanup ownerType
                                |> Option.map (fun operation -> MirIntrinsicCleanup(local owner, ownerType, operation))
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
                        | MirStorageDead localId -> MirStorageDead(local localId)
                        | MirReserveArgument(window, reserved) -> MirReserveArgument(window, value reserved)
                        | MirReleaseArgument _ as release -> release
                        | MirStorageReclaim place ->
                            MirStorageReclaim
                                { Root = local place.Root
                                  FieldPath =
                                    place.FieldPath
                                    |> List.map (fun (owner, field) ->
                                        let replacement = substituteType substitution owner
                                        replacement, substituteField owner replacement field)
                                  Type = substituteType substitution place.Type }
                        | MirCancellationSnapshot(kind, origins, actions, reclaimOrigins, reclaims) ->
                            MirCancellationSnapshot(
                                kind,
                                origins
                                |> List.map (fun (origin, action) ->
                                    checkWork ()

                                    (match origin with
                                     | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                     | MirCanonicalLocalCleanup(localId, typeId) ->
                                         MirCanonicalLocalCleanup(local localId, substituteType substitution typeId)
                                     | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                         MirCanonicalFieldCleanup(fieldId, substituteType substitution typeId)
                                     | MirCanonicalPlaceCleanup place -> MirCanonicalPlaceCleanup(rollbackPlace place)),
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
                                        checkWork ()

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

                    let orphanedFailureBlocks = ResizeArray<BlockId>()

                    let orphanFailure failure panic =
                        if failure <> panic then
                            orphanedFailureBlocks.Add failure

                    let terminator =
                        let calleeFailure functionId =
                            match internedFailures.TryGetValue functionId with
                            | true, failure -> Some failure
                            | false, _ ->
                                match Map.tryFind functionId functionApplications with
                                | Some application ->
                                    Map.tryFind application.TemplateFunctionId functionTemplates
                                    |> Option.map (fun template ->
                                        let substitution =
                                            List.zip template.Parameters application.Arguments
                                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                            |> Map.ofList

                                        collapseNever (
                                            template.Function.FailureType |> Option.map (substituteType substitution)
                                        ))
                                | None ->
                                    body.Functions
                                    |> List.tryFind (fun function' -> function'.FunctionId = functionId)
                                    |> Option.map (fun function' -> collapseNever function'.FailureType)

                        let neverType = Map.tryFind NeverType body.AuthenticatedTypes

                        let collapsedInterfaceFailure
                            (subject: TypeId)
                            (interfaceId: InterfaceId)
                            (slot: FunctionId)
                            (arguments: MirValue list)
                            (interfaceArguments: TypeId list)
                            : TypeId option =
                            match selectInterfaceMethod interfaceMethods functionApplications slot with
                            | Some((owner, interface', method'), methodArguments) when owner = interfaceId ->
                                let methodArguments = methodArguments |> List.map (substituteType substitution)

                                match
                                    interfaceCallContract
                                        substituteType
                                        typeApplications
                                        interface'
                                        method'
                                        methodArguments
                                        interfaceArguments
                                        subject
                                        (arguments |> List.map _.Type)
                                with
                                | Some contract -> specializedInterfaceFailure neverType method' contract
                                | None ->
                                    let ifaceSubstitution = substitution |> Map.add interface'.SelfTypeId subject

                                    specializedInterfaceFailure neverType method' (substituteType ifaceSubstitution)
                            | _ -> Some builtins.I32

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
                            let target = substituteFunction substitution target
                            let arguments = arguments |> List.map value

                            match calleeFailure target with
                            | Some None ->
                                orphanFailure failure panic
                                MirInvokePanic(target, arguments, success, panic)
                            | _ -> MirInvokeFailurePanic(target, arguments, success, failure, panic)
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
                                substituteFunction substitution target,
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
                                substituteFunction substitution target,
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
                                substituteFunction substitution target,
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
                            let subject = substituteType substitution subject
                            let target = substituteFunction substitution target
                            let arguments = arguments |> List.map value

                            let interfaceArguments =
                                interfaceArguments |> List.map (substituteType substitution)

                            match
                                collapsedInterfaceFailure subject interfaceId target arguments interfaceArguments
                            with
                            | None ->
                                orphanFailure failure panic

                                MirInterfaceInvokePanic(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    success,
                                    panic,
                                    interfaceArguments
                                )
                            | Some _ ->
                                MirInterfaceInvokeFailurePanic(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    success,
                                    failure,
                                    panic,
                                    interfaceArguments
                                )
                        | MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization) ->
                            MirBoxCreate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure,
                                initialization
                                |> Option.map (fun plan ->
                                    { plan with
                                        Initializer = substituteFunction substitution plan.Initializer })
                            )
                        | MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization) ->
                            MirSystemBoxAllocate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure,
                                initialization
                                |> Option.map (fun plan ->
                                    { plan with
                                        Initializer = substituteFunction substitution plan.Initializer })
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
                        | MirCheckedBinaryFailure(left,
                                                  operation,
                                                  right,
                                                  resultType,
                                                  failureType,
                                                  outOfBounds,
                                                  duplicate,
                                                  success,
                                                  failure,
                                                  bounds,
                                                  distinct) ->
                            let mappedFailureType = substituteType substitution failureType

                            MirCheckedBinaryFailure(
                                value left,
                                operation,
                                value right,
                                substituteType substitution resultType,
                                mappedFailureType,
                                substituteCase failureType mappedFailureType outOfBounds,
                                substituteCase failureType mappedFailureType duplicate,
                                success,
                                failure,
                                bounds |> Option.map value,
                                distinct |> Option.map value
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
                            let callable = value callable
                            let arguments = arguments |> List.map value

                            let contract =
                                match Map.tryFind callable.Type concreteTypes with
                                | Some { Kind = MirCallable value } -> Some value
                                | _ ->
                                    match substitutionCatalog.InternedCallablesById.TryGetValue callable.Type with
                                    | true, value -> Some value
                                    | _ -> Map.tryFind callable.Type substitutionCatalog.Callables

                            let failure =
                                match contract with
                                | Some { FailureType = None } ->
                                    failure
                                    |> Option.iter (fun block ->
                                        match panic with
                                        | Some panic when panic = block -> ()
                                        | _ -> orphanedFailureBlocks.Add block)

                                    None
                                | _ -> failure

                            let panic =
                                match contract with
                                | Some { NoPanic = true } -> None
                                | _ -> panic

                            MirCallableInvoke(callable, arguments, success, failure, panic)
                        | MirBranch(condition, yes, no) ->
                            let condition = value condition

                            match condition.Kind with
                            | MirBooleanConstant selected ->
                                orphanedFailureBlocks.Add(if selected then no else yes)
                                MirGoto(if selected then yes else no)
                            | _ -> MirBranch(condition, yes, no)
                        | other -> other

                    let runtimeHostRoles =
                        template.Function.RuntimeHostRoles
                        |> Option.map (fun roles ->
                            let configType = substituteType substitution roles.ConfigType

                            let configRepresentationType =
                                substituteType substitution roles.ConfigRepresentationType

                            let runErrorType = substituteType substitution roles.RunErrorType
                            let capacityErrorType = substituteType substitution roles.CapacityErrorType

                            { ConfigType = configType
                              ConfigRepresentationType = configRepresentationType
                              ConfigRepresentationField =
                                substituteField roles.ConfigType configType roles.ConfigRepresentationField
                              WorkerCountField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.WorkerCountField
                              QueueCapacityField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.QueueCapacityField
                              FrameCapacityField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.FrameCapacityField
                              FrameBytesField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.FrameBytesField
                              RunErrorType = runErrorType
                              StartErrorCase = substituteCase roles.RunErrorType runErrorType roles.StartErrorCase
                              StartErrorField = substituteField roles.RunErrorType runErrorType roles.StartErrorField
                              BodyErrorCase = substituteCase roles.RunErrorType runErrorType roles.BodyErrorCase
                              BodyErrorField = substituteField roles.RunErrorType runErrorType roles.BodyErrorField
                              CapacityErrorCase =
                                substituteCase roles.RunErrorType runErrorType roles.CapacityErrorCase
                              CapacityErrorField =
                                substituteField roles.RunErrorType runErrorType roles.CapacityErrorField
                              PanicErrorCase = substituteCase roles.RunErrorType runErrorType roles.PanicErrorCase
                              PanicErrorField = substituteField roles.RunErrorType runErrorType roles.PanicErrorField
                              CapacityErrorType = capacityErrorType
                              FrameSlotsExhaustedCase =
                                substituteCase roles.CapacityErrorType capacityErrorType roles.FrameSlotsExhaustedCase
                              FrameTooLargeCase =
                                substituteCase roles.CapacityErrorType capacityErrorType roles.FrameTooLargeCase })

                    // The instance's access summary (AccessSummary.instantiate): each Look
                    // parameter is a directly held write token when its substituted type
                    // is an application of MutView or MutableSpan.
                    let instanceParameters =
                        template.Function.Parameters
                        |> List.map (fun parameter -> parameter.Mode, substituteType substitution parameter.Type)

                    let lookWriteToken (target: BoundaryPlace) =
                        let offset = if template.Function.HasReceiver then 1 else 0

                        match target.Root with
                        | ReceiverRoot when template.Function.HasReceiver -> List.tryHead instanceParameters
                        | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) instanceParameters
                        | _ -> None
                        |> Option.bind (fun (mode, typeId) ->
                            match mode with
                            | Look ->
                                tryCatalogApplication substitutionCatalog typeId
                                |> Option.exists (fun instance ->
                                    instance.TemplateTypeId = builtins.MutView
                                    || instance.TemplateTypeId = builtins.MutableSpan)
                                |> Some
                            | Change
                            | Take -> None)

                    let materialized: MirFunction =
                        { FunctionId = application.FunctionId
                          StableKey = application.StableKey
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
                          RuntimeHostRoles = runtimeHostRoles
                          RuntimeLinkRole = template.Function.RuntimeLinkRole
                          Execution = template.Function.Execution
                          PublishedExecution = template.Function.PublishedExecution
                          // An instantiation is the instantiating package's own code.
                          PublishedPanic = false
                          AwaitPlan = []
                          ExitSpills = []
                          Relations = application.Relations
                          AccessSummary = AccessSummary.instantiate lookWriteToken template.Function.AccessSummary
                          Parameters =
                            template.Function.Parameters
                            |> List.map (fun parameter ->
                                checkWork ()

                                { LocalId = local parameter.LocalId
                                  Role = parameter.Role
                                  Mode = parameter.Mode
                                  Type = substituteType substitution parameter.Type })
                          TakeRetentions =
                            template.Function.TakeRetentions
                            |> List.filter (fun (index, _) ->
                                template.Function.Parameters
                                |> List.tryItem index
                                |> Option.exists (fun parameter ->
                                    parameter.Mode = Take
                                    && not (rowDispositionCopy (substituteType substitution parameter.Type))))
                          TakeFailureDispositions =
                            template.Function.TakeFailureDispositions
                            |> List.filter (fun (index, _) ->
                                template.Function.Parameters
                                |> List.tryItem index
                                |> Option.exists (fun parameter ->
                                    parameter.Mode = Take
                                    && not (rowDispositionCopy (substituteType substitution parameter.Type))))
                            |> List.map (fun (index, dispositions) ->
                                checkWork ()

                                index,
                                dispositions
                                |> List.map (function
                                    | Transferred typeId -> Transferred(substituteType substitution typeId)
                                    | EnvironmentDischarged typeId ->
                                        EnvironmentDischarged(substituteType substitution typeId)
                                    | Discharged target -> Discharged(substituteFunction substitution target)
                                    | Committed target -> Committed(substituteFunction substitution target)
                                    | Invoked typeId -> Invoked(substituteType substitution typeId)
                                    | Reclaimed typeId -> Reclaimed(substituteType substitution typeId)
                                    | Returned -> Returned))
                          ResultType = substituteType substitution template.Function.ResultType
                          FailureType =
                            collapseNever (template.Function.FailureType |> Option.map (substituteType substitution))
                          Blocks =
                            template.Function.Blocks
                            |> List.map (fun block ->
                                checkWork ()

                                { block with
                                    Instructions =
                                        block.Instructions
                                        |> List.filter (collapsedSetRetirement >> not)
                                        |> List.map (fun item ->
                                            checkWork ()
                                            instruction item)
                                        |> castRetiredOwners
                                    Terminator =
                                        block.Terminator
                                        |> Option.map (fun item ->
                                            checkWork ()
                                            terminator item) }) }

                    let materialized =
                        if orphanedFailureBlocks.Count = 0 then
                            materialized
                        else
                            // Removing an impossible Never failure edge can orphan a
                            // whole conversion chain, not just its first block. Keep
                            // only entry-reachable blocks after normalization so every
                            // retained invoke payload has a live producing edge.
                            let byId =
                                materialized.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let reached = HashSet<BlockId>()
                            let pending = Queue<BlockId>()
                            pending.Enqueue materialized.Blocks.Head.Id

                            while pending.Count > 0 do
                                checkWork ()
                                let block = pending.Dequeue()

                                if reached.Add block then
                                    MirTerminator.blockSuccessors byId[block].Terminator
                                    |> List.iter pending.Enqueue

                            { materialized with
                                Blocks = materialized.Blocks |> List.filter (fun block -> reached.Contains block.Id) }

                    // Its contract is its application's (P3c, MirSummaryScheduler); the
                    // export check verifies the materialized body refines it.
                    Some materialized)

        // One application's speculative materialization (PERF-PARALLEL-001 T5.3): a
        // private state over catalog forks, snapshotted interned tables and identities,
        // under the worker's charge and a private constant budget. Interning anything -
        // a catalog write, a new application, a queued demand or a spent dense identity -
        // marks the outcome for discard: allocation stays the serial schedule's alone in
        // its canonical demand order, so accepted outcomes keep the serial bodies, dense
        // IDs and work for every job count. (The T5.3 design's stable-key rounds would
        // reassign dense IDs by sorted key; retaining demand order preserves the exact
        // fingerprints and mirWork the proof matrix pins. Conformance-method interning
        // stays in this driver as an eligible application like any other.)
        let speculateMaterialize
            (worker: MirWork)
            (application: MirFunctionApplication)
            : FunctionMaterializationSpeculation =
            let catalogFork, catalogWrote =
                SemanticTypeCatalog.forkSpeculative serialState.Catalog.SemanticCatalog

            match TypeNormalization.forkSpeculative catalogFork serialState.Catalog.Normalization with
            | None -> invalidOp "a speculative materialization task met a live reconstruction"
            | Some(stateFork, stateWrote) ->
                let snapshotContext = serialState.Catalog.Context
                let failures = ResizeArray<Diagnostic>()
                let budget = Meta.constantBudget ()

                let taskCatalog =
                    { serialState.Catalog with
                        Context = snapshotContext
                        SemanticCatalog = catalogFork
                        Normalization = stateFork
                        ConstantIdentities = Dictionary(serialState.Catalog.ConstantIdentities)
                        ConstantBudget = budget
                        ConstantNormalizationRequests = 0L
                        SubstitutionRequests = 0L
                        ConstantFailures = failures
                        InternedById = Dictionary(serialState.Catalog.InternedById)
                        InternedByKey = Dictionary(serialState.Catalog.InternedByKey)
                        InternedCallablesById = Dictionary(serialState.Catalog.InternedCallablesById)
                        InternedCallablesByKey = Dictionary(serialState.Catalog.InternedCallablesByKey)
                        InternedTuplesById = Dictionary(serialState.Catalog.InternedTuplesById)
                        InternedTuplesByKey = Dictionary(serialState.Catalog.InternedTuplesByKey)
                        InternedStructuralTypes = ResizeArray(serialState.Catalog.InternedStructuralTypes)
                        ActiveAssociated = HashSet(serialState.Catalog.ActiveAssociated) }

                let taskState: FunctionMaterializationState =
                    { Catalog = taskCatalog
                      InternedApplications = Dictionary(serialState.InternedApplications)
                      InternedFailures = Dictionary(serialState.InternedFailures)
                      PendingApplications = Queue()
                      NextIdentity = serialState.NextIdentity
                      CheckWork = worker.Check }

                let result, receipt =
                    Meta.captureConstantWork budget (fun () -> tryMaterialize taskState application)

                let wrote =
                    catalogWrote ()
                    || stateWrote ()
                    || taskCatalog.Context <> snapshotContext
                    || taskCatalog.InternedById.Count <> serialState.Catalog.InternedById.Count
                    || taskCatalog.InternedByKey.Count <> serialState.Catalog.InternedByKey.Count
                    || taskCatalog.InternedCallablesById.Count
                       <> serialState.Catalog.InternedCallablesById.Count
                    || taskCatalog.InternedCallablesByKey.Count
                       <> serialState.Catalog.InternedCallablesByKey.Count
                    || taskCatalog.InternedTuplesById.Count
                       <> serialState.Catalog.InternedTuplesById.Count
                    || taskCatalog.InternedTuplesByKey.Count
                       <> serialState.Catalog.InternedTuplesByKey.Count
                    || taskCatalog.InternedStructuralTypes.Count
                       <> serialState.Catalog.InternedStructuralTypes.Count
                    || taskCatalog.ActiveAssociated.Count <> serialState.Catalog.ActiveAssociated.Count
                    || taskState.InternedApplications.Count <> serialState.InternedApplications.Count
                    || taskState.InternedFailures.Count <> serialState.InternedFailures.Count
                    || taskState.PendingApplications.Count > 0
                    || taskState.NextIdentity <> serialState.NextIdentity

                { Result = result
                  Receipt = receipt
                  ConstantFailures = List.ofSeq failures
                  SubstitutionRequests = taskCatalog.SubstitutionRequests
                  ConstantNormalizationRequests = taskCatalog.ConstantNormalizationRequests
                  WroteCatalogs = wrote }

        // Validates one speculative materialization at its canonical point: the R78
        // receipt current for and then spent through the serial budget, charges
        // replayed in canonical order, failures appended and counters advanced. A
        // discarded outcome spent and charged nothing.
        let applyMaterializationSpeculation
            (work: MirWork)
            (speculation: FunctionMaterializationSpeculation)
            (charges: WorkCharge list)
            =
            let catalog = serialState.Catalog

            if
                speculation.WroteCatalogs
                || not (Meta.constantWorkCurrent catalog.ConstantBudget speculation.Receipt)
            then
                false
            elif not (Meta.tryReplayConstantWork catalog.ConstantBudget speculation.Receipt) then
                false
            else
                work.Traces.Replay charges
                catalog.SubstitutionRequests <- catalog.SubstitutionRequests + speculation.SubstitutionRequests

                catalog.ConstantNormalizationRequests <-
                    catalog.ConstantNormalizationRequests
                    + speculation.ConstantNormalizationRequests

                catalog.ConstantFailures.AddRange speculation.ConstantFailures
                true

        let rootTargets =
            body.Functions
            |> List.collect (functionFunctionTargets checkWork concreteTypes Map.empty)
            |> Set.ofList

        let eligible =
            body.FunctionApplications
            |> List.filter (fun application ->
                not concreteOnly
                || application.Concrete
                || (rootTargets.Contains application.FunctionId
                    && not (residualGeneric application.Arguments)))

        // Speculative dispatch of the eligible applications (PERF-PARALLEL-001 T5.3):
        // every eligible application materializes against a private state fork; the
        // serial schedule below consumes each outcome at its canonical point (the
        // eligible order, resp. the reachability order) or materializes serially. The
        // first serial step that writes either shared catalog or the interning state
        // invalidates every outstanding speculation, whose forks predate it.
        let dispatch =
            match dispatchWork with
            | Some work when work.Jobs > 1 && eligible.Length >= 2 -> Some work
            | _ -> None

        let precomputed =
            match dispatch with
            | Some work ->
                MirWorkSpeculation.map work eligible speculateMaterialize
                |> List.zip eligible
                |> List.map (fun (application, outcome) -> application.FunctionId, outcome)
                |> Map.ofList
            | None -> Map.empty

        let mutable speculationLive = dispatch.IsSome

        let watchChanged, endWatches =
            match dispatch with
            | Some _ ->
                let catalogChanged =
                    SemanticTypeCatalog.watchWrites serialState.Catalog.SemanticCatalog

                let stateChanged = TypeNormalization.watchWrites serialState.Catalog.Normalization

                let snapshot =
                    serialState.Catalog.Context,
                    serialState.Catalog.InternedById.Count,
                    serialState.Catalog.InternedStructuralTypes.Count,
                    serialState.NextIdentity

                (fun () ->
                    catalogChanged ()
                    || stateChanged ()
                    || snapshot
                       <> (serialState.Catalog.Context,
                           serialState.Catalog.InternedById.Count,
                           serialState.Catalog.InternedStructuralTypes.Count,
                           serialState.NextIdentity)),
                fun () ->
                    SemanticTypeCatalog.endWatch serialState.Catalog.SemanticCatalog
                    TypeNormalization.endWatch serialState.Catalog.Normalization
            | None -> (fun () -> false), ignore

        let materializeOne (application: MirFunctionApplication) =
            let serial () =
                let result = tryMaterialize serialState application

                if dispatch.IsSome && watchChanged () then
                    speculationLive <- false

                result

            match dispatch, Map.tryFind application.FunctionId precomputed with
            | Some work, Some outcome when speculationLive ->
                match outcome.Outcome with
                | Choice1Of2 speculation when applyMaterializationSpeculation work speculation outcome.Charges ->
                    work.Families.Count "functions-materialized-speculative"
                    speculation.Result
                | _ ->
                    work.Families.Count "functions-materialized-speculative-discarded"
                    serial ()
            | _ -> serial ()

        let drive () =
            match selection with
            | AllApplications ->
                let materializedExisting = eligible |> List.choose materializeOne

                let extras = ResizeArray<MirFunction>()

                while serialState.PendingApplications.Count > 0 do
                    checkWork ()

                    materializeOne (serialState.PendingApplications.Dequeue())
                    |> Option.iter extras.Add

                materializedExisting @ List.ofSeq extras
            | ReachableApplications _ when eligible.IsEmpty -> []
            | ReachableApplications(roots, targets) ->
                // Only applications that a root or an already reached body names are
                // materialized; the result is the reached subset of AllApplications, in
                // the same order (existing applications first, then interned ones).
                let candidates = Dictionary<FunctionId, int * MirFunctionApplication>()

                eligible
                |> List.iteri (fun index application -> candidates[application.FunctionId] <- (index, application))

                let mutable nextExtra = eligible.Length

                let registerPending () =
                    while serialState.PendingApplications.Count > 0 do
                        checkWork ()
                        let application = serialState.PendingApplications.Dequeue()
                        candidates[application.FunctionId] <- (nextExtra, application)
                        nextExtra <- nextExtra + 1

                let reached = ResizeArray<int * MirFunction>()
                let visited = HashSet<FunctionId>()
                let pending = Queue<FunctionId>(roots.Value: FunctionId seq)

                while pending.Count > 0 do
                    checkWork ()
                    let target = pending.Dequeue()

                    if visited.Add target then
                        match candidates.TryGetValue target with
                        | true, (index, application) ->
                            match materializeOne application with
                            | Some function' ->
                                registerPending ()
                                reached.Add(index, function')
                                targets function' |> List.iter pending.Enqueue
                            | None -> registerPending ()
                        | false, _ -> ()

                reached |> Seq.sortBy fst |> Seq.map snd |> List.ofSeq

        let materialized =
            match dispatch with
            | Some _ ->
                try
                    drive ()
                finally
                    endWatches ()
            | None -> drive ()

        materialized
        |> fun functions ->
            functions,
            List.ofSeq serialState.Catalog.InternedById.Values,
            List.ofSeq serialState.Catalog.InternedStructuralTypes,
            serialState.Catalog.Context

    /// Function materialization of a body extended by its own `materialized` applications
    /// (instantiation). When `materialized` interned no application, `materialized` is
    /// handed over instead of re-materializing the extended body. The binder closes the
    /// applications of compiled source, so this is the route compiled programs take.
    ///
    /// What the hand-over relies on: the re-materialization and `materialized` agree as
    /// TypeId-keyed definitions, as context and as failures. They need not agree as lists.
    /// A structural type (tuple, callable, failure set) that `materialized` interned is
    /// found by shape when the extended body is materialized again, and is not
    /// re-interned. The former route then carried duplicate definitions, which every
    /// consumer here collapses, because each one is keyed by TypeId (`concreteTypes`,
    /// `fieldOwners`, `callables`, `tuples`, the catalog definitions). Only the charged
    /// work differed.
    ///
    /// Not proven here: the re-materialization's substitution catalog also sees the
    /// application definitions that `materialized` added. That includes their Copy proofs
    /// (registerCopyProof, copyQueries) and borrow views (registerBorrowType). This code
    /// does not show that this larger definition set cannot change a substituted
    /// definition. That equality rests on evidence: ruling R20's instrumentation found
    /// 0 differences over 5,993 probes (all Std packages and the full corpus; no probe
    /// interned an application), and the T1.5 review's Copy-gated associated-selection
    /// probe found none either.
    ///
    /// An interned application brings definitions, and possibly further applications,
    /// that only a materialization of the extended body produces. In that case the body
    /// is re-materialized as before.
    let internal materializeExtendedFunctionsWithWork
        checkWork
        (dispatchWork: MirWork option)
        builtins
        constantFailures
        concreteOnly
        selection
        (materialized: MaterializedApplications)
        (body: UncheckedMir)
        =
        if materialized.Applications.IsEmpty then
            materializeFunctionsWithWork
                checkWork
                dispatchWork
                builtins
                constantFailures
                concreteOnly
                selection
                (Some materialized)
                body
        else
            materializeFunctionsWithWork
                checkWork
                dispatchWork
                builtins
                constantFailures
                concreteOnly
                selection
                None
                (withMaterializedApplications materialized body)

    let internal materializeFunctions builtins concreteOnly body =
        let failures = ResizeArray<Diagnostic>()

        let values, _, _, _ =
            materializeFunctionsWithWork ignore None builtins failures concreteOnly AllApplications None body

        if failures.Count = 0 then
            Ok values
        else
            Error(failures |> Seq.map _.Message |> String.concat "\n")


    let applicationSignatures
        checkWork
        (catalog: MirSubstitutionCatalog)
        (body: UncheckedMir)
        (functionTemplatesById: Map<FunctionId, MirFunctionTemplate>)
        =
        let substituteType = substituteWithCatalog checkWork catalog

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

                    let failureType =
                        template.Function.FailureType |> Option.map (substituteType substitution)

                    let failureType =
                        match failureType, Map.tryFind NeverType body.AuthenticatedTypes with
                        | Some source, Some neverId when source = neverId -> None
                        | _ -> failureType

                    Some(
                        application.FunctionId,
                        (template.Function.Parameters |> List.map _.Mode,
                         template.Function.Parameters |> List.map (_.Type >> substituteType substitution),
                         substituteType substitution template.Function.ResultType,
                         failureType)
                    )))
