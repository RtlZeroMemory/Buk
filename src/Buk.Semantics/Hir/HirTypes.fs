// What this file is:
// The HirTypes schema interpretation and structural checker.
// What it does:
// Prepares application facts, reindexes normalized declarations and checks type and whole-owner shapes.
// Why and how:
// Canonical substitution and structural graph facts are shared; ownership placement is reconstructed from raw operations without accepting producer metadata as proof.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

// One HIR admission invocation owns substitution guards, admitted scalar rows
// and failures. Shape lookup cannot allocate semantic identities; reconstruction
// has already produced them, and missing products prevent opaque admission.
type internal HirSubstitutionState =
    { ActiveAssociated: HashSet<TypeId * TypeId list>
      Builtins: BuiltinTypes
      Constants: Map<TypeId, ScalarConstantTerm>
      Context: SemanticContext
      Catalog: SemanticTypeCatalog.Catalog
      Normalization: TypeNormalization.State
      Interfaces: Map<InterfaceId, HirInterface>
      ConstantIdentities: Map<ScalarConstantTerm, TypeId>
      Parameters: Map<TypeId, SemanticGenericKind>
      Budget: ConstantEvaluationBudget
      Failures: ResizeArray<Diagnostic> }

type internal HirTypeFacts =
    {
        Templates: Map<TypeId, HirTypeTemplate>
        Applications: Map<TypeId, HirTypeApplication>
        ApplicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>
        Constructors: Map<TypeId, SemanticTypeConstructor>
        FixedArrays: Map<TypeId, HirFixedArray>
        FixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>
        AssociatedSlots: Map<TypeId, HirInterface * int>
        ValidApplicationMetadata: bool
        ApplicationMetadataFailure: string
        CallableTypesById: Map<TypeId, CallableContract>
        CallableTypesByShape: HirCallableIdentities
        TupleTypesById: Map<TypeId, TypeId list>
        TupleTypesByShape: Map<TypeId list, TypeId>
        DeclaredTypeDefinitions: Map<TypeId, HirTypeDefinition>
        ProgramTypes: HirTypeDefinition list
        TypeDefinitions: Map<TypeId, HirTypeDefinition>
        InvalidPrimitiveShape: bool
        /// A definition whose EmptyCaseUpdateEligible fact is inadmissible for its roots (R2-5).
        InvalidEmptyCaseUpdateFacts: bool
        TypeIds: Set<TypeId>
        ViewTypes: Set<TypeId>
        RelationTypes: Set<TypeId>
        FieldNames: Map<FieldId, string>
        Cases: Map<CaseId, HirCaseDefinition>
    }

type internal HirNormalizedTypeFacts =
    { AllBodies: HirBody list
      UserTypes: Set<TypeId>
      TypeIdentityCount: int
      // Every named type as (declaring module, name); None when a type has no module record.
      DeclaredTypeNames: (string option * string) list
      TypeDefinitions: Map<TypeId, HirTypeDefinition>
      BoundaryApplicationTemplates: Map<TypeId, TypeId>
      AllocatorConstrainedTypes: Set<TypeId>
      CopyBoundTypes: CopyBounds<TypeId>
      Fields: Map<FieldId, TypeId * TypeId>
      Cases: Map<CaseId, TypeId * HirCaseDefinition>
      InvalidFixedArrays: bool
      InterfaceIds: Set<InterfaceId>
      ConformanceIds: Set<ConformanceId>
      InterfacesById: Map<InterfaceId, HirInterface>
      OpaqueByType: Map<TypeId, HirOpaqueInterface>
      ErasedByType: Map<TypeId, HirErasedInterface>
      InterfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>
      BodySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>
      BodyGenericParameters: Map<FunctionId, HirGenericParameter list>
      BodiesById: Map<FunctionId, HirBody>
      InvalidOpaqueMetadata: bool
      InvalidErasedMetadata: bool
      InvalidErasedTypePositions: bool
      InvalidErasedPackOrigins: bool
      InvalidOpaquePackOrigins: bool
      InvalidHiddenInterfaceMetadata: bool
      InvalidOpaqueTypePositions: bool
      ApplicationTemplates: Map<FunctionId, HirFunctionTemplate>
      FunctionApplicationsById: Map<FunctionId, HirFunctionApplication> }

type internal HirTransferChecks = { InvalidTransferPlacement: bool }

module internal HirTypes =
    open HirFacts

    // Adapt only the admitted scalar metadata language. This bounded walk does
    // not execute operators or retain source origins; Meta owns normalization.
    let tryScalarConstantTerm (budget: ConstantEvaluationBudget) (value: HirExpression) =
        let binary =
            function
            | HirAnd -> Some BoundAnd
            | HirOr -> Some BoundOr
            | HirAdd -> Some BoundAdd
            | HirSubtract -> Some BoundSubtract
            | HirMultiply -> Some BoundMultiply
            | HirDivide -> Some BoundDivide
            | HirRemainder -> Some BoundRemainder
            | HirBitAnd -> Some BoundBitAnd
            | HirBitOr -> Some BoundBitOr
            | HirBitXor -> Some BoundBitXor
            | HirShiftLeft -> Some BoundShiftLeft
            | HirShiftRight -> Some BoundShiftRight
            | HirEqual -> Some BoundEqual
            | HirNotEqual -> Some BoundNotEqual
            | HirLess -> Some BoundLess
            | HirLessEqual -> Some BoundLessEqual
            | HirGreater -> Some BoundGreater
            | HirGreaterEqual -> Some BoundGreaterEqual
            | _ -> None

        let rec convert depth (value: HirExpression) =
            Meta.visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                None
            else
                let term expression =
                    { ValueType = value.Type
                      Expression = expression }

                match value.Kind with
                | HirInt32Constant number -> Some(term (ScalarValue(ScalarInt32 number)))
                | HirFloatConstant number -> Some(term (ScalarValue(ScalarFloatBits number)))
                | HirInt64Constant number -> Some(term (ScalarValue(ScalarInt64 number)))
                | HirUnsignedConstant number -> Some(term (ScalarValue(ScalarUnsigned number)))
                | HirBooleanConstant boolean -> Some(term (ScalarValue(ScalarBoolean boolean)))
                | HirConstantParameter parameter -> Some(term (ScalarParameter parameter))
                | HirAssociatedConstant selection -> Some(term (ScalarAssociatedConstant selection))
                | HirUnary((HirNegate | HirNot | HirBitNot) as operation, operand) ->
                    convert (depth + 1) operand
                    |> Option.map (fun operand ->
                        term (
                            ScalarUnary(
                                (match operation with
                                 | HirNegate -> BoundNegate
                                 | HirBitNot -> BoundBitNot
                                 | _ -> BoundNot),
                                operand
                            )
                        ))
                | HirBinary(left, operation, right) ->
                    binary operation
                    |> Option.bind (fun operation ->
                        convert (depth + 1) left
                        |> Option.bind (fun left ->
                            convert (depth + 1) right
                            |> Option.map (fun right -> term (ScalarBinary(left, operation, right)))))
                | _ -> None

        convert 0 value

    // Raw IR supplies already allocated identities. This adapter registers exact
    // heads and scalar recipes; the shared normalization owner selects values.
    let private constantNormalization (program: HirProgram) parameters =
        let problems = ResizeArray<Diagnostic>()

        let invalidRecipe () =
            problems.Add
                { Id = "HIR022"
                  Category = Semantic
                  Stage = "HIR"
                  FileId = None
                  Range = None
                  Message = "associated constant metadata contains an invalid scalar recipe"
                  Related = []
                  Fixes = []
                  Notes = [] }

        let catalog = SemanticTypeCatalog.create [] [] program.TypeConstructors

        for KeyValue(identity, key) in program.StableTypeKeys do
            SemanticTypeCatalog.registerStableTypeKey
                catalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for template in program.TypeTemplates do
            SemanticTypeCatalog.registerDeclaredTemplate catalog template.Definition.TypeId

            SemanticTypeCatalog.registerTemplateParameters
                catalog
                template.Definition.TypeId
                (template.Parameters |> List.map _.TypeId)

        // HIR's views key callable identity as the binder's do (EL1).
        for definition in program.Types @ (program.TypeTemplates |> List.map _.Definition) do
            SemanticTypeCatalog.registerBorrowType catalog definition.TypeId (HirTypeDefinition.borrowView definition)

        for array in program.FixedArrays do
            SemanticTypeCatalog.registerFixedArray
                catalog
                { TypeId = array.TypeId
                  ElementTypeId = array.ElementTypeId
                  Length = array.Length }

        for application in program.TypeApplications do
            SemanticTypeCatalog.registerApplication
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        for definition in program.Types do
            match definition.Kind with
            | HirCallable contract -> SemanticTypeCatalog.registerCallableIdentity catalog definition.TypeId contract
            | HirTuple elements -> SemanticTypeCatalog.registerTupleIdentity catalog definition.TypeId elements
            | HirFailureSet members -> SemanticTypeCatalog.registerFailureSetIdentity catalog definition.TypeId members
            | _ -> ()

        for argument in program.ConstantArguments do
            SemanticTypeCatalog.registerConstantArgument catalog argument

        for KeyValue(identity, kind) in parameters do
            SemanticTypeCatalog.registerParameter
                catalog
                { TypeId = identity
                  Kind = kind
                  Name = "" }

        let normalization = TypeNormalization.create catalog

        Map.tryFind NeverType program.AuthenticatedTypes
        |> Option.iter (TypeNormalization.registerNeverType normalization)

        let parameter (value: HirGenericParameter) : SemanticGenericParameter =
            { TypeId = value.TypeId
              Kind = value.Kind
              Name = "" }

        let constraint' (value: HirConstraint) : SemanticConstraint =
            { Subject = value.Subject
              InterfaceId = value.InterfaceId
              Arguments = value.Arguments }

        for interface' in program.Interfaces do
            TypeNormalization.registerInterfaceHead
                normalization
                interface'.InterfaceId
                interface'.SelfTypeId
                (interface'.Parameters |> List.map parameter)
                (interface'.Constraints |> List.map constraint')

            if interface'.FailureConversion && interface'.Parameters.Length = 1 then
                TypeNormalization.registerFromInterface normalization interface'.InterfaceId

            SemanticTypeCatalog.registerParameter
                catalog
                { TypeId = interface'.SelfTypeId
                  Name = "Self"
                  Kind = interface'.SelfKind }

            for name, valueType, _ in interface'.AssociatedConsts do
                SemanticTypeCatalog.registerAssociatedConstantSignature
                    catalog
                    interface'.InterfaceId
                    name
                    interface'.Parameters.Length
                    valueType

            let defaults = ResizeArray<string * ScalarConstantTerm>()

            for name, _, value in interface'.AssociatedConsts do
                match value with
                | None -> ()
                | Some value ->
                    match tryScalarConstantTerm (Meta.constantBudget ()) value with
                    | Some term -> defaults.Add(name, term)
                    | None -> invalidRecipe ()

            TypeNormalization.registerAssociatedConstantDefaults
                normalization
                interface'.InterfaceId
                (Seq.toList defaults)

        for conformance in program.Conformances do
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
                program.Interfaces
                |> List.tryFind (fun interface' -> interface'.InterfaceId = conformance.InterfaceId)
            with
            | Some interface' when interface'.AssociatedConsts.Length = conformance.AssociatedConsts.Length ->
                let values =
                    List.zip interface'.AssociatedConsts conformance.AssociatedConsts
                    |> List.map (fun ((name, _, _), value) ->
                        tryScalarConstantTerm (Meta.constantBudget ()) value
                        |> Option.map (fun term -> name, term))

                if values |> List.forall Option.isSome then
                    TypeNormalization.completeAssociatedConstants
                        normalization
                        conformance.ConformanceId
                        (values |> List.choose id)
                else
                    invalidRecipe ()
            | _ -> ()

        TypeNormalization.enableAssociatedSelection normalization
        catalog, normalization, problems

    // HIR admits generic interface prerequisites through the shared matcher,
    // independently reconstructing its rules from raw program declarations.
    // A proof that needs a missing product or advances the frozen context fails.
    let prerequisitesSatisfied
        (state: HirSubstitutionState)
        (available: HirConstraint list)
        (required: HirConstraint list)
        =
        let semantic (value: HirConstraint) : SemanticConstraint =
            { Subject = value.Subject
              InterfaceId = value.InterfaceId
              Arguments = value.Arguments }

        let proof =
            TypeNormalization.provesPrerequisitesWithBudget
                state.Normalization
                state.Context
                state.Budget
                (available |> List.map semantic)
                Map.empty
                (required |> List.map semantic)

        proof.Value && proof.Failures.IsEmpty && proof.Context = state.Context

    let normalizeConstant (state: HirSubstitutionState) substitution term =
        let result =
            TypeNormalization.normalizeConstantWithBudget
                state.Normalization
                state.Context
                state.Budget
                substitution
                term

        match result.Value with
        | Error problem ->
            state.Failures.Add problem
            None
        | Ok normalized when result.Context = state.Context && result.Failures.IsEmpty -> Some normalized
        | Ok _ ->
            state.Failures.Add
                { Id = "HIR014"
                  Category = Semantic
                  Stage = "HIR"
                  FileId = None
                  Range = None
                  Message = "associated constant requires missing semantic reconstruction facts"
                  Related = []
                  Fixes = []
                  Notes = [] }

            None

    // Signature, parameter ownership and prerequisite evidence are independent
    // admission obligations. A sibling function's parameter is never authority.
    let validConstantSelection
        (state: HirSubstitutionState)
        (parameters: HirGenericParameter list)
        (available: HirConstraint list)
        (selection: AssociatedConstantSelection)
        valueType
        =
        let owned = parameters |> List.map _.TypeId |> Set.ofList
        let pending = Stack<TypeId>(selection.Subject :: selection.Arguments)
        let seen = HashSet<TypeId>()

        let mutable valid =
            SemanticTypeCatalog.validAssociatedConstantSelection state.Catalog selection valueType

        while valid && pending.Count > 0 do
            Meta.visitConstantWork state.Budget

            if state.Budget.Remaining < 0 then
                valid <- false
            else
                let identity = pending.Pop()

                if seen.Add identity then
                    match SemanticTypeCatalog.tryParameter state.Catalog identity with
                    | Some _ -> valid <- owned.Contains identity
                    | None ->
                        match SemanticTypeCatalog.tryApplicationById state.Catalog identity with
                        | Some application -> application.Arguments |> List.iter pending.Push
                        | None ->
                            match SemanticTypeCatalog.tryFixedArray state.Catalog identity with
                            | Some array ->
                                (array.ElementTypeId :: ConstantExtent.dependencies array.Length)
                                |> List.iter pending.Push
                            | None ->
                                match SemanticTypeCatalog.tryConstantArgument state.Catalog identity with
                                | Some argument ->
                                    let terms = Stack<ScalarConstantTerm>()
                                    terms.Push argument.Term

                                    while valid && terms.Count > 0 do
                                        Meta.visitConstantWork state.Budget

                                        if state.Budget.Remaining < 0 then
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
                                        SemanticTypeCatalog.tryTuple state.Catalog identity,
                                        SemanticTypeCatalog.tryCallable state.Catalog identity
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
                        match SemanticTypeCatalog.tryConstantArgument state.Catalog argument with
                        | Some term -> term.Term.ValueType = expected
                        | None ->
                            SemanticTypeCatalog.tryParameter state.Catalog argument
                            |> Option.exists (fun value -> value.Kind = ConstKind expected)
                    | ConcreteTypeKind ->
                        (SemanticTypeCatalog.tryConstantArgument state.Catalog argument).IsNone
                        && (SemanticTypeCatalog.tryConstructor state.Catalog argument).IsNone
                        && (SemanticTypeCatalog.tryParameter state.Catalog argument
                            |> Option.forall (fun value -> value.Kind = ConcreteTypeKind))
                    | ConstructorKind arity ->
                        (SemanticTypeCatalog.tryConstructor state.Catalog argument
                         |> Option.exists (fun value -> value.HoleCount = arity))
                        || (SemanticTypeCatalog.tryParameter state.Catalog argument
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
                    state.Budget
                    constraints
                    Map.empty
                    [ required ]

            proof.Value && proof.Failures.IsEmpty && proof.Context = state.Context

    // Signature-only recipes need the same owning evidence as executable reads.
    let validSignatureConstants (state: HirSubstitutionState) parameters available (roots: TypeId list) =
        let pending = Stack<TypeId>(roots)
        let seen = HashSet<TypeId>()
        let mutable valid = true

        while valid && pending.Count > 0 do
            if not (Meta.trySpendConstantWork state.Budget 1) then
                valid <- false
            else
                let identity = pending.Pop()

                if seen.Add identity then
                    match SemanticTypeCatalog.tryParameter state.Catalog identity with
                    | Some { Kind = ConstKind valueType } ->
                        valid <-
                            parameters
                            |> List.exists (fun (item: HirGenericParameter) ->
                                item.TypeId = identity && item.Kind = ConstKind valueType)
                    | _ -> ()

                    match SemanticTypeCatalog.tryConstantArgument state.Catalog identity with
                    | Some argument ->
                        let terms = Stack<ScalarConstantTerm>()
                        terms.Push argument.Term

                        while valid && terms.Count > 0 do
                            if not (Meta.trySpendConstantWork state.Budget 1) then
                                valid <- false
                            else
                                let term = terms.Pop()

                                match term.Expression with
                                | ScalarValue _ -> ()
                                | ScalarParameter parameter ->
                                    valid <-
                                        parameters
                                        |> List.exists (fun (item: HirGenericParameter) ->
                                            item.TypeId = parameter && item.Kind = ConstKind term.ValueType)
                                | ScalarAssociatedConstant selection ->
                                    valid <- validConstantSelection state parameters available selection term.ValueType
                                    (selection.Subject :: selection.Arguments) |> List.iter pending.Push
                                | ScalarUnary(_, value) -> terms.Push value
                                | ScalarBinary(left, _, right) ->
                                    terms.Push left
                                    terms.Push right
                    | None ->
                        match SemanticTypeCatalog.tryApplicationById state.Catalog identity with
                        | Some application -> application.Arguments |> List.iter pending.Push
                        | None ->
                            match SemanticTypeCatalog.tryFixedArray state.Catalog identity with
                            | Some array ->
                                (array.ElementTypeId :: ConstantExtent.dependencies array.Length)
                                |> List.iter pending.Push
                            | None ->
                                match
                                    SemanticTypeCatalog.tryTuple state.Catalog identity,
                                    SemanticTypeCatalog.tryCallable state.Catalog identity
                                with
                                | Some elements, _ -> elements |> List.iter pending.Push
                                | _, Some contract ->
                                    (contract.ResultType
                                     :: (contract.ParameterTypes @ Option.toList contract.FailureType))
                                    |> List.iter pending.Push
                                | _ -> ()

        valid

    let selectExactConformanceInWithFacts
        (
            applications: Map<TypeId, HirTypeApplication>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            program: HirProgram
        )
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        available
        (subject: TypeId)
        (interfaceId: InterfaceId)
        (interfaceArguments: TypeId list)
        =
        let matchConformance subject interfaceId (interfaceArguments: TypeId list) (conformance: HirConformance) =
            // The interface and its arity reject most candidates; nothing is built for them (T3.10).
            if
                conformance.InterfaceId <> interfaceId
                || conformance.InterfaceArguments.Length <> interfaceArguments.Length
            then
                None
            else
                let parameters = conformance.Parameters |> List.map _.TypeId |> Set.ofList

                let rec matchType visiting bindings expected found =
                    if parameters.Contains expected then
                        match Map.tryFind expected bindings with
                        | Some bound when bound = found -> Some bindings
                        | Some _ -> None
                        | None -> Some(Map.add expected found bindings)
                    // An identical pair still binds the parameters it contains to
                    // themselves (SemanticTypeGraph.tryMatchPairs has the same rule).
                    elif Set.contains (expected, found) visiting then
                        Some bindings
                    else
                        let visiting = Set.add (expected, found) visiting

                        match
                            Map.tryFind expected constructors,
                            Map.tryFind found constructors,
                            Map.tryFind expected applications,
                            Map.tryFind found applications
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
                            | Some { Kind = HirTuple left }, Some { Kind = HirTuple right } when
                                left.Length = right.Length
                                ->
                                List.zip left right
                                |> List.fold
                                    (fun state (left, right) ->
                                        state |> Option.bind (fun current -> matchType visiting current left right))
                                    (Some bindings)
                            | Some { Kind = HirCallable left }, Some { Kind = HirCallable right } when
                                left.UnsafeCallerObligation = right.UnsafeCallerObligation
                                && left.Scoped = right.Scoped
                                && left.Escaping = right.Escaping
                                && left.MustDrop = right.MustDrop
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
                                | Some(left: HirFixedArray), Some(right: HirFixedArray) when left.Length = right.Length ->
                                    matchType visiting bindings left.ElementTypeId right.ElementTypeId
                                | _ when expected = found -> Some bindings
                                | _ -> None

                (Some Map.empty,
                 (conformance.TargetTypeId, subject)
                 :: List.zip conformance.InterfaceArguments interfaceArguments)
                ||> List.fold (fun state (expected, found) ->
                    state
                    |> Option.bind (fun bindings -> matchType Set.empty bindings expected found))
                |> Option.filter (fun bindings ->
                    parameters |> Set.forall (fun parameter -> Map.containsKey parameter bindings))

        let requirements bindings (constraints: HirConstraint list) =
            constraints
            |> List.map (fun value ->
                Map.tryFind value.Subject bindings |> Option.defaultValue value.Subject,
                value.InterfaceId,
                value.Arguments
                |> List.map (fun typeId -> Map.tryFind typeId bindings |> Option.defaultValue typeId))

        let prerequisitesSatisfied bindings constraints =
            let candidates (subject, requiredInterface, arguments) =
                program.Conformances
                |> List.choose (fun candidate ->
                    matchConformance subject requiredInterface arguments candidate
                    |> Option.map (fun bindings ->
                        candidate.ConformanceId,
                        candidate.ParentConformanceId,
                        requirements bindings candidate.Constraints))

            // MustDrop is a permission every subject satisfies (decision BF-G3),
            // exactly as the binder's TypeNormalization proof admits it.
            Specialization.provesPrerequisites
                (fun ((_, interfaceId, arguments) as requirement) ->
                    GenericBounds.isMustDropRow interfaceId arguments
                    || List.contains requirement available)
                candidates
                (requirements bindings constraints)

        let matching =
            program.Conformances
            |> List.choose (fun conformance ->
                matchConformance subject interfaceId interfaceArguments conformance
                |> Option.filter (fun bindings ->
                    // The exact interned generic application already is this
                    // conformance target. Associated Item/Error are its bound
                    // parameters; re-proving I: Iterator / Error: From with an
                    // empty available set would drop MapIterator and leave
                    // App[Slot, MapIterator] disagreeing with Self.Item.
                    conformance.TargetTypeId = subject
                    || available.IsEmpty
                    || prerequisitesSatisfied bindings conformance.Constraints)
                |> Option.map (fun bindings -> conformance, bindings))

        let matchingById =
            matching
            |> List.map (fun (conformance, bindings) -> conformance.ConformanceId, (conformance, bindings))
            |> Map.ofList

        Specialization.selectMostSpecific
            (fun conformanceId ->
                Map.tryFind conformanceId matchingById
                |> Option.bind (fst >> _.ParentConformanceId))
            (matchingById |> Map.keys |> Seq.toList)
        |> Option.bind (fun conformanceId -> Map.tryFind conformanceId matchingById)


    let rec substituteWithFacts
        (
            activeAssociatedSubstitutions: HirSubstitutionState,
            applications: Map<TypeId, HirTypeApplication>,
            applicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>,
            associatedSlots: Map<TypeId, HirInterface * int>,
            callableTypesById: Map<TypeId, CallableContract>,
            callableTypesByShape: HirCallableIdentities,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            declaredTypeDefinitions: Map<TypeId, HirTypeDefinition>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            fixedArraysByKey: Map<TypeId * ConstantExtent, TypeId>,
            program: HirProgram,
            tupleTypesById: Map<TypeId, TypeId list>,
            tupleTypesByShape: Map<TypeId list, TypeId>
        )
        (substitution: Map<TypeId, TypeId>)
        (root: TypeId)
        =
        let selectExactConformanceIn =
            selectExactConformanceInWithFacts (applications, constructors, fixedArrays, program)

        let substitute =
            substituteWithFacts (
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

        let resolved = System.Collections.Generic.Dictionary<TypeId, TypeId>()
        let active = System.Collections.Generic.HashSet<TypeId>()
        let pending = System.Collections.Generic.Stack<TypeId * bool>()
        pending.Push(root, false)

        let value typeId =
            match resolved.TryGetValue typeId with
            | true, replacement -> replacement
            | false, _ -> typeId

        let failure message =
            activeAssociatedSubstitutions.Failures.Add
                { Id = "HIR014"
                  Category = Semantic
                  Stage = "HIR"
                  FileId = None
                  Range = None
                  Message = message
                  Related = []
                  Fixes = []
                  Notes = [] }

        let constantIdentity typeId term =
            let state = activeAssociatedSubstitutions

            match normalizeConstant state substitution term with
            | None -> typeId
            | Some normalized when normalized = term -> typeId
            | Some normalized ->
                match Map.tryFind normalized state.ConstantIdentities with
                | Some identity -> identity
                | None ->
                    failure "constant substitution lacks a reconstructed semantic identity"
                    typeId

        let extent =
            function
            | KnownExtent length -> KnownExtent length
            | DependentExtent parameter ->
                let replacement = value parameter

                match Map.tryFind replacement activeAssociatedSubstitutions.Constants with
                | Some term when term.ValueType = activeAssociatedSubstitutions.Builtins.USize ->
                    match term.Expression with
                    | ScalarValue(ScalarUnsigned length) -> KnownExtent length
                    | _ -> DependentExtent replacement
                | None when
                    Map.tryFind replacement activeAssociatedSubstitutions.Parameters = Some(
                        ConstKind activeAssociatedSubstitutions.Builtins.USize
                    )
                    ->
                    DependentExtent replacement
                | _ ->
                    failure "array extent substitution is not an exact usize constant"
                    DependentExtent parameter

        while pending.Count > 0 do
            let typeId, expanded = pending.Pop()

            match Map.tryFind typeId substitution with
            | Some replacement -> resolved[typeId] <- replacement
            | None when resolved.ContainsKey typeId -> ()
            | None when activeAssociatedSubstitutions.Constants.ContainsKey typeId ->
                resolved[typeId] <- constantIdentity typeId activeAssociatedSubstitutions.Constants[typeId]
            | None when expanded ->
                active.Remove typeId |> ignore

                match
                    Map.tryFind typeId tupleTypesById,
                    Map.tryFind typeId callableTypesById,
                    SemanticTypeCatalog.tryFailureSet activeAssociatedSubstitutions.Catalog typeId
                with
                | _, _, Some members ->
                    let never = Map.tryFind NeverType program.AuthenticatedTypes

                    let replacement =
                        SemanticTypeCatalog.normalizeFailureMembers
                            activeAssociatedSubstitutions.Catalog
                            never
                            (List.map value members)

                    resolved[typeId] <-
                        match replacement with
                        | [] ->
                            match never with
                            | Some identity -> identity
                            | None ->
                                failure "empty failure-set substitution lacks its canonical Never owner"
                                typeId
                        | [ member' ] -> member'
                        | _ ->
                            match
                                SemanticTypeCatalog.tryFailureSetByShape
                                    activeAssociatedSubstitutions.Catalog
                                    replacement
                            with
                            | Some identity -> identity
                            | None ->
                                failure "failure-set substitution lacks a reconstructed semantic identity"
                                typeId
                | Some elements, _, _ ->
                    let replacement = elements |> List.map value

                    resolved[typeId] <-
                        if replacement = elements then
                            typeId
                        else
                            Map.tryFind replacement tupleTypesByShape |> Option.defaultValue typeId
                | _, Some original, _ ->
                    let failureType = original.FailureType |> Option.map value

                    // Binding interned `fails Never` as no edge. Keep that
                    // identity so Map's transform parameter matches the
                    // infallible closure after CallbackError merges to Never.
                    let failureType =
                        match failureType, Map.tryFind NeverType program.AuthenticatedTypes with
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
                            HirCallableIdentities.tryFind callableTypesByShape replacement
                            |> Option.defaultValue typeId
                | _ ->
                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | None, None -> resolved[typeId] <- typeId
                    | None, Some array ->
                        let element = value array.ElementTypeId
                        let length = extent array.Length

                        resolved[typeId] <-
                            if element = array.ElementTypeId && length = array.Length then
                                typeId
                            else
                                match Map.tryFind (element, length) fixedArraysByKey with
                                | Some identity -> identity
                                | None ->
                                    failure "array substitution lacks a reconstructed semantic identity"
                                    typeId
                    | Some application, _ ->
                        let arguments = application.Arguments |> List.map value
                        // Conformance substitutions map associated slots onto
                        // selected types. Honor that binding when the subject
                        // is this Self and the replacement is not the slot
                        // itself. Identity template substitutions keep
                        // App[Slot, Self]; collapsing them to the bare slot
                        // made MapIterator.Transform's callable disagree with
                        // the Map parameter. Generic From/Iterator
                        // prerequisites are not re-proved here.
                        let mappedAssociated =
                            match
                                Map.tryFind application.TemplateTypeId associatedSlots,
                                Map.tryFind application.TemplateTypeId substitution
                            with
                            | Some(interface', _), Some replacement when replacement <> application.TemplateTypeId ->
                                let expectedSubject =
                                    Map.tryFind interface'.SelfTypeId substitution
                                    |> Option.defaultValue interface'.SelfTypeId

                                if
                                    arguments |> List.tryHead = Some expectedSubject
                                    || arguments |> List.tryHead = Some interface'.SelfTypeId
                                then
                                    Some replacement
                                else
                                    None
                            | _ -> None

                        let template =
                            if Map.containsKey application.TemplateTypeId associatedSlots then
                                application.TemplateTypeId
                            else
                                value application.TemplateTypeId

                        let template, arguments =
                            match Map.tryFind template constructors with
                            | Some constructor ->
                                match Hkt.apply arguments constructor with
                                | Ok applied -> constructor.TemplateTypeId, applied |> List.map value
                                | Error _ -> template, arguments
                            | None -> template, arguments

                        let associated =
                            match mappedAssociated with
                            | Some typeId -> Some typeId
                            | None ->
                                match Map.tryFind template associatedSlots, arguments with
                                | Some(interface', index), subject :: interfaceArguments ->
                                    let symbolic =
                                        program.FunctionTemplates
                                        |> List.exists (fun functionTemplate ->
                                            functionTemplate.Parameters
                                            |> List.exists (fun parameter -> parameter.TypeId = template)
                                            && functionTemplate.Constraints
                                               |> List.exists (fun constraint' ->
                                                   constraint'.Subject = subject
                                                   && constraint'.InterfaceId = interface'.InterfaceId
                                                   && constraint'.Arguments = interfaceArguments))

                                    (if symbolic then
                                         applicationsByKey |> Map.tryFind (template, arguments) |> Option.map _.TypeId
                                     else
                                         None)
                                    |> Option.orElseWith (fun () ->
                                        if
                                            not symbolic
                                            && activeAssociatedSubstitutions.ActiveAssociated.Add(template, arguments)
                                        then
                                            try
                                                selectExactConformanceIn
                                                    declaredTypeDefinitions
                                                    []
                                                    subject
                                                    interface'.InterfaceId
                                                    interfaceArguments
                                                |> Option.bind (fun (conformance, bindings) ->
                                                    conformance.AssociatedTypes
                                                    |> List.tryItem index
                                                    |> Option.map (substitute bindings))
                                            finally
                                                activeAssociatedSubstitutions.ActiveAssociated.Remove(
                                                    template,
                                                    arguments
                                                )
                                                |> ignore
                                        else
                                            None)
                                | _ -> None

                        resolved[typeId] <-
                            if associated.IsSome then
                                associated.Value
                            elif template = application.TemplateTypeId && arguments = application.Arguments then
                                typeId
                            else
                                applicationsByKey
                                |> Map.tryFind (template, arguments)
                                |> Option.map _.TypeId
                                |> Option.defaultValue typeId
            | None when active.Add typeId ->
                pending.Push(typeId, true)

                match
                    Map.tryFind typeId tupleTypesById,
                    Map.tryFind typeId callableTypesById,
                    SemanticTypeCatalog.tryFailureSet activeAssociatedSubstitutions.Catalog typeId
                with
                | _, _, Some members ->
                    members
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | Some elements, _, _ ->
                    elements
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | _, Some contract, _ ->
                    (contract.ParameterTypes
                     @ [ contract.ResultType ]
                     @ (contract.FailureType |> Option.toList))
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | _ ->
                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | Some application, _ ->
                        (if Map.containsKey application.TemplateTypeId associatedSlots then
                             application.Arguments
                         else
                             application.TemplateTypeId :: application.Arguments)
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, Some array ->
                        pending.Push(array.ElementTypeId, false)

                        ConstantExtent.dependencies array.Length
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _ -> ()
            | None -> ()

        value root


    let selectExactConformanceWithFacts
        (
            applications: Map<TypeId, HirTypeApplication>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            program: HirProgram,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        subject
        interfaceId
        interfaceArguments
        =
        let selectExactConformanceIn =
            selectExactConformanceInWithFacts (applications, constructors, fixedArrays, program)

        (selectExactConformanceIn typeDefinitions []) subject interfaceId interfaceArguments


    let carriesViewWithFacts (builtins: BuiltinTypes, viewTypes: Set<TypeId>) _ typeId =
        typeId = builtins.StringView || viewTypes.Contains typeId


    let mayCarryRelationWithFacts (relationTypes: Set<TypeId>) _ typeId = relationTypes.Contains typeId


    let boundaryDefinitionWithFacts
        (boundaryApplicationTemplates: Map<TypeId, TypeId>, typeDefinitions: Map<TypeId, HirTypeDefinition>)
        typeId
        =
        Map.tryFind typeId typeDefinitions
        |> Option.orElseWith (fun () ->
            Map.tryFind typeId boundaryApplicationTemplates
            |> Option.bind (fun template -> Map.tryFind template typeDefinitions))


    let rec isAllocatorImplementationWithFacts
        (
            allocatorConstrainedTypes: Set<TypeId>,
            boundaryApplicationTemplates: Map<TypeId, TypeId>,
            builtins: BuiltinTypes,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        visiting
        typeId
        =
        let boundaryDefinition =
            boundaryDefinitionWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let isAllocatorImplementation =
            isAllocatorImplementationWithFacts (
                allocatorConstrainedTypes,
                boundaryApplicationTemplates,
                builtins,
                typeDefinitions
            )

        if typeId = builtins.Allocator || allocatorConstrainedTypes.Contains typeId then
            true
        elif Set.contains typeId visiting then
            false
        else
            boundaryDefinition typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | HirOpaque representation -> isAllocatorImplementation (Set.add typeId visiting) representation
                | _ -> false)


    let rec validBoundaryPathWithFacts
        (boundaryApplicationTemplates: Map<TypeId, TypeId>, typeDefinitions: Map<TypeId, HirTypeDefinition>)
        typeId
        path
        =
        let boundaryDefinition =
            boundaryDefinitionWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let validBoundaryPath =
            validBoundaryPathWithFacts (boundaryApplicationTemplates, typeDefinitions)

        match path, boundaryDefinition typeId with
        | [], _ -> true
        | name :: rest, Some definition ->
            match definition.Kind with
            | HirView payload
            | HirMutView payload when payload <> typeId -> validBoundaryPath payload path
            | HirStruct
            | HirViewStruct
            | HirTuple _
            | HirOpaque _ ->
                definition.Fields
                |> List.tryFind (fun field -> field.Name = name)
                |> Option.exists (fun field -> validBoundaryPath field.Type rest)
            | HirUnion
            | HirFailureSet _
            | HirEnum
            | HirFlagsEnum ->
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


    let validBoundaryDescriptorWithFacts
        (boundaryApplicationTemplates: Map<TypeId, TypeId>, typeDefinitions: Map<TypeId, HirTypeDefinition>)
        hasReceiver
        parameterTypes
        resultType
        (failureType: TypeId option)
        descriptor
        =
        let validBoundaryPath =
            validBoundaryPathWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let offset = if hasReceiver then 1 else 0

        let rootType exitType place =
            match place.Root with
            | ReceiverRoot when hasReceiver -> List.tryHead parameterTypes
            | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) parameterTypes
            | ResultRoot -> exitType
            | _ -> None

        let valid exitType relation =
            RelationDescriptor.places relation
            |> List.forall (fun place ->
                rootType exitType place
                |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path))

        // Decision FR1: a failure fact's paths resolve in the failure type; a function
        // without one states no failure fact.
        descriptor
        |> RelationDescriptor.relations
        |> List.forall (function
            | FailureRelation inner -> failureType.IsSome && valid failureType inner
            | relation -> valid (Some resultType) relation)


    let isBoxWithFacts (typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions
        |> Option.exists (fun definition ->
            match definition.Kind with
            | HirBox _
            | HirList _
            | HirOwnedArray _ -> true
            | HirOpaque _ -> false
            | _ -> false)


    // MustDrop (includeStorage false) and owned disposition (MustDrop or StorageReclaim,
    // includeStorage true) over the one catalog shape; a type parameter's obligation is
    // checked at instantiation, as in the binder.
    let requiresOwnedDispositionWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        includeStorage
        typeId
        =
        OwnershipObligations.requiresCleanup
            UnknownHasNoCleanup
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                | Some definition when includeStorage -> Some(HirTypeDefinition.ownedDispositionShape definition)
                | Some definition -> Some(HirTypeDefinition.cleanupShape definition))
            typeId

    /// Whether a retiring take of this type transfers an owned value (SEM173), over
    /// the owned-value shape (OwnershipObligations.ownedValueShape); the binder's
    /// transfersOwnedValue and MIR's twin read it alike.
    let transfersOwnedValueWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        typeId
        =
        OwnershipObligations.requiresCleanup
            UnknownHasNoCleanup
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                | Some definition -> Some(HirTypeDefinition.ownedValueShape definition))
            typeId


    let isMustDropWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        typeId
        =
        requiresOwnedDispositionWithFacts (builtins, fixedArrays, typeDefinitions) false typeId


    let canImplicitlyRetireWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        isCopy
        typeId
        =
        let isMustDrop = isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)

        // The binder's retire rule over HIR facts: every type reachable through owned
        // storage is judged once, so a recursive back edge adds nothing (RS1, Step 5).
        typeId
        |> GraphComponents.allReachable (fun typeId ->
            if isMustDrop typeId then
                None
            else
                match Map.tryFind typeId fixedArrays with
                | Some array when ConstantExtent.isZero array.Length -> Some []
                | Some array -> Some [ array.ElementTypeId ]
                | None ->
                    match Map.tryFind typeId typeDefinitions with
                    | None -> if isCopy typeId then Some [] else None
                    | Some definition ->
                        match definition.Kind with
                        // An unmarked callable is reclaimed as storage (CE1); a `must_drop`
                        // one is MustDrop, rejected above.
                        | HirCallable _ -> Some []
                        | HirShared _
                        | HirWeak _
                        | HirErasedInterface _ -> None
                        | HirBox payload
                        | HirList payload
                        | HirOwnedArray payload
                        | HirOpaque payload
                        | HirSmallList(payload, _, _)
                        | HirSmallListIterator payload -> Some [ payload ]
                        | _ ->
                            Some(
                                (definition.Fields |> List.map _.Type)
                                @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))
                            ))


    let validResultApplicationWithFacts
        (applications: Map<TypeId, HirTypeApplication>, program: HirProgram, templates: Map<TypeId, HirTypeTemplate>)
        typeId
        =
        match Map.tryFind typeId applications with
        | None -> false
        | Some application ->
            match Map.tryFind application.TemplateTypeId templates with
            | Some template when
                Map.tryFind ResultType program.AuthenticatedTypes = Some template.Definition.TypeId
                && template.Definition.Kind = HirUnion
                && template.Definition.Fields.IsEmpty
                && template.Parameters.Length = 2
                ->
                match template.Definition.Cases with
                | [ ok; error ] ->
                    ok.Fields.Length = 1
                    && error.Fields.Length = 1
                    && ok.Fields.Head.Type = template.Parameters[0].TypeId
                    && error.Fields.Head.Type = template.Parameters[1].TypeId
                | _ -> false
            | _ -> false


    let validOptionApplicationWithFacts
        (
            applications: Map<TypeId, HirTypeApplication>,
            program: HirProgram,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        payload
        typeId
        =
        match
            Map.tryFind OptionType program.AuthenticatedTypes,
            Map.tryFind typeId applications,
            Map.tryFind typeId typeDefinitions
        with
        | Some templateTypeId, Some application, Some definition when application.TemplateTypeId = templateTypeId ->
            match definition.Cases with
            | [ none; some ] -> none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
            | _ -> false
        | _ -> false


    let validTypeWithFacts (builtins: BuiltinTypes, userTypes: Set<TypeId>) type' =
        IntegerConversion.isPrimitiveScalar builtins type'
        || FloatOperation.isFloat builtins type'
        || type' = builtins.Bool
        || type' = builtins.Unit
        || type' = builtins.StringView
        || type' = builtins.Allocator
        || type' = builtins.AllocError
        || (FfiBinding.tryScalar builtins type' |> Option.isSome)
        || userTypes.Contains type'


    // The first view (or mutable view) definition of each payload in TypeId order: exactly
    // what a scan of the definitions in key order finds first.
    let firstViewByPayload mutable' (typeDefinitions: Map<TypeId, HirTypeDefinition>) =
        typeDefinitions
        |> Map.fold
            (fun views _ definition ->
                match definition.Kind with
                | HirView payload when not mutable' && not (Map.containsKey payload views) ->
                    Map.add payload definition.TypeId views
                | HirMutView payload when mutable' && not (Map.containsKey payload views) ->
                    Map.add payload definition.TypeId views
                | _ -> views)
            Map.empty

    let isNeverWithFacts (program: HirProgram, typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        Map.tryFind NeverType program.AuthenticatedTypes = Some typeId
        && (Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> definition.Kind = HirUnion && definition.Cases.IsEmpty))


    let semanticTypeChildrenWithFacts
        (
            applications: Map<TypeId, HirTypeApplication>,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        typeId
        =
        match Map.tryFind typeId applications, Map.tryFind typeId constructors, Map.tryFind typeId fixedArrays with
        | Some application, _, _ -> application.Arguments
        | _, Some constructor, _ -> constructor.Arguments |> List.choose id
        | _, _, Some array -> array.ElementTypeId :: ConstantExtent.dependencies array.Length
        | _ ->
            match Map.tryFind typeId typeDefinitions with
            | None -> []
            | Some definition ->
                let shapeChildren =
                    match definition.Kind with
                    | HirTuple elements -> elements
                    | HirOpaque payload
                    | HirBox payload
                    | HirView payload
                    | HirMutView payload
                    | HirSpan payload
                    | HirMutableSpan payload
                    | HirList payload
                    | HirSmallListIterator payload
                    | HirOwnedArray payload
                    | HirShared payload
                    | HirWeak payload
                    | HirAtomic payload
                    | HirRawPointer(_, payload) -> [ payload ]
                    | HirSmallList(payload, storage, capacity) ->
                        payload :: storage :: ConstantExtent.dependencies capacity
                    | HirCFunctionPointer(_, parameters, result) -> parameters @ [ result ]
                    | HirCallable contract ->
                        contract.ParameterTypes
                        @ [ contract.ResultType ]
                        @ (contract.FailureType |> Option.toList)
                    | _ -> []

                shapeChildren
                @ (definition.Fields |> List.map _.Type)
                @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type))


    // `copyBound` is the body's proven Copy bound (decision GC4); every other type
    // parameter has no shape and is not Copy. A concrete context passes CopyBounds.concrete.
    /// Whether a value of a type can carry write authority into storage it does not own
    /// (OwnershipObligations.carriesWriteAuthority, the binder's FunctionSummaries twin).
    let carriesWriteAuthorityWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        root
        =
        OwnershipObligations.carriesWriteAuthority
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition -> Some(HirTypeDefinition.writeAuthorityShape definition)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array -> OwnershipObligations.WriteAuthorityMembers [ array.ElementTypeId ]))
            root

    let dispositionCopyUnderWithFacts
        (
            builtins: BuiltinTypes,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBound: CopyBounds<TypeId>
        )
        root
        =
        OwnershipObligations.isDispositionCopy
            copyBound
            (OwnershipObligations.isCopyScalar builtins)
            (fun typeId ->
                match Map.tryFind typeId typeDefinitions with
                | Some definition -> Some(HirTypeDefinition.copyShape definition)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId))
            root


    /// Whether a field of this type may take the empty-case update exception: the lowered
    /// fact (OwnershipObligations.emptyCaseUpdateEligible over the DECLARED roots), never this
    /// context's MoveOnlyRoot closure, which marks every union reaching a Box. The update
    /// still needs current empty-case evidence (HirOwnershipVerification, HIR044).
    let emptyCaseUpdateTypeWithFacts (typeDefinitions: Map<TypeId, HirTypeDefinition>) typeId =
        Map.tryFind typeId typeDefinitions |> Option.exists _.EmptyCaseUpdateEligible


    let rec patternSpaceWithFacts builtins (definitions: Map<TypeId, HirTypeDefinition>) projectedType typeId =
        match PatternCoverage.scalarSpace builtins typeId with
        | ScalarSpace _ as scalar -> scalar
        | _ when typeId = builtins.Bool -> BooleanSpace
        | _ ->
            match Map.tryFind typeId definitions with
            | Some { Kind = HirView payload }
            | Some { Kind = HirMutView payload } -> patternSpaceWithFacts builtins definitions projectedType payload
            // A failure set is a generated sum: its member cases are ordinary cases here.
            | Some definition when
                definition.Kind = HirUnion
                || definition.Kind = HirEnum
                || (match definition.Kind with
                    | HirFailureSet _ -> true
                    | _ -> false)
                ->
                CaseSpace(
                    definition.Cases
                    |> List.map (fun case ->
                        { CaseId = case.CaseId
                          Name = case.Name
                          Member = None
                          Payload = case.Fields |> List.map (fun field -> projectedType typeId field.Type) })
                )
            | Some definition when
                definition.Kind = HirStruct
                || definition.Kind = HirViewStruct
                || (match definition.Kind with
                    | HirTuple _ -> true
                    | _ -> false)
                ->
                ProductSpace(
                    definition.Name,
                    (match definition.Kind with
                     | HirTuple _ -> true
                     | _ -> false),
                    definition.Fields
                    |> List.map (fun field ->
                        { FieldId = field.FieldId
                          Name = field.Name
                          Type = projectedType typeId field.Type })
                )
            | _ -> OpenSpace

    let patternResidueFreeWithFacts builtins (definitions: Map<TypeId, HirTypeDefinition>) isCopy subjectType pattern =
        match Map.tryFind subjectType definitions with
        | Some definition when not definition.MustDropRoot ->
            let freeCases =
                definition.Cases
                |> List.filter (fun case -> case.Fields |> List.forall (fun field -> isCopy field.Type))
                |> List.map (fun case -> CoverCase(case.CaseId, case.Fields |> List.map (fun _ -> CoverAny)))

            PatternCoverage.missing
                ignore
                (patternSpaceWithFacts builtins definitions (fun _ field -> field))
                subjectType
                (HirPattern.coverage pattern :: freeCases)
            |> Option.isNone
        | _ -> false

    let rec completeOwnerPatternWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        cleanupOwner
        allowRootCleanup
        subjectType
        pattern
        =
        let completeOwnerPattern =
            completeOwnerPatternWithFacts (builtins, exactCleanupOwners, fields, fixedArrays, typeDefinitions)

        let dispositionCopy =
            dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let cleanupSafe =
            not (exactCleanupOwners.Contains subjectType)
            || (allowRootCleanup && cleanupOwner = Some subjectType)

        match pattern with
        | HirBinding _ -> true
        | HirAlternativePattern members ->
            List.forall (completeOwnerPattern cleanupOwner allowRootCleanup subjectType) members
        | HirWildcard
        | HirScalarPattern _
        | HirBooleanPattern _ -> dispositionCopy subjectType
        | HirProductPattern(_, fields) ->
            match Map.tryFind subjectType typeDefinitions with
            | Some definition when
                (definition.Kind = HirStruct
                 || (match definition.Kind with
                     | HirTuple _ -> true
                     | _ -> false))
                && not definition.Fields.IsEmpty
                && cleanupSafe
                ->
                let byField = fields |> Map.ofList

                byField.Count = fields.Length
                && (definition.Fields
                    |> List.forall (fun field ->
                        match Map.tryFind field.FieldId byField with
                        | Some nested -> completeOwnerPattern cleanupOwner false field.Type nested
                        | None -> dispositionCopy field.Type))
            | _ -> false
        | HirCasePattern(_, caseId, payload) ->
            match Map.tryFind subjectType typeDefinitions with
            | Some definition when HirTypeKind.isUnion definition.Kind && cleanupSafe ->
                definition.Cases
                |> List.tryFind (fun case -> case.CaseId = caseId)
                |> Option.exists (fun case ->
                    (case.Fields |> List.forall (fun field -> dispositionCopy field.Type))
                    || (payload.Length = case.Fields.Length
                        && List.forall2
                            (fun (field: HirFieldDefinition) nested ->
                                completeOwnerPattern cleanupOwner false field.Type nested)
                            case.Fields
                            payload))
            | _ -> false


    let consumesCompleteOwnerWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        )
        cleanupOwner
        subjectType
        pattern
        =
        let completeOwnerPattern =
            completeOwnerPatternWithFacts (builtins, exactCleanupOwners, fields, fixedArrays, typeDefinitions)

        let dispositionCopy =
            dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        match pattern with
        | HirBinding _ when not (dispositionCopy subjectType) -> true
        | HirProductPattern _
        | HirCasePattern _
        | HirAlternativePattern _ when not (dispositionCopy subjectType) ->
            completeOwnerPattern cleanupOwner true subjectType pattern
        | _ -> false


    let opaqueOperationAllowedWithFacts
        (applications: Map<TypeId, HirTypeApplication>)
        (access: HirOpaqueAccess)
        owner
        field
        mode
        required
        =
        access.Operations.Contains(owner, field, mode, required)
        || (Map.tryFind owner applications
            |> Option.exists (fun application ->
                access.Operations
                |> Set.exists (fun (sourceOwner, sourceField, sourceMode, operation) ->
                    operation = required
                    && sourceMode = mode
                    && sourceOwner = application.TemplateTypeId
                    && (sourceField = field
                        || application.FieldIds
                           |> List.exists (fun (candidate, concrete) -> candidate = sourceField && concrete = field)))))


    let authenticatedOpaqueRepresentationTakesWithFacts
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (applications: Map<TypeId, HirTypeApplication>)
        (functionApplications: Map<FunctionId, HirFunctionApplication>)
        (opaqueAccessRows: Map<FunctionId, HirOpaqueAccess>)
        functionId
        =
        let access =
            Map.tryFind functionId opaqueAccessRows
            |> Option.orElseWith (fun () ->
                Map.tryFind functionId functionApplications
                |> Option.bind (fun application -> Map.tryFind application.TemplateFunctionId opaqueAccessRows))

        match access with
        | None -> Set.empty
        | Some access when access.Operations.IsEmpty -> Set.empty
        | Some access ->
            typeDefinitions
            |> Map.toSeq
            |> Seq.choose (fun (owner, definition) ->
                match definition.Kind, definition.Fields with
                | HirOpaque _, [ representation ] when
                    opaqueOperationAllowedWithFacts
                        applications
                        access
                        owner
                        representation.FieldId
                        OpaqueDirect
                        AccessTake
                    ->
                    Some(owner, representation.FieldId)
                | _ -> None)
            |> Set.ofSeq


    // A complete product may move one carried field from its root while rebuilding
    // the exact same cleanup owner. This is the aggregate form of `take owner with`:
    // every sibling must be Copy and the one retiring projection must name the same
    // owner, field identity, and cleanup token. Ordinary field extraction never gets
    // this permission because only the enclosing complete product calls this proof.
    let completeCleanupOwnerProductCarrierWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBounds: CopyBounds<TypeId>
        )
        (expression: HirExpression)
        =
        match expression.Kind, Map.tryFind expression.Type typeDefinitions with
        | HirProduct(typeId, values), Some definition when
            typeId = expression.Type
            && exactCleanupOwners.Contains typeId
            && (definition.Kind = HirStruct
                || definition.Kind = HirViewStruct
                || (match definition.Kind with
                    | HirTuple _ -> true
                    | _ -> false))
            && not definition.Fields.IsEmpty
            && definition.Fields.Length = values.Length
            && (values |> List.map fst |> Set.ofList) = (definition.Fields |> List.map _.FieldId |> Set.ofList)
            ->
            let fields =
                definition.Fields
                |> List.map (fun field -> field.FieldId, field.Type)
                |> Map.ofList

            if
                values
                |> List.exists (fun (field, value) -> Map.tryFind field fields <> Some value.Type)
            then
                None
            else
                let carriers =
                    values
                    |> List.choose (fun (field, value) ->
                        match value.Kind with
                        | HirTransfer(true,
                                      cleanup,
                                      ({ Kind = HirField({ Kind = HirLocal local; Type = owner }, projected) } as transferred)) when
                            owner = typeId && projected = field
                            ->
                            Some(field, local, cleanup, transferred)
                        | _ -> None)

                match carriers with
                | [ (field, local, cleanup, transferred) ] when
                    definition.Fields
                    |> List.filter (fun candidate -> candidate.FieldId <> field)
                    |> List.forall (fun candidate ->
                        dispositionCopyUnderWithFacts
                            (builtins, fixedArrays, typeDefinitions, copyBounds)
                            candidate.Type)
                    ->
                    Some(field, local, cleanup, transferred)
                | _ -> None
        | _ -> None


    let private consumesSingleFieldOwnerWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            opaqueRepresentationTakes: Set<TypeId * FieldId>,
            takeParameterLocals: Set<LocalId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBounds: CopyBounds<TypeId>
        )
        cleanupOwner
        allowCleanupOwnerField
        allowOpaqueTake
        expressionType
        (value: HirExpression)
        =
        match value.Kind with
        | HirField({ Kind = HirLocal local; Type = owner }, field) ->
            let dispositionCopy =
                dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, copyBounds)

            let cleanupSafe =
                not (exactCleanupOwners.Contains owner)
                || cleanupOwner = Some(owner, local)
                || allowCleanupOwnerField
                || (allowOpaqueTake
                    && takeParameterLocals.Contains local
                    && opaqueRepresentationTakes.Contains(owner, field))

            Map.tryFind owner typeDefinitions
            |> Option.exists (fun definition ->
                cleanupSafe
                && (definition.Fields
                    |> List.tryFind (fun owned -> owned.FieldId = field)
                    |> Option.exists (fun owned ->
                        owned.Type = expressionType
                        && (definition.Fields
                            |> List.filter (fun candidate -> candidate.FieldId <> field)
                            |> List.forall (fun candidate -> dispositionCopy candidate.Type)))))
        | _ -> false


    // A tuple binding (`let (a, b) = pair;`) or a partial move's split of a plain struct
    // (`let x = o.F;`, PARTIAL-MOVE-RECLAIM-001) declares one binding per field of its hidden
    // aggregate local and then retires that local without dropping it. The retirement is
    // admitted only directly after declarations that project every field of that local
    // exactly once, and only for a tuple or a struct with no cleanup routine and no MustDrop
    // root (its drop is exactly its fields' drops); MIR's aggregate retirement authenticates
    // the same shape. `preceding` lists the earlier statements of the list, latest first.
    let aggregateBindingRetirement
        (exactCleanupOwners: Set<TypeId>)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (preceding: HirStatement list)
        (value: HirExpression)
        =
        let fieldwise (definition: HirTypeDefinition) =
            match definition.Kind with
            | HirTuple _ -> true
            | HirStruct ->
                not definition.MustDropRoot
                && not (exactCleanupOwners.Contains definition.TypeId)
            | _ -> false

        match value.Kind, Map.tryFind value.Type typeDefinitions with
        | HirTransfer(true, None, { Kind = HirLocal tuple }), Some definition when fieldwise definition ->
            let fieldIds = definition.Fields |> List.map _.FieldId

            let projected =
                preceding
                |> List.truncate fieldIds.Length
                |> List.choose (function
                    | HirLocalDeclaration(_,
                                          _,
                                          { Kind = HirField({ Kind = HirLocal root
                                                              Type = rootType },
                                                            field) },
                                          _) when root = tuple && rootType = value.Type -> Some field
                    | _ -> None)

            not fieldIds.IsEmpty
            && projected.Length = fieldIds.Length
            && Set.ofList projected = Set.ofList fieldIds
        | _ -> false


    let rec validTransferExpressionWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            opaqueRepresentationTakes: Set<TypeId * FieldId>,
            takeParameterLocals: Set<LocalId>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBounds: CopyBounds<TypeId>
        )
        cleanupOwner
        allowTransfer
        (expression: HirExpression)
        =
        let consumesCompleteOwner =
            consumesCompleteOwnerWithFacts (builtins, exactCleanupOwners, fields, fixedArrays, typeDefinitions)

        let dispositionCopy =
            dispositionCopyUnderWithFacts (builtins, fixedArrays, typeDefinitions, CopyBounds.concrete)

        let isMustDrop = isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)

        let requiresOwnedDisposition =
            requiresOwnedDispositionWithFacts (builtins, fixedArrays, typeDefinitions)

        let transfersOwnedValue =
            transfersOwnedValueWithFacts (builtins, fixedArrays, typeDefinitions)

        let validTransferExpression =
            validTransferExpressionWithFacts (
                builtins,
                exactCleanupOwners,
                opaqueRepresentationTakes,
                takeParameterLocals,
                fields,
                fixedArrays,
                typeDefinitions,
                copyBounds
            )

        let all allow values =
            values |> List.forall (validTransferExpression cleanupOwner allow)

        let rec containsTransfer (value: HirExpression) =
            let many values = values |> List.exists containsTransfer

            match value.Kind with
            // Borrowing an owned temporary retains its owner in the current scope;
            // the descriptor passed onward does not transfer that ownership.
            | HirUnary(HirBorrowPlace, _) -> false
            | HirTransfer _ -> true
            // The binder's rule (BoundFlow.transferRequirements): a retiring take strands
            // its retirement at a later exit only when it transfers an owned value.
            | HirPass(_, Take, true, _, passed) -> transfersOwnedValue passed.Type
            | HirPass(_, Take, false, _, passed) when isMustDrop passed.Type -> true
            | HirCall _
            | HirCallableCall _
            | HirProduct _
            | HirFixedArray _
            | HirFixedArrayRepeat _
            | HirSumCase _
            | HirBoxCreate _
            | HirInterfaceCall _ when requiresOwnedDisposition true value.Type -> true
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _) -> containsTransfer nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirStructuredCallbackScope(_, values)
            | HirSumCase(_, _, values) -> many values
            | HirCallableCall(callable, _, _, values) -> many (callable :: values)
            | HirBinary(left, _, right) -> containsTransfer left || containsTransfer right
            | HirProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
            | HirFixedArray values -> values |> List.exists containsTransfer
            | HirFixedArrayRepeat(value, _) -> containsTransfer value
            | HirMatch _
            | HirFail _
            | HirCatch _
            | HirAttempt _
            | HirTryResult _ -> false
            | _ -> false

        let rec mayExit (value: HirExpression) =
            let many values = values |> List.exists mayExit

            match value.Kind with
            | HirPanic
            | HirTrap
            | HirFail _
            | HirCall _
            | HirCallableCall _
            | HirBoxCreate _
            | HirInterfaceCall _
            | HirMatch _
            | HirCatch _
            | HirAttempt _
            | HirTryResult _ -> true
            | HirStructuredCallbackScope _ -> true
            // A primitive operation that may panic or trap is an exit (the canonical table, BA4).
            | kind when
                HirOperation.expressionEffect
                    (fun typeId ->
                        Map.tryFind typeId fixedArrays
                        |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                    kind
                |> Option.exists (fun effect -> PrimitiveEffect.mayPanic effect || PrimitiveEffect.mayTrap effect)
                ->
                true
            | HirTransfer(_, _, nested)
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _) -> mayExit nested
            | HirBinary(left, _, right) -> mayExit left || mayExit right
            | HirProduct(_, fields) -> fields |> List.exists (snd >> mayExit)
            | HirFixedArray values -> values |> List.exists mayExit
            | HirFixedArrayRepeat(value, _) -> mayExit value
            | HirSumCase(_, _, values) -> many values
            | _ -> false

        let ordered (values: HirExpression list) =
            not (OwnershipObligations.transferPrecedesExit containsTransfer mayExit values)

        match expression.Kind with
        | HirTransfer(retires, cleanup, value) ->
            let consumesSingleFieldOwner =
                consumesSingleFieldOwnerWithFacts
                    (builtins,
                     exactCleanupOwners,
                     opaqueRepresentationTakes,
                     takeParameterLocals,
                     fixedArrays,
                     typeDefinitions,
                     copyBounds)
                    cleanupOwner
                    false
                    cleanup.IsNone
                    expression.Type
                    value

            allowTransfer
            && value.Type = expression.Type
            && (match retires, cleanup, value.Kind with
                | true, _, HirLocal _ when not (dispositionCopy expression.Type) -> true
                | true, _, _ when consumesSingleFieldOwner -> true
                | false, None, _ -> true
                | _ -> false)
            && validTransferExpression cleanupOwner false value
        | HirOpaquePack(_, value) -> validTransferExpression cleanupOwner allowTransfer value
        | HirErasedPack(_, _, value) -> validTransferExpression cleanupOwner false value
        | HirCall(_, _, _, values)
        | HirBoxCreate(_, _, values)
        | HirInterfaceCall(_, _, _, _, _, values, _) -> ordered values && all false values
        | HirCallableCall(callable, _, _, values) -> ordered (callable :: values) && all false (callable :: values)
        | HirStructuredCallbackScope(_, [ capacity; body; discharge; storage ]) ->
            ordered [ capacity; body; discharge; storage ]
            && validTransferExpression cleanupOwner false capacity
            && (match body.Kind with
                | HirTransfer(true, None, { Kind = HirLocal _ }) -> true
                | _ -> validTransferExpression cleanupOwner true body)
            && (match discharge.Kind with
                | HirTransfer(true, None, { Kind = HirLocal _ }) -> true
                | _ -> validTransferExpression cleanupOwner true discharge)
            && validTransferExpression cleanupOwner false storage
        | HirStructuredCallbackScope _ -> false
        | HirSumCase(_, _, values) -> ordered values && all true values
        | HirFixedArray values -> ordered values && all true values
        | HirFixedArrayRepeat(value, _) -> validTransferExpression cleanupOwner false value
        | HirClosedThunk(_, captures, _, _) ->
            let values = captures |> List.map snd
            ordered values && all true values
        | HirUnary((HirListIntoIter | HirListDischargeRemaining | HirSmallListIntoIter | HirSmallListDischargeRemaining | HirBoxIntoInner | HirSharedRelease | HirWeakRelease | HirRetainedCallbackFinish _),
                   value) -> validTransferExpression cleanupOwner true value
        | HirBinary(left, HirFixedArrayIntoIter, right) ->
            validTransferExpression cleanupOwner true left
            && validTransferExpression cleanupOwner false right
        | HirBinary(left, (HirViewSet | HirViewReplace), right) ->
            ordered [ left; right ]
            && validTransferExpression cleanupOwner false left
            && validTransferExpression cleanupOwner true right
        | HirBinary(left, (HirMutableSpanSplitAt | HirMutableSpanGetDisjointMut), right) ->
            validTransferExpression cleanupOwner false left
            && validTransferExpression cleanupOwner false right
        | HirBinary(left, HirRetainedCallbackStart _, right) ->
            validTransferExpression cleanupOwner false left
            && validTransferExpression cleanupOwner true right
        | HirBinary(left, (HirScopeSpawn _ | HirStructuredChildStart _), right) ->
            validTransferExpression cleanupOwner false left
            && validTransferExpression cleanupOwner true right
        // An explicit `take` pattern over a field of an owned local moves that field out
        // (BA10 with BF-G4A): the subject is the field transfer, which the transfer arm
        // admits only when it consumes its single-field owner.
        | HirIs({ Kind = HirTransfer(true, _, { Kind = HirField _ }) } as subject, _, _, _, _) ->
            validTransferExpression cleanupOwner true subject
        | HirTransfer(_, _, value)
        | HirPass(_, _, _, _, value)
        | HirOpaquePack(_, value)
        | HirErasedPack(_, _, value)
        | HirUnary(_, value)
        | HirField(value, _)
        | HirIs(value, _, _, _, _) -> validTransferExpression cleanupOwner false value
        | HirBinary(left, _, right) ->
            validTransferExpression cleanupOwner false left
            && validTransferExpression cleanupOwner false right
        | HirProduct(_, fields) ->
            let values = fields |> List.map snd

            let reconstructedCarrier =
                completeCleanupOwnerProductCarrierWithFacts
                    (builtins, exactCleanupOwners, fixedArrays, typeDefinitions, copyBounds)
                    expression

            let validField (fieldId: FieldId, value: HirExpression) =
                match reconstructedCarrier, value.Kind with
                | Some(expectedField, _, expectedCleanup, _), HirTransfer(true, cleanup, nested) when
                    fieldId = expectedField && cleanup = expectedCleanup
                    ->
                    consumesSingleFieldOwnerWithFacts
                        (builtins,
                         exactCleanupOwners,
                         opaqueRepresentationTakes,
                         takeParameterLocals,
                         fixedArrays,
                         typeDefinitions,
                         copyBounds)
                        cleanupOwner
                        true
                        false
                        value.Type
                        nested
                    && validTransferExpression cleanupOwner false nested
                | Some(expectedField, _, _, _), _ when fieldId = expectedField -> false
                | _ -> validTransferExpression cleanupOwner true value

            ordered values && List.forall validField fields
        | HirMatch(subject, _, arms, _) ->
            let consumesSubject =
                arms
                |> List.forall (fun arm ->
                    consumesCompleteOwner (cleanupOwner |> Option.map fst) subject.Type arm.Pattern)

            (match subject.Kind with
             | HirTransfer(true, _, { Kind = HirLocal _ }) when consumesSubject ->
                 validTransferExpression cleanupOwner true subject
             | HirTransfer _ -> false
             | _ -> validTransferExpression cleanupOwner false subject)
            && (arms
                |> List.forall (fun arm ->
                    arm.Condition |> Option.forall (validTransferExpression cleanupOwner false)
                    && validTransferExpression cleanupOwner false arm.Value))
        | HirFail(_, value, _, _) -> validTransferExpression cleanupOwner true value
        | HirAttempt(value, _, _, _, _)
        | HirTryResult(value, _, _, _, _, _, _, _) -> validTransferExpression cleanupOwner false value
        | HirCatch(value, _, handler, _) ->
            validTransferExpression cleanupOwner false value
            && validTransferExpression cleanupOwner false handler
        // A value block's statements are validated as statements. Its tail is the
        // block's result, moved into it as the binder's ordinary transfer (a return-like
        // position), so the tail admits that transfer.
        | HirBlockValue(statements, tail) ->
            validTransferStatementsWithFacts
                (builtins,
                 exactCleanupOwners,
                 opaqueRepresentationTakes,
                 takeParameterLocals,
                 fields,
                 fixedArrays,
                 typeDefinitions,
                 copyBounds)
                cleanupOwner
                statements
            && validTransferExpression cleanupOwner true tail
        | _ -> true


    and validTransferStatementsWithFacts
        (
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            opaqueRepresentationTakes: Set<TypeId * FieldId>,
            takeParameterLocals: Set<LocalId>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBounds: CopyBounds<TypeId>
        )
        cleanupOwner
        (statements: HirStatement list)
        =
        let validTransferExpression =
            validTransferExpressionWithFacts (
                builtins,
                exactCleanupOwners,
                opaqueRepresentationTakes,
                takeParameterLocals,
                fields,
                fixedArrays,
                typeDefinitions,
                copyBounds
            )

        let validTransferStatements =
            validTransferStatementsWithFacts
                (builtins,
                 exactCleanupOwners,
                 opaqueRepresentationTakes,
                 takeParameterLocals,
                 fields,
                 fixedArrays,
                 typeDefinitions,
                 copyBounds)
                cleanupOwner

        let validTransferStatement preceding statement =
            let transfersCompleteFieldOwner (value: HirExpression) =
                match value.Kind with
                | HirTransfer(true, cleanup, nested) ->
                    consumesSingleFieldOwnerWithFacts
                        (builtins,
                         exactCleanupOwners,
                         opaqueRepresentationTakes,
                         takeParameterLocals,
                         fixedArrays,
                         typeDefinitions,
                         copyBounds)
                        cleanupOwner
                        false
                        cleanup.IsNone
                        value.Type
                        nested
                | _ -> false

            match statement with
            | HirReturn(_, value, _) -> validTransferExpression cleanupOwner true value
            | HirUse(_, _, _, value, _) -> validTransferExpression cleanupOwner true value
            | HirLocalDeclaration(_, _, value, _) when transfersCompleteFieldOwner value ->
                validTransferExpression cleanupOwner true value
            // A fresh immutable local that takes a whole owned local (a discard `_ = name`
            // moving the owner into its hidden local, FR1 C1) is the top-level transfer an
            // assignment is: the source retires and the new local reclaims it.
            | HirLocalDeclaration(_, false, ({ Kind = HirTransfer(true, _, { Kind = HirLocal _ }) } as value), _) ->
                validTransferExpression cleanupOwner true value
            | HirLocalDeclaration(_, _, value, _) -> validTransferExpression cleanupOwner false value
            | HirExpressionStatement(value, _) when
                aggregateBindingRetirement exactCleanupOwners typeDefinitions preceding value
                ->
                validTransferExpression cleanupOwner true value
            | HirExpressionStatement(value, _) -> validTransferExpression cleanupOwner false value
            | HirAssignment(_, value, _) -> validTransferExpression cleanupOwner true value
            | HirFieldAssignment(target, value, _) ->
                validTransferExpression cleanupOwner false target
                && validTransferExpression cleanupOwner true value
            | HirIf(condition, yes, no, _) ->
                validTransferExpression cleanupOwner false condition
                && validTransferStatements yes
                && validTransferStatements no
            | HirWhile(condition, body, _) ->
                validTransferExpression cleanupOwner false condition
                && validTransferStatements body
            | HirLoop(body, _)
            | HirAwaitFor(body, _)
            | HirBlock(body, _) -> validTransferStatements body
            | _ -> true

        let rec walk preceding remaining =
            match remaining with
            | [] -> true
            | statement :: rest -> validTransferStatement preceding statement && walk (statement :: preceding) rest

        walk [] statements


    let containsBoxWithFacts (boxReachableTypes: Set<TypeId>) _ typeId = boxReachableTypes.Contains typeId


    let invalidTypeDefinitionWithFacts
        (
            boxReachableTypes: Set<TypeId>,
            builtins: BuiltinTypes,
            closureEnvironmentOwners: Set<TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            userTypes: Set<TypeId>
        )
        (definition: HirTypeDefinition)
        =
        let containsBox = containsBoxWithFacts (boxReachableTypes)
        let validType = validTypeWithFacts (builtins, userTypes)
        let allFields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

        let opaqueAllocator =
            match definition.Kind with
            | HirOpaque representation -> representation = builtins.Allocator
            | _ -> false

        allFields.Length <> (allFields |> List.map _.FieldId |> Set.ofList |> Set.count)
        || definition.Cases.Length
           <> (definition.Cases |> List.map _.CaseId |> Set.ofList |> Set.count)
        || (allFields
            |> List.exists (fun field ->
                not (validType field.Type)
                || (field.Type = builtins.Allocator
                    && not opaqueAllocator
                    && not (closureEnvironmentOwners.Contains definition.TypeId))))
        || (not definition.MoveOnlyRoot
            && not definition.MustDropRoot
            && (allFields |> List.exists (fun field -> containsBox Set.empty field.Type)))
        || (match definition.Kind with
            | HirStruct
            | HirViewStruct -> not definition.Cases.IsEmpty
            | HirTuple elements ->
                not definition.Cases.IsEmpty
                || elements.Length <> definition.Fields.Length
                || List.exists2 (fun element field -> element <> field.Type) elements definition.Fields
            | HirEnum
            | HirFlagsEnum ->
                // Flags are tag-only finite scalars. Treating HirFlagsEnum as
                // unconditionally invalid rejected every well-formed flags type.
                not definition.Fields.IsEmpty
                || definition.Cases.IsEmpty
                || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
            | HirUnion -> not definition.Fields.IsEmpty
            | HirFailureSet members ->
                not definition.Fields.IsEmpty
                || members.Length < 2
                || (members |> List.distinct).Length <> members.Length
                || members.Length <> definition.Cases.Length
                || List.exists2
                    (fun member' (case: HirCaseDefinition) -> case.Fields |> List.map _.Type <> [ member' ])
                    members
                    definition.Cases
            | HirOpaque representation when definition.InlineOpaque ->
                definition.Fields.IsEmpty
                || representation <> builtins.Unit
                || not definition.Cases.IsEmpty
            | HirOpaque representation ->
                definition.Fields.Length <> 1
                || definition.Fields.Head.Type <> representation
                || not definition.Cases.IsEmpty
            | HirSmallListIterator owner ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || not (validType owner)
            | HirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
            | HirAtomic payload ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || not (validType payload)
            | HirRawPointer(_, payload) ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || not (validType payload)
            | HirCFunctionPointer(_, parameters, result) ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || (parameters |> List.exists (validType >> not))
                || not (validType result)
            | HirCallable contract ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || definition.MoveOnlyRoot <> CallableContract.moveOnlyRoot contract
                || definition.MustDropRoot <> CallableContract.mustDropRoot contract
                || (contract.MustDrop && contract.Invocation <> Take)
                || (contract.ParameterTypes |> List.exists (validType >> not))
                || not (validType contract.ResultType)
                || (contract.FailureType |> Option.exists (validType >> not))
                || (contract.Scoped && contract.Escaping)
                || contract.ParameterModes.Length <> contract.ParameterTypes.Length
            | HirBox payload
            | HirList payload
            | HirOwnedArray payload
            | HirShared payload
            | HirWeak payload
            | HirAtomic payload
            | HirView payload
            | HirMutView payload
            | HirSpan payload
            | HirMutableSpan payload ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || not (validType payload)
                || payload = builtins.Allocator
            | HirSmallList(payload, storage, capacity) ->
                not definition.Fields.IsEmpty
                || not definition.Cases.IsEmpty
                || not (validType payload)
                || not (fixedArrays.ContainsKey storage)
                || fixedArrays[storage].ElementTypeId <> payload
                || fixedArrays[storage].Length <> capacity
                || payload = builtins.Allocator)

        || FiniteScalarAdmission.invalid
            (IntegerConversion.admitted builtins)
            (match definition.Kind with
             | HirEnum -> true
             | _ -> false)
            (match definition.Kind with
             | HirFlagsEnum -> true
             | _ -> false)
            definition.FiniteScalar
            (definition.Cases
             |> List.map (fun case ->
                 { DiscriminantBits = case.DiscriminantBits
                   FlagsRole = case.FlagsRole
                   HasFields = not case.Fields.IsEmpty }))

    let prepareTypes
        (
            allBodies: HirBody list,
            builtins: BuiltinTypes,
            cExports: Map<FunctionId, string>,
            primitiveTemplateIds: Set<FunctionId>,
            program: HirProgram
        ) : HirTypeFacts * HirSubstitutionState =
        let templates =
            program.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            program.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let constructors =
            program.TypeConstructors
            |> List.map (fun constructor -> constructor.TypeId, constructor)
            |> Map.ofList

        let constructorParameters =
            [ yield! program.TypeTemplates |> List.collect _.Parameters
              yield!
                  program.TypeAliases
                  |> List.collect (fun alias ->
                      alias.Parameters
                      |> List.map (fun parameter ->
                          { TypeId = parameter.TypeId
                            Kind = parameter.Kind }))
              yield! program.FunctionTemplates |> List.collect _.Parameters
              yield! program.Conformances |> List.collect _.Parameters
              yield!
                  program.Interfaces
                  |> List.collect (fun interface' ->
                      { TypeId = interface'.SelfTypeId
                        Kind = interface'.SelfKind }
                      :: (interface'.Parameters
                          @ (interface'.AssociatedConstructors |> List.map fst)
                          @ (interface'.Methods |> List.collect _.Parameters))) ]
            |> List.choose (fun parameter ->
                match parameter.Kind with
                | ConstructorKind arity -> Some(parameter.TypeId, arity)
                | _ -> None)
            |> Map.ofList

        let fixedArrays =
            program.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            program.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let associatedSlots =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.mapi (fun index (slot, _) -> slot, (interface', index)))
            |> Map.ofList

        let associatedConstraints =
            (program.FunctionTemplates
             |> List.collect _.Constraints
             |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (program.TypeTemplates
               |> List.collect _.Constraints
               |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (program.Interfaces
               |> List.collect (fun interface' ->
                   [ yield interface'.SelfTypeId, interface'.InterfaceId, (interface'.Parameters |> List.map _.TypeId)
                     yield!
                         interface'.Constraints
                         |> List.map (fun constraint' ->
                             constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments)
                     yield!
                         interface'.Methods
                         |> List.collect _.Constraints
                         |> List.map (fun constraint' ->
                             constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments) ]))
            @ (program.Conformances
               |> List.collect _.Constraints
               |> List.map (fun constraint' -> constraint'.Subject, constraint'.InterfaceId, constraint'.Arguments))
            @ (program.Conformances
               |> List.map (fun conformance ->
                   conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments))
            |> Set.ofList

        let declaredRuntimeTypes = program.Types |> List.map _.TypeId |> Set.ofList

        let genericAssociatedSubjects =
            [ yield!
                  program.TypeTemplates
                  |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
              yield!
                  program.FunctionTemplates
                  |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
              yield!
                  program.Conformances
                  |> List.collect (fun conformance -> conformance.Parameters |> List.map _.TypeId)
              yield!
                  program.Interfaces
                  |> List.collect (fun interface' ->
                      interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                      @ (interface'.Methods
                         |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))) ]
            |> Set.ofList

        let applicationMetadataFailure =
            let validMapping expected mappings =
                List.length mappings = List.length expected
                && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

            let associatedConstraintCovered subject interfaceId arguments =
                match Map.tryFind subject applications with
                | None -> false
                | Some application ->
                    program.Conformances
                    |> List.exists (fun conformance ->
                        conformance.InterfaceId = interfaceId
                        && conformance.InterfaceArguments = arguments
                        && (conformance.TargetTypeId = application.TemplateTypeId
                            || (match Map.tryFind conformance.TargetTypeId applications with
                                | Some targetApplication ->
                                    targetApplication.TemplateTypeId = application.TemplateTypeId
                                | None -> false)))

            if constructors.Count <> program.TypeConstructors.Length then
                $"constructors {constructors.Count}/{program.TypeConstructors.Length}"
            elif
                program.TypeConstructors
                |> List.exists (fun constructor ->
                    constructor.HoleCount <= 0
                    || Map.containsKey constructor.TemplateTypeId associatedSlots
                    || constructor.HoleCount <> Hkt.constructorArity constructor.Arguments)
            then
                "constructor shape"
            elif templates.Count <> program.TypeTemplates.Length then
                $"templates {templates.Count}/{program.TypeTemplates.Length}"
            elif applications.Count <> program.TypeApplications.Length then
                $"applications {applications.Count}/{program.TypeApplications.Length}"
            elif applicationsByKey.Count <> program.TypeApplications.Length then
                $"application keys {applicationsByKey.Count}/{program.TypeApplications.Length}"
            else
                program.TypeApplications
                |> List.tryPick (fun application ->
                    match Map.tryFind application.TemplateTypeId templates with
                    | None when Map.containsKey application.TemplateTypeId associatedSlots ->
                        let interface', _ = associatedSlots[application.TemplateTypeId]: HirInterface * int

                        if application.Arguments.Length <> interface'.Parameters.Length + 1 then
                            Some $"associated arity #{TypeId.value application.TypeId}"
                        elif
                            application.Concrete
                            && genericAssociatedSubjects.Contains application.Arguments.Head
                        then
                            Some $"associated concrete #{TypeId.value application.TypeId}"
                        elif declaredRuntimeTypes.Contains application.TypeId then
                            Some $"associated runtime #{TypeId.value application.TypeId}"
                        elif not application.FieldIds.IsEmpty then
                            Some $"associated fields #{TypeId.value application.TypeId}"
                        elif not application.CaseIds.IsEmpty then
                            Some $"associated cases #{TypeId.value application.TypeId}"
                        elif
                            not (
                                associatedConstraints.Contains(
                                    application.Arguments.Head,
                                    interface'.InterfaceId,
                                    application.Arguments.Tail
                                )
                                || associatedConstraintCovered
                                    application.Arguments.Head
                                    interface'.InterfaceId
                                    application.Arguments.Tail
                            )
                        then
                            Some
                                $"associated constraint #{TypeId.value application.TypeId} slot=#{TypeId.value application.TemplateTypeId} subject=#{TypeId.value application.Arguments.Head} interface=#{InterfaceId.value interface'.InterfaceId}"
                        else
                            None
                    | None when Map.containsKey application.TemplateTypeId constructorParameters -> None
                    | None when
                        application.TemplateTypeId = builtins.Box
                        || application.TemplateTypeId = builtins.View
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
                        || application.TemplateTypeId = builtins.SmallList
                        ->
                        None
                    | None ->
                        Some
                            $"unknown template #{TypeId.value application.TemplateTypeId} app=#{TypeId.value application.TypeId}"
                    | Some template ->
                        let fields =
                            template.Definition.Fields
                            @ (template.Definition.Cases |> List.collect _.Fields)
                            |> List.map _.FieldId

                        if application.Arguments.Length <> template.Parameters.Length then
                            Some $"template arity {template.Definition.Name}"
                        elif List.contains builtins.Allocator application.Arguments then
                            Some $"allocator argument {template.Definition.Name}"
                        elif
                            not (validMapping fields application.FieldIds)
                            || not (validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds)
                        then
                            Some $"field map {template.Definition.Name}"
                        else
                            None)
                |> Option.defaultValue ""

        let validApplicationMetadata = applicationMetadataFailure = ""

        let callableTypesById =
            program.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callableTypesByShape =
            { ByShape =
                callableTypesById
                |> Map.toList
                |> List.map (fun (typeId, contract) -> contract, typeId)
                |> Map.ofList
              Classifier =
                let typeParameters = HirFacts.typeParameters program

                let views =
                    program.Types @ (program.TypeTemplates |> List.map _.Definition)
                    |> List.map (fun definition -> definition.TypeId, HirTypeDefinition.borrowView definition)
                    |> Map.ofList

                SemanticBorrowTypes.virtualCatalog
                    builtins
                    typeParameters.Contains
                    (fun typeId -> Map.tryFind typeId views)
                    (fun typeId ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array -> array.ElementTypeId, ConstantExtent.isZero array.Length))
                    (fun typeId ->
                        Map.tryFind typeId applications
                        |> Option.map (fun application -> application.TemplateTypeId, application.Arguments))
                    (fun typeId ->
                        Map.tryFind typeId templates
                        |> Option.map (fun template ->
                            template.Parameters |> List.map _.TypeId, HirTypeDefinition.borrowView template.Definition))
                |> BorrowClassifier.createVirtual }

        let tupleTypesById =
            program.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | HirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let tupleTypesByShape =
            tupleTypesById
            |> Map.toList
            |> List.map (fun (typeId, elements) -> elements, typeId)
            |> Map.ofList

        let constantParameters =
            [ yield! program.TypeTemplates |> List.collect _.Parameters
              yield! program.FunctionTemplates |> List.collect _.Parameters
              yield! program.Conformances |> List.collect _.Parameters
              yield! program.Interfaces |> List.collect _.Parameters
              yield!
                  program.Interfaces
                  |> List.collect (fun value -> value.Methods |> List.collect _.Parameters) ]
            |> List.map (fun parameter -> parameter.TypeId, parameter.Kind)
            |> Map.ofList

        let scalarCatalog, scalarNormalization, scalarProblems =
            constantNormalization program constantParameters

        let activeAssociatedSubstitutions =
            { ActiveAssociated = HashSet<TypeId * TypeId list>()
              Builtins = builtins
              Context = program.Context
              Catalog = scalarCatalog
              Normalization = scalarNormalization
              Interfaces =
                program.Interfaces
                |> List.map (fun interface' -> interface'.InterfaceId, interface')
                |> Map.ofList
              Constants =
                program.ConstantArguments
                |> List.map (fun argument -> argument.TypeId, argument.Term)
                |> Map.ofList
              ConstantIdentities =
                program.ConstantArguments
                |> List.map (fun argument -> argument.Term, argument.TypeId)
                |> Map.ofList
              Parameters = constantParameters
              Budget = Meta.constantBudget ()
              Failures = scalarProblems }

        match
            Meta.validateConstantInventoryWithSelections
                (SemanticTypeCatalog.validAssociatedConstantSelection scalarCatalog)
                activeAssociatedSubstitutions.Budget
                builtins
                constantParameters
                program.ConstantArguments
        with
        | Ok() -> ()
        | Error problem -> activeAssociatedSubstitutions.Failures.Add problem

        for array in program.FixedArrays do
            match array.Length with
            | KnownExtent _ -> ()
            | DependentExtent identity ->
                let valid =
                    match Map.tryFind identity activeAssociatedSubstitutions.Constants with
                    | Some term -> term.ValueType = builtins.USize
                    | None -> Map.tryFind identity constantParameters = Some(ConstKind builtins.USize)

                if not valid then
                    activeAssociatedSubstitutions.Failures.Add
                        { Id = "HIR014"
                          Category = Semantic
                          Stage = "HIR"
                          FileId = None
                          Range = None
                          Message = "dependent extent is not a declared usize constant identity"
                          Related = []
                          Fixes = []
                          Notes = [] }

        let declaredTypeDefinitions =
            program.Types @ (program.TypeTemplates |> List.map _.Definition)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let substitute =
            substituteWithFacts (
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

        let selectExactConformanceIn =
            selectExactConformanceInWithFacts (applications, constructors, fixedArrays, program)

        let materializedApplications =
            (if validApplicationMetadata then
                 program.TypeApplications
             else
                 [])
            |> List.choose (fun application ->
                let builtin =
                    if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                        Some("Box", HirBox application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                        Some("View", HirView application.Arguments.Head)
                    elif
                        application.TemplateTypeId = builtins.MutView
                        && application.Arguments.Length = 1
                    then
                        Some("MutView", HirMutView application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                        Some("Span", HirSpan application.Arguments.Head)
                    elif
                        application.TemplateTypeId = builtins.MutableSpan
                        && application.Arguments.Length = 1
                    then
                        Some("MutableSpan", HirMutableSpan application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                        Some("List", HirList application.Arguments.Head)
                    elif
                        application.TemplateTypeId = builtins.SmallListIterator
                        && application.Arguments.Length = 1
                    then
                        Some("<SmallList.IntoIter>", HirSmallListIterator application.Arguments.Head)
                    elif
                        application.TemplateTypeId = builtins.OwnedArray
                        && application.Arguments.Length = 1
                    then
                        Some("OwnedArray", HirOwnedArray application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.Shared && application.Arguments.Length = 1 then
                        Some("Shared", HirShared application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.Weak && application.Arguments.Length = 1 then
                        Some("Weak", HirWeak application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.Atomic && application.Arguments.Length = 1 then
                        Some("Atomic", HirAtomic application.Arguments.Head)
                    elif application.TemplateTypeId = builtins.Ptr && application.Arguments.Length = 1 then
                        Some("Ptr", HirRawPointer(ReadPointer, application.Arguments.Head))
                    elif application.TemplateTypeId = builtins.MutPtr && application.Arguments.Length = 1 then
                        Some("MutPtr", HirRawPointer(MutablePointer, application.Arguments.Head))
                    elif
                        application.TemplateTypeId = builtins.NullablePtr
                        && application.Arguments.Length = 1
                    then
                        Some("NullablePtr", HirRawPointer(NullableReadPointer, application.Arguments.Head))
                    elif
                        application.TemplateTypeId = builtins.NullableMutPtr
                        && application.Arguments.Length = 1
                    then
                        Some("NullableMutPtr", HirRawPointer(NullableMutablePointer, application.Arguments.Head))
                    elif application.TemplateTypeId = builtins.Out && application.Arguments.Length = 1 then
                        Some("Out", HirRawPointer(OutValue, application.Arguments.Head))
                    elif application.TemplateTypeId = builtins.OutPtr && application.Arguments.Length = 1 then
                        Some("OutPtr", HirRawPointer(OutPointer, application.Arguments.Head))
                    elif application.TemplateTypeId = builtins.Uninit && application.Arguments.Length = 1 then
                        Some("Uninit", HirRawPointer(Uninitialized, application.Arguments.Head))
                    elif
                        application.TemplateTypeId = builtins.SmallList
                        && application.Arguments.Length = 2
                    then
                        program.FixedArrays
                        |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                        |> Option.map (fun storage ->
                            "SmallList", HirSmallList(application.Arguments[0], storage.TypeId, storage.Length))
                    else
                        None

                if builtin.IsSome then
                    let name, kind = builtin.Value

                    // The root flags come from the one builtin ownership table (BA4).
                    let moveOnlyRoot, mustDropRoot =
                        match HirTypeDefinition.ownershipRepresentation kind false with
                        | BuiltinRepresentation(identity, _) ->
                            OwnershipObligations.builtinMoveOnlyRoot identity,
                            OwnershipObligations.builtinMustDropRoot identity
                        | ErasedRepresentation
                        | OpaqueRepresentation _
                        | DeclaredRepresentation -> true, false

                    Some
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
                else
                    templates
                    |> Map.tryFind application.TemplateTypeId
                    |> Option.map (fun template ->
                        let directSubstitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let structuralSubstitution =
                            program.TypeApplications
                            |> List.fold
                                (fun substitution typeApplication ->
                                    let replacement = substitute directSubstitution typeApplication.TypeId

                                    if replacement = typeApplication.TypeId then
                                        substitution
                                    else
                                        Map.add typeApplication.TypeId replacement substitution)
                                directSubstitution

                        let substitution =
                            template.Constraints
                            |> List.fold
                                (fun substitution constraint' ->
                                    match
                                        Map.tryFind constraint'.InterfaceId activeAssociatedSubstitutions.Interfaces
                                    with
                                    | Some interface' ->
                                        let arguments =
                                            substitute directSubstitution constraint'.Subject
                                            :: (constraint'.Arguments |> List.map (substitute directSubstitution))

                                        let genericArguments =
                                            interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)

                                        interface'.AssociatedTypes
                                        |> List.mapi (fun index (slot, _) -> slot, index)
                                        |> List.fold
                                            (fun substitution (slot, index) ->
                                                let specialized =
                                                    match arguments with
                                                    | subject :: interfaceArguments ->
                                                        selectExactConformanceIn
                                                            declaredTypeDefinitions
                                                            []
                                                            subject
                                                            interface'.InterfaceId
                                                            interfaceArguments
                                                        |> Option.bind (fun (conformance, bindings) ->
                                                            conformance.AssociatedTypes
                                                            |> List.tryItem index
                                                            |> Option.map (substitute bindings))
                                                    | _ -> None
                                                    |> Option.orElseWith (fun () ->
                                                        applicationsByKey
                                                        |> Map.tryFind (slot, arguments)
                                                        |> Option.map _.TypeId)

                                                match specialized with
                                                | None -> substitution
                                                | Some associated ->
                                                    let substitution = Map.add slot associated substitution

                                                    match
                                                        applicationsByKey |> Map.tryFind (slot, genericArguments)
                                                    with
                                                    | Some generic when generic.TypeId <> associated ->
                                                        Map.add generic.TypeId associated substitution
                                                    | _ -> substitution)
                                            substitution
                                    | None -> substitution)
                                structuralSubstitution

                        let fieldIds = application.FieldIds |> Map.ofList
                        let caseIds = application.CaseIds |> Map.ofList

                        let lowerField (field: HirFieldDefinition) =
                            { field with
                                FieldId = fieldIds[field.FieldId]
                                Type = substitute substitution field.Type }

                        let definition =
                            { template.Definition with
                                TypeId = application.TypeId
                                Kind =
                                    match template.Definition.Kind with
                                    | HirOpaque representation -> HirOpaque(substitute substitution representation)
                                    | kind -> kind
                                Fields = template.Definition.Fields |> List.map lowerField
                                Cases =
                                    template.Definition.Cases
                                    |> List.map (fun case ->
                                        { case with
                                            CaseId = caseIds[case.CaseId]
                                            Fields = case.Fields |> List.map lowerField }) }

                        let definition =
                            match definition.Kind with
                            | HirCallable contract ->
                                { definition with
                                    MoveOnlyRoot = CallableContract.moveOnlyRoot contract
                                    MustDropRoot = CallableContract.mustDropRoot contract }
                            | _ -> definition

                        program.Types
                        |> List.tryFind (fun value -> value.TypeId = application.TypeId)
                        |> Option.map (fun value ->
                            { definition with
                                MoveOnlyRoot = value.MoveOnlyRoot
                                MustDropRoot = value.MustDropRoot
                                NoSendRoot = value.NoSendRoot
                                NoSuspendRoot = value.NoSuspendRoot
                                EmptyCaseUpdateEligible = value.EmptyCaseUpdateEligible })
                        |> Option.defaultValue definition))

        let rawProgramTypes = program.Types @ materializedApplications

        // The empty-case update fact is checked here, before the MoveOnlyRoot closure below,
        // so a freshly lowered program's fact is checked against its declared roots (R2-5).
        let invalidEmptyCaseUpdateFacts =
            rawProgramTypes
            |> List.exists (HirTypeDefinition.emptyCaseUpdateFactAdmissible >> not)

        let rawTypeDefinitions =
            rawProgramTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rawTypeIds = Seq.append rawTypeDefinitions.Keys fixedArrays.Keys

        let structuralChildren (definitions: Map<TypeId, HirTypeDefinition>) typeId =
            match Map.tryFind typeId definitions with
            | Some { Kind = HirSmallList(payload, _, _) } -> [ payload ]
            | Some definition ->
                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                |> List.map _.Type
            | None when
                fixedArrays.ContainsKey typeId
                && not (ConstantExtent.isZero fixedArrays[typeId].Length)
                ->
                [ fixedArrays[typeId].ElementTypeId ]
            | None -> []

        let moveOnlyTypes =
            SemanticTypeGraph.typesReaching
                rawTypeIds
                (structuralChildren rawTypeDefinitions)
                (rawProgramTypes
                 |> Seq.choose (fun definition ->
                     if
                         definition.MoveOnlyRoot
                         || (match definition.Kind with
                             | HirBox _
                             | HirMutView _
                             | HirMutableSpan _
                             | HirList _
                             | HirOwnedArray _ -> true
                             | HirCallable contract -> contract.Invocation = Take
                             | _ -> false)
                     then
                         Some definition.TypeId
                     else
                         None))

        let programTypes =
            rawProgramTypes
            |> List.map (fun definition ->
                if definition.MoveOnlyRoot || not (moveOnlyTypes.Contains definition.TypeId) then
                    definition
                else
                    { definition with MoveOnlyRoot = true })

        let typeDefinitions =
            programTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let validCompilerPrimitiveContract primitive (body: HirBody) =
            let bodyPresenceValid =
                Map.tryFind body.FunctionId (HirPrimitiveAuthority.bodyPresence program.PrimitiveAuthority)
                |> Option.exists ((=) (not body.Statements.IsEmpty))

            let validate =
                match primitive with
                | SuspendExecution -> CompilerPrimitiveContract.validSuspendExecution builtins.I32
                | ProcessArgumentCount
                | ProcessArgument ->
                    CompilerPrimitiveContract.validProcessArguments primitive builtins.USize (fun typeId ->
                        programTypes
                        |> List.exists (fun definition ->
                            definition.TypeId = typeId
                            && match definition.Kind with
                               | HirSpan element -> element = builtins.U8 || element = builtins.U16
                               | _ -> false))

            validate
                { GenericArity =
                    if primitiveTemplateIds.Contains body.FunctionId then
                        1
                    else
                        0
                  OwnerType = body.OwnerTypeId
                  IsCleanup = body.IsCleanup
                  HasReceiver = body.HasReceiver
                  UnsafeCallerObligation = body.UnsafeCallerObligation
                  CExported = cExports.ContainsKey body.FunctionId
                  ParameterRoles = body.Parameters |> List.map _.Role
                  ParameterModes = body.Parameters |> List.map _.Mode
                  ParameterTypes = body.Parameters |> List.map _.Type
                  ResultType = body.ResultType
                  FailureType = body.FailureType
                  Pure = body.Pure
                  NoAlloc = body.NoAlloc
                  NonBlocking = body.NonBlocking
                  Effects = body.Effects
                  Blocking = body.Blocking
                  ActualExecution = body.ActualExecution
                  PublishedExecution = body.PublishedExecution
                  HasBody = bodyPresenceValid }

        let invalidPrimitiveShape =
            allBodies
            |> List.exists (fun body ->
                match body.CompilerPrimitive with
                | Some primitive -> not (validCompilerPrimitiveContract primitive body)
                | None -> false)

        let typeIds =
            Seq.append typeDefinitions.Keys fixedArrays.Keys
            |> Set.ofSeq
            |> Set.add builtins.StringView

        let relationChildren = structuralChildren typeDefinitions

        let viewTypes =
            SemanticTypeGraph.typesReaching
                typeIds
                relationChildren
                (seq {
                    yield builtins.StringView

                    for definition in programTypes do
                        if
                            definition.Kind = HirViewStruct
                            || (match definition.Kind with
                                | HirView _
                                | HirMutView _
                                | HirSpan _
                                | HirMutableSpan _ -> true
                                | _ -> false)
                            || (relationChildren definition.TypeId |> List.contains builtins.StringView)
                        then
                            yield definition.TypeId
                })

        // A collection, single-value owner or claim holds its payload, and keeps the
        // payload's borrows while it lives (CARRIED-LOAN-CONTAINERS-001); MIR's
        // MirFacts.borrowReachableTypes follows the same payload list. A raw pointer's
        // provenance is the unsafe code's obligation: only fields, fixed arrays and an
        // owned array make their holder carry it.
        let payloadViewTypes =
            SemanticTypeGraph.typesReaching
                typeIds
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirTuple elements } -> elements @ relationChildren typeId
                    | Some { Kind = (HirList payload | HirSmallListIterator payload | HirOwnedArray payload | HirBox payload | HirShared payload | HirWeak payload | HirAtomic payload) } ->
                        [ payload ]
                    | _ -> relationChildren typeId)
                viewTypes

        let relationTypes =
            SemanticTypeGraph.typesReaching
                typeIds
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = HirOwnedArray payload } -> [ payload ]
                    | _ -> relationChildren typeId)
                (seq {
                    yield! viewTypes

                    for definition in programTypes do
                        match definition.Kind with
                        | HirRawPointer((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer), _) ->
                            yield definition.TypeId
                        | _ -> ()
                })
            |> Set.union payloadViewTypes

        let fieldNames =
            programTypes
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field.Name)
            |> Map.ofList

        let cases =
            programTypes
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let facts: HirTypeFacts =
            { Templates = templates
              Applications = applications
              ApplicationsByKey = applicationsByKey
              Constructors = constructors
              FixedArrays = fixedArrays
              FixedArraysByKey = fixedArraysByKey
              AssociatedSlots = associatedSlots
              ValidApplicationMetadata = validApplicationMetadata
              ApplicationMetadataFailure = applicationMetadataFailure
              CallableTypesById = callableTypesById
              CallableTypesByShape = callableTypesByShape
              TupleTypesById = tupleTypesById
              TupleTypesByShape = tupleTypesByShape
              DeclaredTypeDefinitions = declaredTypeDefinitions
              ProgramTypes = programTypes
              TypeDefinitions = typeDefinitions
              InvalidPrimitiveShape = invalidPrimitiveShape
              InvalidEmptyCaseUpdateFacts = invalidEmptyCaseUpdateFacts
              TypeIds = typeIds
              ViewTypes = viewTypes
              RelationTypes = relationTypes
              FieldNames = fieldNames
              Cases = cases }

        facts, activeAssociatedSubstitutions

    let indexNormalized
        (
            applications: Map<TypeId, HirTypeApplication>,
            builtins: BuiltinTypes,
            constructors: Map<TypeId, SemanticTypeConstructor>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            program: HirProgram,
            programTypes: HirTypeDefinition list,
            typeDefinitions: Map<TypeId, HirTypeDefinition>
        ) : HirNormalizedTypeFacts =
        let allBodies = program.Bodies @ (program.FunctionTemplates |> List.map _.Body)

        let symbolicTypeApplications =
            program.TypeApplications
            |> List.map _.TypeId
            |> List.filter (typeDefinitions.ContainsKey >> not)

        let typeIdentities =
            (programTypes |> List.map _.TypeId)
            @ symbolicTypeApplications
            @ (program.FixedArrays |> List.map _.TypeId)
            @ (program.TypeTemplates |> List.map (fun template -> template.Definition.TypeId))
            @ (program.TypeTemplates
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
                       @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                       @ (interface'.Methods
                          |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

        let opaqueTypeIdentities = program.OpaqueInterfaces |> List.map _.TypeId

        let userTypes =
            Set.union (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)

        let mutable typeIdentityDeclarations: (string * TypeId) list = []

        let typeIdentityCount =
            let typeTemplateParameters =
                program.TypeTemplates
                |> List.map (fun template ->
                    template.Definition.TypeId, (template.Parameters |> List.map _.TypeId |> Set.ofList))
                |> Map.ofList

            let applicationTemplates =
                program.TypeApplications
                |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                |> Map.ofList

            let functionApplicationTemplates =
                program.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                |> Map.ofList

            let templateFunction functionId =
                Map.tryFind functionId functionApplicationTemplates
                |> Option.defaultValue functionId

            let ownerParameters owner =
                let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

            let rec closedTargetsExpression (expression: HirExpression) =
                let many values =
                    values |> List.collect closedTargetsExpression

                match expression.Kind with
                | HirFunctionAddress target -> [ target ]
                | HirClosedThunk(target, captures, _, _) ->
                    target :: (captures |> List.collect (snd >> closedTargetsExpression))
                | HirCall(target, _, _, values) -> target :: many values
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirSumCase(_, _, values)
                | HirFixedArray values -> many values
                | HirListReserve(left, right, _)
                | HirListAdd(_, left, right, _, _, _, _)
                | HirBinary(left, _, right)
                | HirCatch(left, _, right, _) -> many [ left; right ]
                | HirSmallListSet(first, second, third, _, _, _, _) -> many [ first; second; third ]
                | HirTransfer(_, _, value)
                | HirPass(_, _, _, _, value)
                | HirOpaquePack(_, value)
                | HirErasedPack(_, _, value)
                | HirUnary(_, value)
                | HirField(value, _)
                | HirIs(value, _, _, _, _)
                | HirFail(_, value, _, _)
                | HirAttempt(value, _, _, _, _)
                | HirTryResult(value, _, _, _, _, _, _, _)
                | HirAwait(_, value)
                | HirFixedArrayRepeat(value, _) -> closedTargetsExpression value
                | HirProduct(_, fields) -> fields |> List.collect (snd >> closedTargetsExpression)
                | HirMatch(subject, _, arms, _) ->
                    closedTargetsExpression subject
                    @ (arms
                       |> List.collect (fun arm ->
                           (arm.Condition |> Option.toList |> List.collect closedTargetsExpression)
                           @ closedTargetsExpression arm.Value))
                | HirBlockValue(statements, tail) -> deferredTargets statements @ closedTargetsExpression tail
                | _ -> []

            and deferredTargets statements =
                statements
                |> List.collect (function
                    | HirLocalDeclaration(_, _, value, _)
                    | HirAssignment(_, value, _)
                    | HirExpressionStatement(value, _)
                    | HirReturn(_, value, _)
                    | HirUse(_, _, _, value, _) -> closedTargetsExpression value
                    | HirFieldAssignment(left, right, _) -> closedTargetsExpression left @ closedTargetsExpression right
                    | HirIf(condition, yes, no, _) -> closedTargetsExpression condition @ deferredTargets (yes @ no)
                    | HirWhile(condition, body, _) -> closedTargetsExpression condition @ deferredTargets body
                    | HirDefer(_, target, _, _) -> [ target ]
                    | HirLoop(body, _)
                    | HirAwaitFor(body, _)
                    | HirBlock(body, _) -> deferredTargets body
                    | _ -> [])

            let deferredParents =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    deferredTargets template.Body.Statements
                    |> List.map templateFunction
                    |> List.filter ((<>) template.Body.FunctionId)
                    |> List.map (fun target -> target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                |> List.groupBy fst
                |> List.map (fun (target, parents) -> target, (parents |> List.map snd |> Set.unionMany))
                |> Map.ofList

            let conformanceParents =
                program.Conformances
                |> List.collect (fun conformance ->
                    conformance.MethodBindings
                    |> List.map (fun { Target = implementation } ->
                        templateFunction implementation, (conformance.Parameters |> List.map _.TypeId |> Set.ofList)))
                |> Map.ofList

            // Defaults bind in their declaring interface's parameter scope, just
            // as inherent methods inherit their type owner's parameters. Count
            // those existing identities once, only for one exact ordered parent
            // binding. A duplicate target or mismatched vector receives no
            // exemption; independent callable verification checks its contract.
            let defaultParents =
                program.Interfaces
                |> List.collect (fun interface' ->
                    interface'.Methods
                    |> List.choose (fun method' ->
                        method'.DefaultImplementation
                        |> Option.map (fun target ->
                            target,
                            interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)
                            @ (interface'.AssociatedTypes |> List.map fst)
                            @ (interface'.AssociatedConstructors |> List.map (fst >> _.TypeId))
                            @ (method'.Parameters |> List.map _.TypeId))))
                |> List.groupBy fst
                |> List.choose (fun (target, parents) ->
                    match parents with
                    | [ _, inherited ] ->
                        program.FunctionTemplates
                        |> List.filter (fun template -> template.Body.FunctionId = target)
                        |> List.tryExactlyOne
                        |> Option.filter (fun template -> (template.Parameters |> List.map _.TypeId) = inherited)
                        |> Option.map (fun _ -> target, Set.ofList inherited)
                    | _ -> None)
                |> Map.ofList

            let functionDeclarations =
                program.FunctionTemplates
                |> List.collect (fun template ->
                    let inherited =
                        (template.Body.OwnerTypeId
                         |> Option.map ownerParameters
                         |> Option.defaultValue Set.empty)
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId deferredParents
                            |> Option.defaultValue Set.empty
                        )
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId conformanceParents
                            |> Option.defaultValue Set.empty
                        )
                        |> Set.union (
                            Map.tryFind template.Body.FunctionId defaultParents
                            |> Option.defaultValue Set.empty
                        )

                    template.Parameters
                    |> List.map (fun parameter -> template.Body.FunctionId, template.Body.Origin, parameter.TypeId)
                    |> List.filter (fun (_, _, parameter) -> not (inherited.Contains parameter)))

            typeIdentityDeclarations <-
                [ yield! programTypes |> List.map (fun definition -> "type", definition.TypeId)
                  yield! symbolicTypeApplications |> List.map (fun typeId -> "application", typeId)
                  yield! program.FixedArrays |> List.map (fun array -> "array", array.TypeId)
                  yield!
                      program.TypeTemplates
                      |> List.map (fun template -> "template", template.Definition.TypeId)
                  yield!
                      program.TypeTemplates
                      |> List.collect (fun template ->
                          template.Parameters
                          |> List.map (fun parameter -> $"type-generic:{template.Definition.Name}", parameter.TypeId))
                  yield!
                      program.TypeAliases
                      |> List.collect (fun alias ->
                          alias.Parameters
                          |> List.map (fun parameter -> "alias-generic", parameter.TypeId))
                  yield!
                      functionDeclarations
                      |> List.map (fun (functionId, origin, parameter) ->
                          $"function-generic#{FunctionId.value functionId}@{origin.Start}/parents={Map.tryFind functionId deferredParents
                                                                                                   |> Option.defaultValue Set.empty
                                                                                                   |> Set.map TypeId.value}",
                          parameter)
                  yield!
                      program.Conformances
                      |> List.collect (fun conformance ->
                          conformance.Parameters
                          |> List.map (fun parameter ->
                              $"conformance-generic#{ConformanceId.value conformance.ConformanceId}/members={conformance.MethodBindings |> List.map (_.Target >> FunctionId.value)}",
                              parameter.TypeId))
                  yield!
                      program.Interfaces
                      |> List.collect (fun interface' ->
                          (interface'.Parameters
                           |> List.map (fun parameter -> "interface-generic", parameter.TypeId))
                          @ (interface'.Methods
                             |> List.collect (fun method' ->
                                 method'.Parameters
                                 |> List.map (fun parameter -> "method-generic", parameter.TypeId))))
                  yield!
                      program.Interfaces
                      |> List.collect (fun interface' ->
                          ("interface", interface'.SelfTypeId)
                          :: ((interface'.AssociatedTypes |> List.map (fun (typeId, _) -> "associated", typeId))
                              @ (interface'.AssociatedConstructors
                                 |> List.map (fun (constructor, _) -> "constructor", constructor.TypeId))))
                  yield! opaqueTypeIdentities |> List.map (fun typeId -> "opaque", typeId) ]

            typeIdentityDeclarations.Length

        // Type names are unique per declaring module (MD1 records, or the import's resolved key):
        // two modules may declare the same name, one module may not. A closure environment is
        // unique by its generated origin instead (decision ID1).
        let declaredTypeNames =
            (program.Types |> List.map (fun definition -> definition.TypeId, definition.Name))
            @ (program.TypeTemplates
               |> List.map (fun template -> template.Definition.TypeId, template.Definition.Name))
            |> List.filter (fun (_, name) -> not (name.StartsWith("<", System.StringComparison.Ordinal)))
            |> List.map (fun (typeId, name) -> Map.tryFind typeId program.TypeModules, name)
            |> List.filter (fst >> Option.forall (HirTypeModules.isClosureEnvironment >> not))

        let typeDefinitions =
            (programTypes @ (program.TypeTemplates |> List.map _.Definition))
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let boundaryApplicationTemplates =
            program.TypeApplications
            |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
            |> Map.ofList

        let allocatorConstrainedTypes =
            program.FunctionTemplates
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

        let copyBoundTypes = HirFacts.copyBoundTypes program

        let fields =
            programTypes
            |> List.collect (fun definition ->
                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
            |> Map.ofList

        let cases =
            programTypes
            |> List.collect (fun definition ->
                definition.Cases
                |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
            |> Map.ofList

        let validType = validTypeWithFacts (builtins, userTypes)

        let invalidFixedArrays =
            fixedArrays.Count <> program.FixedArrays.Length
            || (program.FixedArrays
                |> List.map (fun array -> array.ElementTypeId, array.Length)
                |> Set.ofList
                |> Set.count)
               <> program.FixedArrays.Length
            || (program.FixedArrays
                |> List.exists (fun array -> array.TypeId = array.ElementTypeId || not (validType array.ElementTypeId)))

        let interfaceIds = program.Interfaces |> List.map _.InterfaceId |> Set.ofList
        let conformanceIds = program.Conformances |> List.map _.ConformanceId |> Set.ofList

        let interfacesById =
            program.Interfaces
            |> List.map (fun value -> value.InterfaceId, value)
            |> Map.ofList

        let opaqueByType =
            program.OpaqueInterfaces
            |> List.map (fun opaque -> opaque.TypeId, opaque)
            |> Map.ofList

        let erasedByType =
            program.ErasedInterfaces
            |> List.map (fun erased -> erased.TypeId, erased)
            |> Map.ofList

        let interfaceMethods =
            program.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        let bodySignatures =
            (allBodies
             |> List.map (fun body ->
                 body.FunctionId,
                 (body.Parameters |> List.map _.Mode,
                  body.Parameters |> List.map _.Type,
                  body.ResultType,
                  body.FailureType)))
            @ (program.ImportedFunctions
               |> List.map (fun imported ->
                   imported.FunctionId,
                   (imported.ParameterModes, imported.ParameterTypes, imported.ResultType, imported.FailureType)))
            |> Map.ofList

        let bodyGenericParameters =
            program.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template.Parameters)
            |> Map.ofList

        let bodiesById =
            allBodies |> List.map (fun body -> body.FunctionId, body) |> Map.ofList

        let ordinaryBodiesById =
            program.Bodies |> List.map (fun body -> body.FunctionId, body) |> Map.ofList

        let isBox = isBoxWithFacts (typeDefinitions)
        let isMustDrop = isMustDropWithFacts (builtins, fixedArrays, typeDefinitions)
        let validType = validTypeWithFacts (builtins, userTypes)

        let invalidOpaqueMetadata =
            opaqueByType.Count <> program.OpaqueInterfaces.Length
            || (program.OpaqueInterfaces
                |> List.exists (fun opaque ->
                    match
                        Map.tryFind opaque.InterfaceId interfacesById, Map.tryFind opaque.FunctionId ordinaryBodiesById
                    with
                    | Some interface', Some body ->
                        opaque.InterfaceArguments.Length <> interface'.Parameters.Length
                        || not interface'.AssociatedTypes.IsEmpty
                        || not interface'.AssociatedConsts.IsEmpty
                        || not interface'.AssociatedRelations.IsEmpty
                        || (opaque.InterfaceArguments |> List.exists (validType >> not))
                        || not (validType opaque.ImplementerTypeId)
                        || opaque.ImplementerTypeId = opaque.TypeId
                        || isMustDrop opaque.ImplementerTypeId
                        || isBox opaque.ImplementerTypeId
                        || body.ResultType <> opaque.TypeId
                        || not (
                            program.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = opaque.ImplementerTypeId
                                && conformance.InterfaceId = opaque.InterfaceId
                                && conformance.InterfaceArguments = opaque.InterfaceArguments)
                        )
                    | _ -> true))

        let erasedIds = program.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let semanticTypeChildren =
            semanticTypeChildrenWithFacts (applications, constructors, fixedArrays, typeDefinitions)

        let containsInterfaceSelf =
            SemanticTypeGraph.containment userTypes semanticTypeChildren
            |> SemanticTypeGraph.contains

        let validType = validTypeWithFacts (builtins, userTypes)

        let invalidErasedMetadata =
            erasedByType.Count <> program.ErasedInterfaces.Length
            || (programTypes
                |> List.filter (fun definition ->
                    match definition.Kind with
                    | HirErasedInterface _ -> true
                    | _ -> false)
                |> List.map _.TypeId
                |> Set.ofList)
               <> erasedIds
            || (program.ErasedInterfaces
                |> List.exists (fun erased ->
                    match Map.tryFind erased.TypeId typeDefinitions, Map.tryFind erased.InterfaceId interfacesById with
                    | Some definition, Some interface' ->
                        definition.Kind <> HirErasedInterface erased.InterfaceId
                        || not definition.Fields.IsEmpty
                        || not definition.Cases.IsEmpty
                        || erased.InterfaceArguments.Length <> interface'.Parameters.Length
                        || not erased.InterfaceArguments.IsEmpty
                        || (erased.InterfaceArguments |> List.exists (validType >> not))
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
                                || containsInterfaceSelf interface'.SelfTypeId method'.ResultType
                                || (method'.ParameterTypes.Tail
                                    |> List.exists (containsInterfaceSelf interface'.SelfTypeId))))
                    | _ -> true))

        let invalidErasedTypePositions =
            not (Set.intersect erasedIds (program.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList)).IsEmpty
            || (programTypes
                |> List.exists (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> erasedIds.Contains field.Type)))
            || (allBodies
                |> List.exists (fun body ->
                    erasedIds.Contains body.ResultType
                    || (body.FailureType |> Option.exists erasedIds.Contains)
                    || (body.Parameters
                        |> List.exists (fun parameter -> erasedIds.Contains parameter.Type && parameter.Mode <> Look))))
            || (program.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))
            || (program.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))

        let rec validErasedPackExpression allowPack (value: HirExpression) =
            let rec argument (value: HirExpression) =
                match value.Kind with
                | HirPass(_, Look, false, None, ({ Kind = HirErasedPack _ } as packed)) ->
                    validErasedPackExpression true packed
                | _ -> nested value

            and nested (value: HirExpression) =
                match value.Kind with
                | HirErasedPack _ -> false
                | HirCall(_, _, _, values)
                | HirBoxCreate(_, _, values)
                | HirInterfaceCall(_, _, _, _, _, values, _)
                | HirSumCase(_, _, values) -> values |> List.forall argument
                | HirTransfer(_, _, operand)
                | HirPass(_, _, _, _, operand)
                | HirUnary(_, operand)
                | HirField(operand, _)
                | HirIs(operand, _, _, _, _) -> nested operand
                | HirBinary(left, _, right) -> nested left && nested right
                | HirProduct(_, fields) -> fields |> List.forall (snd >> nested)
                | HirFixedArray values -> values |> List.forall nested
                | HirFixedArrayRepeat(value, _) -> nested value
                | HirMatch(subject, _, arms, _) ->
                    nested subject
                    && (arms
                        |> List.forall (fun arm -> arm.Condition |> Option.forall nested && nested arm.Value))
                | HirFail(_, operand, _, _)
                | HirAttempt(operand, _, _, _, _)
                | HirTryResult(operand, _, _, _, _, _, _, _) -> nested operand
                | HirCatch(operand, _, handler, _) -> nested operand && nested handler
                | HirBlockValue(statements, tail) ->
                    (statements |> List.collect HirExpression.statementRoots |> List.forall nested)
                    && nested tail
                | _ -> true

            match value.Kind with
            | HirErasedPack _ when allowPack -> true
            | _ -> nested value

        let invalidErasedPackOrigins =
            let rec verifyStatement current =
                let expression = validErasedPackExpression false
                let all = List.forall verifyStatement

                match current with
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirReturn(_, value, _)
                | HirUse(_, _, _, value, _) -> expression value
                | HirFieldAssignment(target, value, _) -> expression target && expression value
                | HirIf(condition, yes, no, _) -> expression condition && all yes && all no
                | HirWhile(condition, body, _) -> expression condition && all body
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> all body
                | _ -> true

            allBodies
            |> List.exists (fun body -> body.Statements |> List.forall verifyStatement |> not)

        let rec opaquePacks (expression: HirExpression) =
            let many values = values |> List.collect opaquePacks

            match expression.Kind with
            | HirOpaquePack(_, nested) -> expression.Type :: opaquePacks nested
            | HirErasedPack(_, _, nested) -> opaquePacks nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirAtomicOperation(_, _, values)
            | HirFloatOperation(_, values)
            | HirIntegerNamed(_, values)
            | HirSumCase(_, _, values) -> many values
            | HirTransfer(_, _, nested)
            | HirPass(_, _, _, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _) -> opaquePacks nested
            | HirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> opaquePacks value
            | HirMatch(subject, _, arms, _) ->
                opaquePacks subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map opaquePacks |> Option.defaultValue [])
                       @ opaquePacks arm.Value))
            | HirFail(_, value, _, _)
            | HirAttempt(value, _, _, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _) -> opaquePacks value
            | HirCatch(value, _, handler, _) -> opaquePacks value @ opaquePacks handler
            | HirBlockValue(statements, tail) -> (statements |> List.collect statementPacks) @ opaquePacks tail
            | _ -> []

        // A return inside a value block is checked as a return (blockReturns); its
        // pack is not an operand of the enclosing statement.
        and statementPacks statement =
            match statement with
            | HirReturn(_, { Kind = HirOpaquePack(_, nested) }, _) -> opaquePacks nested
            | _ ->
                HirExpression.statementParts statement
                |> List.collect (function
                    | HirPart.Expression value -> opaquePacks value
                    | HirPart.Statement nested -> statementPacks nested)

        // The returns nested in the value blocks of a statement's operands.
        let rec blockReturns statement =
            let rec inExpression (value: HirExpression) =
                match value.Kind with
                | HirBlockValue(statements, tail) -> (statements |> List.collect inStatement) @ inExpression tail
                | _ ->
                    HirExpression.parts value
                    |> List.collect (function
                        | HirPart.Expression nested -> inExpression nested
                        | HirPart.Statement _ -> [])

            and inStatement statement =
                match statement with
                | HirReturn _ -> statement :: blockReturns statement
                | _ ->
                    blockReturns statement
                    @ (HirExpression.statementParts statement
                       |> List.collect (function
                           | HirPart.Statement nested -> inStatement nested
                           | HirPart.Expression _ -> []))

            HirExpression.statementParts statement
            |> List.collect (function
                | HirPart.Expression value -> inExpression value
                | HirPart.Statement _ -> [])

        let rec validOpaqueStatement functionId statement =
            let empty value = opaquePacks value |> List.isEmpty

            let all statements =
                statements |> List.forall (validOpaqueStatement functionId)

            let owned =
                program.OpaqueInterfaces
                |> List.tryFind (fun opaque -> opaque.FunctionId = functionId)

            let ownValid =
                match statement with
                | HirReturn(_, ({ Kind = HirOpaquePack _ } as value), _) ->
                    opaquePacks value = [ value.Type ]
                    && (Map.tryFind value.Type opaqueByType
                        |> Option.exists (fun opaque -> opaque.FunctionId = functionId))
                | HirReturn(_, value, _) -> owned.IsNone && empty value
                | HirLocalDeclaration(_, _, value, _)
                | HirAssignment(_, value, _)
                | HirExpressionStatement(value, _)
                | HirUse(_, _, _, value, _) -> empty value
                | HirFieldAssignment(target, value, _) -> empty target && empty value
                | HirIf(condition, yes, no, _) -> empty condition && all yes && all no
                | HirWhile(condition, body, _) -> empty condition && all body
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> all body
                | _ -> true

            ownValid
            && (blockReturns statement |> List.forall (validOpaqueStatement functionId))

        let rec directOpaqueReturns statements =
            statements
            |> List.collect (fun statement ->
                directOpaqueReturns (blockReturns statement)
                @ (match statement with
                   | HirReturn(_, { Kind = HirOpaquePack _ }, _) -> [ () ]
                   | HirIf(_, yes, no, _) -> directOpaqueReturns yes @ directOpaqueReturns no
                   | HirWhile(_, body, _)
                   | HirLoop(body, _)
                   | HirBlock(body, _) -> directOpaqueReturns body
                   | _ -> []))

        let invalidOpaquePackOrigins =
            (allBodies
             |> List.exists (fun body -> body.Statements |> List.forall (validOpaqueStatement body.FunctionId) |> not))
            || (allBodies
                |> List.exists (fun body ->
                    match Map.tryFind body.ResultType opaqueByType with
                    | Some opaque -> opaque.FunctionId <> body.FunctionId
                    | None -> false))
            || (program.OpaqueInterfaces
                |> List.exists (fun opaque ->
                    Map.tryFind opaque.FunctionId ordinaryBodiesById
                    |> Option.exists (fun owner -> directOpaqueReturns owner.Statements |> List.isEmpty)))

        let opaqueIds = program.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

        let hiddenIds = Set.union opaqueIds erasedIds

        let semanticTypeChildren =
            semanticTypeChildrenWithFacts (applications, constructors, fixedArrays, typeDefinitions)

        let hiddenContainingTypes =
            SemanticTypeGraph.typesReaching userTypes semanticTypeChildren hiddenIds

        let containsHidden typeId = hiddenContainingTypes.Contains typeId

        let invalidHiddenInterfaceMetadata =
            (program.Interfaces
             |> List.exists (fun interface' ->
                 (interface'.Constraints
                  |> List.exists (fun constraint' ->
                      containsHidden constraint'.Subject
                      || (constraint'.Arguments |> List.exists containsHidden)))
                 || (interface'.AssociatedTypes |> List.exists (snd >> Option.exists containsHidden))
                 || (interface'.AssociatedConsts
                     |> List.exists (fun (_, typeId, value) ->
                         containsHidden typeId
                         || (value |> Option.exists (fun expression -> containsHidden expression.Type))))
                 || (interface'.Methods
                     |> List.exists (fun method' ->
                         (method'.ParameterTypes |> List.exists containsHidden)
                         || containsHidden method'.ResultType
                         || (method'.FailureType |> Option.exists containsHidden)))))
            || (program.Conformances
                |> List.exists (fun conformance ->
                    containsHidden conformance.TargetTypeId
                    || (conformance.InterfaceArguments |> List.exists containsHidden)
                    || (conformance.AssociatedTypes |> List.exists containsHidden)
                    || (conformance.AssociatedConsts
                        |> List.exists (fun expression -> containsHidden expression.Type))))

        let invalidOpaqueTypePositions =
            (programTypes
             |> List.exists (fun definition ->
                 (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                 |> List.exists (fun field -> opaqueIds.Contains field.Type)))
            || (allBodies
                |> List.exists (fun body ->
                    (body.Parameters
                     |> List.exists (fun parameter -> opaqueIds.Contains parameter.Type))
                    || (body.FailureType |> Option.exists opaqueIds.Contains)))
            || (program.TypeApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))
            || (program.FunctionApplications
                |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))

        let applicationTemplates =
            program.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        let functionApplicationsById =
            program.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        { AllBodies = allBodies
          UserTypes = userTypes
          TypeIdentityCount = typeIdentityCount
          DeclaredTypeNames = declaredTypeNames
          TypeDefinitions = typeDefinitions
          BoundaryApplicationTemplates = boundaryApplicationTemplates
          AllocatorConstrainedTypes = allocatorConstrainedTypes
          CopyBoundTypes = copyBoundTypes
          Fields = fields
          Cases = cases
          InvalidFixedArrays = invalidFixedArrays
          InterfaceIds = interfaceIds
          ConformanceIds = conformanceIds
          InterfacesById = interfacesById
          OpaqueByType = opaqueByType
          ErasedByType = erasedByType
          InterfaceMethods = interfaceMethods
          BodySignatures = bodySignatures
          BodyGenericParameters = bodyGenericParameters
          BodiesById = bodiesById
          InvalidOpaqueMetadata = invalidOpaqueMetadata
          InvalidErasedMetadata = invalidErasedMetadata
          InvalidErasedTypePositions = invalidErasedTypePositions
          InvalidErasedPackOrigins = invalidErasedPackOrigins
          InvalidOpaquePackOrigins = invalidOpaquePackOrigins
          InvalidHiddenInterfaceMetadata = invalidHiddenInterfaceMetadata
          InvalidOpaqueTypePositions = invalidOpaqueTypePositions
          ApplicationTemplates = applicationTemplates
          FunctionApplicationsById = functionApplicationsById }

    let checkTransfers
        (
            allBodies: HirBody list,
            builtins: BuiltinTypes,
            exactCleanupOwners: Set<TypeId>,
            opaqueAccessRows: Map<FunctionId, HirOpaqueAccess>,
            applications: Map<TypeId, HirTypeApplication>,
            functionApplications: Map<FunctionId, HirFunctionApplication>,
            fields: Map<FieldId, TypeId * TypeId>,
            fixedArrays: Map<TypeId, HirFixedArray>,
            typeDefinitions: Map<TypeId, HirTypeDefinition>,
            copyBounds: CopyBounds<TypeId>
        ) : HirTransferChecks =
        let invalidTransferPlacement =
            allBodies
            |> List.exists (fun body ->
                let cleanupOwner =
                    match body.IsCleanup, body.OwnerTypeId, body.Parameters with
                    | true, Some ownerType, [ parameter ] when parameter.Mode = Take && parameter.Type = ownerType ->
                        Some(ownerType, parameter.LocalId)
                    | _ -> None

                let takeParameterLocals =
                    body.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Mode = Take then
                            Some parameter.LocalId
                        else
                            None)
                    |> Set.ofList

                let opaqueRepresentationTakes =
                    authenticatedOpaqueRepresentationTakesWithFacts
                        typeDefinitions
                        applications
                        functionApplications
                        opaqueAccessRows
                        body.FunctionId

                let validTransferStatements =
                    validTransferStatementsWithFacts (
                        builtins,
                        exactCleanupOwners,
                        opaqueRepresentationTakes,
                        takeParameterLocals,
                        fields,
                        fixedArrays,
                        typeDefinitions,
                        copyBounds
                    )

                not (validTransferStatements cleanupOwner body.Statements))

        { InvalidTransferPlacement = invalidTransferPlacement }
