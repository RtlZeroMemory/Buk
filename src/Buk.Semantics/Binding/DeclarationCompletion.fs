// What this file is:
// DeclarationCompletion is the source declaration-demand driver.
// What it does:
// Resolves types, signatures, constants and applications through the earlier
// declaration owners, preserving their active/cache transitions and demand order.
// Why and how:
// One concrete state shares the existing owners and declaration context. The only
// reverse body edge is a typed ordinary-initializer callback passed to demands;
// preparation returns before that callback executes demanded constant bodies, and
// the bounded scheduler retries any dependency discovered by ordinary binding.
// Binding owns outer phases and growing application drains. This owner sequences
// member, conformance and cleanup demands through concrete family facts.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal DeclarationCompletion =
    open BindingModel
    open SignatureBinding

    exception private PendingConstantDependency of ConstantOwner * string
    type private ConstantKey = ConstantOwner * string

    // What the current type normalization demands applications for (RS2, RS6). A source
    // request records the innermost normalization site as a request syntax; a template
    // member's resolution and a materialization's substitution record the GR1 member site;
    // a materialization also links each new application to the one it materializes, and
    // instantiated generic bodies record neither (their types are not source requests).
    type ApplicationDemand =
        { Parent: TypeId option
          Member: (TypeId * int) option
          RecordsRequests: bool }

    // A source range at which types are normalized (RS2). Written type syntax names each
    // application it contains at its own syntax; an inferred site (a call, or a substituted
    // arm or instantiated body type) has no syntax for the applications its type contains.
    [<Struct>]
    type NormalizationSite = { Range: TextRange; Written: bool }

    // These are shared owner references and current facts, never copied tables or
    // a service registry. Context is the one declaration-side ID authority cursor;
    // even shape and ownership demands may advance it before returning a failure.
    type State =
        { CheckInferenceWork: unit -> unit
          // The frames of this package binding: a speculative bind's writes to every layered
          // store are undone when its frame is discarded (BinderNodes.headerFailures).
          Layers: LayerScope
          mutable Context: SemanticContext
          mutable ResolvingTypeDepth: int
          // The sites of the types being normalized, innermost first. A type normalization
          // failure is reported at the innermost one; with none it is package-level, never
          // a guessed position.
          NormalizationSites: Stack<NormalizationSite>
          // First real source demand for a completed application, retained until
          // final type admission; synthetic/imported origins never fabricate one.
          TypeApplicationOrigins: LayerMap<TypeId, TextRange>
          FunctionApplicationOrigins: LayerMap<FunctionId, TextRange>
          mutable ApplicationDemand: ApplicationDemand
          // GR1 over type applications (RS6): each application's demander, site and size.
          TypeGrowth: InstantiationGrowth.Ledger<TypeId, TypeApplicationSite>
          // The applications GR1 refused to materialize (SEM080 was reported).
          GrowingApplications: LayerSet<TypeId>
          // Actual call values distinguish closure resources from their callable
          // type. The retained body adapter sets and clears this same evidence.
          mutable DefaultNoopEvidence: BoundExpression list option
          // Set after the nominal phase's EL1 reconciliation: later owners (signatures,
          // bodies, applications) are not rewritten, so a later merge fails closed.
          mutable CallableIdentitiesSealed: bool
          Tree: SyntaxTree
          Builtins: BuiltinTypes
          RawFfiPackage: string
          Scope: ModuleScope.Scope
          ModuleAt: TextRange -> string
          // RawFfi authority of the member module containing a declaration.
          RawFfiAuthorizedAt: TextRange -> bool
          CanonicalStdAuthority: CanonicalStdAuthority option
          TrustedAuthority: TrustedAuthority option
          Names: DeclarationIndex.Names
          Imports: BindingImports
          Errors: ResizeArray<Diagnostic>
          Headers: ResizeArray<FunctionHeader>
          ConstantDeclarations: DeclarationIndex.ConstantSources
          // Module constant names per member module: the owner key of the constant each binds.
          ModuleConstants: ModuleScope.View<ConstantOwner>
          ConstantState: ConstantBinding.State
          mutable ConstantScheduling: bool
          ConstantPending: Stack<ConstantKey>
          ConstantQueued: HashSet<ConstantKey>
          ConstantWaiting: Dictionary<ConstantKey, ConstantKey>
          SourceApplications: DeclarationIndex.ApplicationIndex
          SourceTemplates: DeclarationIndex.TemplateIndex
          TypeCatalog: SemanticTypeCatalog.Catalog
          Normalization: TypeNormalization.State
          TypeSyntax: TypeSyntaxBinding.State
          DerivedTypeReferences: IReadOnlyDictionary<TypeSyntax, AuthenticatedTypeIdentity>
          DerivedRequirements:
              IReadOnlyDictionary<ConformanceSyntax, SemanticGenericParameter list * SemanticConstraint list>
          FunctionApplications: FunctionApplications.State
          ApplicationDefinitions: TypeDefinitions.ApplicationState
          ImportedDefinitionsById: Map<TypeId, SemanticTypeDefinition>
          TypeDefinitions: TypeDefinitions.State
          FunctionSignatures: FunctionSignatures.State
          ExternCompletions: FunctionSignatures.ExternState
          TypeContainment: TypeDefinitions.ContainmentState
          CollectionCleanupHeaders: LayerList<FunctionHeader>
          CollectionCleanupFunctions: LayerList<BoundFunction>
          OwnedConstantNames: HashSet<TypeId * string>
          AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
          FiniteScalarFunctions: LayerList<BoundFunction>
          SyntheticTypes: LayerList<SemanticTypeDefinition>
          InterfaceCompletions: InterfaceBinding.State
          // The `@link` native key of the member module containing a declaration.
          ModuleLinkAt: TextRange -> string option
          BoundaryContracts: DeclarationContracts.BoundaryState
          FunctionDeclarations: FunctionDeclaration list
          FunctionDeclarationsByName: ModuleScope.View<FunctionDeclaration>
          ImportedHeaders: FunctionHeader list
          ImportedTemplateHeaders: FunctionHeader list
          ImportedFunctionHeadersByName: ModuleScope.View<FunctionHeader>
          ConformanceDeclarations: ConformanceDeclarations.State
          CrossingState: CrossingState<TypeId> }

    // The body enters with its latest IDs and synchronizes again in finally.
    // A failed shape, inference or ownership demand can still allocate identities.
    let synchronizeContext (state: State) context =
        state.Context <- SemanticContext.merge state.Context context
        state.Context

    // Diagnostics spell types from facts this module has already interned: local and
    // imported headers name nominal types and templates, source applications name
    // their template arguments, and the catalog supplies structural shapes. No
    // declaration is demanded, so reporting a mismatch never advances completion.
    let typeDisplay (state: State) : TypeId -> string =
        let names =
            lazy
                (let names = Dictionary<TypeId, string>()

                 for header in state.Names.UniqueHeaders @ state.Names.ImportedTypeHeaders do
                     names.TryAdd(header.TypeId, header.Name) |> ignore

                 for KeyValue(typeId, definition) in state.ImportedDefinitionsById do
                     names.TryAdd(typeId, definition.Name) |> ignore

                 names)

        let applications = DeclarationIndex.applicationsById state.SourceApplications

        TypeDisplay.render
            { Builtins = state.Builtins
              Catalog = state.TypeCatalog
              SourceApplication =
                fun typeId ->
                    match applications.TryGetValue typeId with
                    | true, application -> Some(application.Template, application.Arguments)
                    | _ -> None
              NominalName =
                fun typeId ->
                    match names.Value.TryGetValue typeId with
                    | true, name -> Some name
                    | _ -> None }

    // Where a nominal type (or the template of an application) is declared, for telling
    // apart two identities with one spelling: another package, or a member module here.
    let typeOrigin (state: State) : TypeId -> string option =
        let applications = DeclarationIndex.applicationsById state.SourceApplications

        let local =
            lazy
                (state.Names.UniqueHeaders
                 |> List.map (fun header -> header.TypeId, header.Syntax.Range)
                 |> Map.ofList)

        fun typeId ->
            let owner =
                match applications.TryGetValue typeId with
                | true, { Template = DeclaredTemplate template } -> template
                | _ -> typeId

            match Map.tryFind owner state.Imports.DeclarationKeys.TypePackages with
            | Some package -> Some $"package '{package}'"
            | None ->
                local.Value
                |> Map.tryFind owner
                |> Option.map (fun range -> $"module {PackageModules.nameAt state.Tree range}")

    // Names resolve in the using module's view (ModuleScope); a use of a name its module neither
    // declares nor imports is recorded as a visibility problem at that use.
    let private admitModuleScope (state: State) name range =
        ModuleScope.check state.Scope name range

    let private beginConstantSchedule (state: State) key =
        state.ConstantScheduling <- true
        state.ConstantPending.Clear()
        state.ConstantQueued.Clear()
        state.ConstantWaiting.Clear()
        state.ConstantPending.Push key
        state.ConstantQueued.Add key |> ignore

    let private endConstantSchedule (state: State) =
        state.ConstantScheduling <- false
        state.ConstantPending.Clear()
        state.ConstantQueued.Clear()
        state.ConstantWaiting.Clear()

    let private tryTakeConstantPending (state: State) =
        if state.ConstantPending.Count = 0 then
            None
        else
            let key = state.ConstantPending.Pop()
            state.ConstantQueued.Remove key |> ignore
            state.ConstantWaiting.Remove key |> ignore
            Some key

    let private requestConstantDependency (state: State) current dependency =
        let seen = HashSet<ConstantKey>()
        let mutable cursor = dependency
        let mutable cycle = false
        let mutable searching = true

        while searching && not cycle do
            if not (seen.Add cursor) then
                searching <- false
            elif cursor = current then
                cycle <- true
            else
                match state.ConstantWaiting.TryGetValue cursor with
                | true, next -> cursor <- next
                | _ -> searching <- false

        if cycle then
            true
        else
            state.ConstantWaiting[current] <- dependency
            false

    let private queueConstantRetry (state: State) current dependency =
        if state.ConstantQueued.Add current then
            state.ConstantPending.Push current

        if state.ConstantQueued.Add dependency then
            state.ConstantPending.Push dependency

    let private trustedPrimitive (state: State) key =
        state.TrustedAuthority
        |> Option.bind (Ffi.trustedPrimitive state.RawFfiPackage key)

    // A directly held write token passed by Look lends exclusive referent authority, so
    // a boundary relation may name it as an exclusive source.
    let private isWriteToken (state: State) typeId =
        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
        | true, { Template = BuiltinTemplate(BuiltinMutView | BuiltinMutableSpan) } -> true
        | _ -> false

    // A type that is, or may become, a write token: a directly held one, or a type whose
    // write authority only substitution decides (a type parameter, or an application of
    // a constructor parameter or an associated type). A Look parameter of such a type may
    // carry a Change (AccessSummary.admits, OD2b).
    let private mayLendWrite (state: State) typeId =
        isWriteToken state typeId
        || (SemanticTypeCatalog.tryParameter state.TypeCatalog typeId).IsSome
        || (match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true, { Template = ParameterTemplate _ | AssociatedTemplate _ } -> true
            | _ -> false)

    let private bindHeader
        (tree: SyntaxTree)
        (i32Type: TypeId)
        (trustedPrimitive: TrustedPrimitive option)
        (ownerTypeId: TypeId option)
        (conformanceId: ConformanceId option)
        (genericParameters: SemanticGenericParameter list)
        (constraints: SemanticConstraint list)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveResultType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (validateBoundaryPath: TypeId -> string list -> bool)
        (isWriteToken: TypeId -> bool)
        (mayLendWrite: TypeId -> bool)
        (isCopyScalar: TypeId -> bool)
        (allocate: unit -> FunctionId * BodyId)
        (syntax: FunctionSyntax)
        =
        match FunctionSignatures.headerName tree syntax with
        | Error problem -> Error problem
        | Ok _ when (FunctionSignatures.inferredFailureProblem tree conformanceId syntax).IsSome ->
            Error((FunctionSignatures.inferredFailureProblem tree conformanceId syntax).Value)
        | Ok name ->
            let parameterTypes =
                syntax.Parameters
                |> List.map (fun parameter -> resolveType (Some parameter.Type))

            let resultType = resolveResultType syntax.ReturnType
            let failureType = syntax.FailureType |> Option.map (Some >> resolveType)

            FunctionSignatures.prepareHeaderTypes
                tree
                i32Type
                trustedPrimitive
                ownerTypeId
                conformanceId
                genericParameters
                constraints
                syntax
                name
                parameterTypes
                resultType
                failureType
            |> Result.bind (fun types ->
                let functionId, bodyId = allocate ()
                FunctionSignatures.prepareHeaderEffects types functionId bodyId)
            |> Result.bind (fun header ->
                let receiverTypes, explicitTypes, resultType =
                    FunctionSignatures.headerBoundaryTypes header

                let validatePath root path =
                    let typeId =
                        match root with
                        | ReceiverRoot -> receiverTypes |> List.tryHead
                        | EnvironmentRoot -> None
                        | ParameterRoot index -> explicitTypes |> List.tryItem index
                        | ResultRoot -> Some resultType

                    typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                let rootType root =
                    match root with
                    | ReceiverRoot -> receiverTypes |> List.tryHead
                    | ParameterRoot index -> explicitTypes |> List.tryItem index
                    | EnvironmentRoot
                    | ResultRoot -> None

                let writeToken root =
                    rootType root |> Option.exists isWriteToken

                let lendsWrite root =
                    rootType root |> Option.exists mayLendWrite

                let sourceLends = SignatureBinding.sourceLends isCopyScalar explicitTypes

                let relations =
                    bindFunctionRelations
                        syntax.Receiver
                        None
                        syntax.Parameters
                        validatePath
                        (syntax.FailureType.IsSome || syntax.InferredFailure.IsSome)
                        writeToken
                        lendsWrite
                        sourceLends
                        (fun _ -> None)
                        syntax.Effects

                FunctionSignatures.finishHeader header relations)


    let requestForeignFunctionType (state: State) convention parameters result =
        let typeId, next =
            SemanticTypeCatalog.requestForeignFunction state.TypeCatalog state.Context convention parameters result

        state.Context <- next
        typeId

    let requestCallableType (state: State) (contract: CallableContract) =
        let contract =
            { contract with
                FailureType =
                    FailureBinding.inhabitedFailure
                        (Map.tryFind NeverType state.Names.AuthenticatedTypes)
                        contract.FailureType }

        let typeId, next =
            SemanticTypeCatalog.requestCallable state.TypeCatalog state.Context contract

        state.Context <- next
        typeId

    let requestTupleType (state: State) elements =
        let typeId, next =
            SemanticTypeCatalog.requestTuple state.TypeCatalog state.Context elements

        state.Context <- next
        typeId

    let requestFailureSet (state: State) members =
        let typeId, next =
            SemanticTypeCatalog.requestFailureSet
                state.TypeCatalog
                state.Context
                (Map.tryFind NeverType state.Names.AuthenticatedTypes)
                members

        state.Context <- next
        typeId

    let requestFixedArray (state: State) elementType length =
        let typeId, next =
            SemanticTypeCatalog.requestFixedArray state.TypeCatalog state.Context elementType length

        state.Context <- next
        typeId

    let applicationTemplateId (state: State) =
        SemanticTypeCatalog.templateId state.Builtins


    let requestConstructor (state: State) templateTypeId arguments =
        let typeId, next =
            SemanticTypeCatalog.requestConstructor state.TypeCatalog state.Context templateTypeId arguments

        state.Context <- next
        typeId


    let tryDeclaredTemplate (state: State) typeId =
        DeclarationIndex.tryTemplate state.SourceTemplates typeId


    /// Runs `resolve` under `demand` (RS2, RS6) and restores the enclosing demand.
    let withApplicationDemand (state: State) (demand: ApplicationDemand) resolve =
        let enclosing = state.ApplicationDemand
        state.ApplicationDemand <- demand

        try
            resolve ()
        finally
            state.ApplicationDemand <- enclosing

    let private atNormalizationSite (state: State) written (range: TextRange option) resolve =
        match range with
        | None -> resolve ()
        | Some range ->
            state.NormalizationSites.Push { Range = range; Written = written }

            try
                resolve ()
            finally
                state.NormalizationSites.Pop() |> ignore

    /// Runs `resolve` with the type syntax at `range` as the innermost normalization site.
    let private atWrittenSite state range resolve =
        atNormalizationSite state true range resolve

    /// Runs `resolve` with `range`, whose types are inferred, as the innermost normalization site.
    let private atInferredSite state range resolve =
        atNormalizationSite state false range resolve

    let withTypeDiagnostics (state: State) resolve =
        let firstProblem = state.Errors.Count
        let result = resolve ()

        if state.Errors.Count = firstProblem then
            result
        else
            let problem = state.Errors[firstProblem]
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
            Error problem



    let bindConstantExpressionWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        preparedKey
        (constantScope, parameters, names, name, declaredType, valueSyntax, range)
        =
        let header, next =
            ConstantBinding.preparedInitializer state.ConstantState preparedKey state.Context (fun () ->
                ConstantBinding.prepareInitializer state.Builtins state.Context parameters name declaredType range)

        // An initializer prepared in a body is owned by it; a prepared hit allocates nothing.
        if next <> state.Context then
            state.Layers.Created(
                OwnedKey "initializer",
                [ IdentityClaim.ofFunction header.FunctionId
                  IdentityClaim.ofBody header.BodyId ]
            )

        state.Context <- next

        let bound =
            bindInitializer
                { Header =
                    { header with
                        Constraints = constraints }
                  Value = valueSyntax
                  Expected = declaredType
                  TypeNames = names
                  Constants = constantScope }

        let admitted, next =
            ConstantBinding.admitInitializer state.Tree range state.Context bound

        state.Context <- next

        admitted

    let bindConstantExpression state bindInitializer request =
        bindConstantExpressionWithConstraints state bindInitializer [] None request

    let bindConstantInitializerWithKey state bindInitializer preparedKey ((_, _, _, _, _, _, range) as request) =
        bindConstantExpressionWithConstraints state bindInitializer [] preparedKey request
        |> Result.bind (ConstantBinding.evaluateInitializer state.ConstantState state.Builtins state.Tree range)

    let bindConstantInitializer state bindInitializer request =
        bindConstantInitializerWithKey state bindInitializer None request


    // Generic associated initializers retain typed scalar recipes. The shared
    // evaluator still folds concrete operations before override selection.
    let bindConstantRecipeWithConstraints
        state
        bindInitializer
        constraints
        preparedKey
        ((_, parameters, _, _, _, _, range) as request)
        =
        bindConstantExpressionWithConstraints state bindInitializer constraints preparedKey request
        |> Result.bind (fun value ->
            ConstantBinding.normalizeRecipe state.ConstantState state.Builtins state.Tree Map.empty value)
        |> Result.bind (fun term ->
            let allowed = parameters |> List.map _.TypeId |> Set.ofList
            let pending = Stack<ScalarConstantTerm>()
            let mutable invalid = false
            pending.Push term

            while pending.Count > 0 do
                match pending.Pop().Expression with
                | ScalarValue _ -> ()
                | ScalarParameter parameter ->
                    if not (allowed.Contains parameter) then
                        invalid <- true
                | ScalarAssociatedConstant _ -> ()
                | ScalarUnary(_, nested) -> pending.Push nested
                | ScalarBinary(left, _, right) ->
                    pending.Push right
                    pending.Push left

            if invalid then
                Error(
                    diagnostic
                        "SEM322"
                        state.Tree
                        range
                        "associated constant recipe references an undeclared parameter"
                )
            else
                let value = Meta.expressionOfConstantTerm range term

                ConstantBinding.requestArgument
                    state.ConstantState
                    state.TypeCatalog
                    state.Context
                    state.Builtins
                    state.Tree
                    value
                |> Result.map (fun (_, context) ->
                    state.Context <- context
                    term))
        |> Result.map (Meta.expressionOfConstantTerm range)

    let bindConstantRecipe state bindInitializer request =
        bindConstantRecipeWithConstraints state bindInitializer [] None request

    let bindConstantRecipeWithKey state bindInitializer preparedKey request =
        bindConstantRecipeWithConstraints state bindInitializer [] preparedKey request

    // The component identities of a type for the instantiation-size measure (GR1):
    // application arguments, tuple elements, fixed-array elements and callable members.
    let private growthChildren (state: State) typeId =
        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
        | true, application -> application.Arguments
        | _ -> SemanticTypeCatalog.growthComponents state.TypeCatalog typeId

    let private applicationGrowthSize (state: State) (arguments: TypeId list) =
        InstantiationGrowth.size (growthChildren state) (SemanticTypeCatalog.growthWeight state.TypeCatalog) arguments

    // The innermost normalization site is a request syntax of `application` when the
    // current demand is a source request (RS2); repeated requests at one syntax count once.
    let private recordRequest (state: State) (application: TypeApplicationDraft) =
        if state.ApplicationDemand.RecordsRequests && state.NormalizationSites.Count > 0 then
            let origin = state.NormalizationSites.Peek().Range

            if
                not (SyntheticOrigin.isSynthetic origin)
                && not (List.contains origin application.Requests)
            then
                let previous = application.Requests
                application.Requests <- previous @ [ origin ]
                DeclarationIndex.recordedRequest state.SourceApplications application.TypeId origin

                if state.Layers.Journaling then
                    state.Layers.Record(fun () -> application.Requests <- previous)

    // The demand chain and source requests of `typeId`'s application, if it is one.
    let private recordDemand (state: State) (application: TypeApplicationDraft) =
        let demand = state.ApplicationDemand

        let site =
            match demand.Member with
            | Some(declaration, member') ->
                TemplateMemberSite(
                    declaration,
                    member',
                    SemanticTypeCatalog.templateId state.Builtins application.Template
                )
            | None -> SourceTypeRequest

        InstantiationGrowth.record
            state.TypeGrowth
            application.TypeId
            demand.Parent
            site
            (applicationGrowthSize state application.Arguments)
            application.Arguments

    let finishNormalization (state: State) (outcome: TypeNormalization.Outcome<'Value>) =
        // Shape and proof requests can allocate before reporting a failure.
        // Adopt the context first, then retain every discovered application.
        state.Context <- outcome.Context

        let applications = DeclarationIndex.applications state.SourceApplications
        let firstApplication = applications.Count
        DeclarationIndex.adoptApplications state.SourceApplications state.TypeCatalog state.Normalization state.Builtins

        // Recording a newly adopted application's demand is a consequence of its creation.
        for index in firstApplication .. applications.Count - 1 do
            let application = applications[index]

            state.Layers.Within(
                IdentityClaim.ofType application.TypeId,
                fun () ->
                    recordDemand state application
                    recordRequest state application
            )

        if state.NormalizationSites.Count > 0 then
            let origin = state.NormalizationSites.Peek().Range

            if not (SyntheticOrigin.isSynthetic origin) then
                for index in firstApplication .. applications.Count - 1 do
                    state.TypeApplicationOrigins.Offer(applications[index].TypeId, origin)

        // One failure reached through several applications (an expanding template is
        // found from each of its uses) is reported once at its origin.
        for failure in outcome.Failures do
            let problem =
                TypeSyntaxBinding.normalizationProblem
                    state.Tree
                    state.Normalization
                    (InterfaceBinding.definitions state.InterfaceCompletions)
                    (if state.NormalizationSites.Count = 0 then
                         None
                     else
                         Some(state.NormalizationSites.Peek().Range))
                    failure

            if not (state.Errors.Contains problem) then
                state.Errors.Add problem

        outcome.Value

    // The applications a source request of a type requests (RS2). Written type syntax
    // requests only the application it names, the type itself when it is one: each nested
    // application was requested at its own syntax, so one written type is one request of
    // each application in it. An inferred type, such as the call result `(Tree[Handle], i32)`
    // of a generic function, may contain applications adopted earlier without a request,
    // so its site requests every application the type contains: the type itself and those
    // reached through its components (application arguments, tuple and fixed-array
    // elements, callable contracts). A seen set bounds the walk on recursive arguments.
    let private recordTypeRequests (state: State) typeId =
        if state.ApplicationDemand.RecordsRequests && state.NormalizationSites.Count > 0 then
            let drafts = DeclarationIndex.applicationsById state.SourceApplications

            if state.NormalizationSites.Peek().Written then
                match drafts.TryGetValue typeId with
                | true, application -> recordRequest state application
                | _ -> ()
            else
                let seen = HashSet<TypeId>()
                let pending = Stack<TypeId>([ typeId ])

                while pending.Count > 0 do
                    let current = pending.Pop()

                    if seen.Add current then
                        match drafts.TryGetValue current with
                        | true, application -> recordRequest state application
                        | _ -> ()

                        for child in growthChildren state current do
                            pending.Push child

    let finishTypeNormalization state outcome =
        let typeId: TypeId = finishNormalization state outcome
        recordTypeRequests state typeId

        if state.NormalizationSites.Count > 0 then
            let origin = state.NormalizationSites.Peek().Range

            if not (SyntheticOrigin.isSynthetic origin) then
                state.TypeApplicationOrigins.Offer(typeId, origin)

        typeId

    // Rebase interface recipes through the shared type/constant substitution owner.
    // This includes associated-selection subjects and nested argument identities.
    let private substituteConstantRecipe (state: State) substitution (value: BoundExpression) =
        ConstantBinding.normalizeRecipe state.ConstantState state.Builtins state.Tree Map.empty value
        |> Result.bind (fun term ->
            ConstantBinding.normalizeAppliedRecipe
                state.ConstantState
                state.Normalization
                state.Context
                substitution
                term
            |> finishNormalization state)
        |> Result.bind (fun term ->
            let value = Meta.expressionOfConstantTerm value.Origin term

            ConstantBinding.requestArgument
                state.ConstantState
                state.TypeCatalog
                state.Context
                state.Builtins
                state.Tree
                value
            |> Result.map (fun (_, context) ->
                state.Context <- context
                value))

    let rec resolveGenericArgumentWithConstraints
        (state: State)
        bindInitializer
        constraints
        constantScope
        substitution
        (parameter: SemanticGenericParameter)
        (tokens: Token list)
        =
        match parameter.Kind with
        | ConstKind expected ->
            let parsed, expression = Parser.parseExpressionTokens state.Tree.FileId tokens

            match syntaxDiagnostics parsed with
            | problem :: _ -> Error problem
            | [] ->
                let parameters =
                    SemanticTypeCatalog.parameters state.TypeCatalog
                    |> Seq.filter (fun candidate ->
                        substitution |> Map.exists (fun _ typeId -> typeId = candidate.TypeId))
                    |> Seq.toList

                bindConstantExpressionWithConstraints
                    state
                    bindInitializer
                    constraints
                    None
                    (constantScope,
                     parameters,
                     substitution,
                     None,
                     Some expected,
                     expression,
                     expressionRange expression)
                |> Result.bind (fun value ->
                    if value.Type <> expected then
                        Error(
                            diagnostic
                                "SEM327"
                                state.Tree
                                value.Origin
                                "constant argument differs from its declared type"
                        )
                    else
                        ConstantBinding.requestArgument
                            state.ConstantState
                            state.TypeCatalog
                            state.Context
                            state.Builtins
                            state.Tree
                            value
                        |> Result.map (fun (typeId, context) ->
                            state.Context <- context
                            typeId))
        | _ -> resolveTokensWithConstraints state bindInitializer constraints constantScope substitution tokens

    // Evidence is explicit at source use sites. Independent declarations retain
    // these empty-context entry points, even when demanded from a constrained body.
    and resolveGenericArgument state bindInitializer constantScope substitution parameter tokens =
        resolveGenericArgumentWithConstraints state bindInitializer [] constantScope substitution parameter tokens

    and resolveTokens state bindInitializer constantScope substitution tokens =
        resolveTokensWithConstraints state bindInitializer [] constantScope substitution tokens

    and resolveTokensUnchecked state bindInitializer constantScope substitution tokens =
        resolveTokensUncheckedWithConstraints state bindInitializer [] constantScope substitution tokens

    and resolveName state bindInitializer constantScope substitution name arguments =
        resolveNameWithConstraints state bindInitializer [] constantScope substitution name arguments

    and applyAlias state bindInitializer constantScope substitution name arguments alias =
        applyAliasWithConstraints state bindInitializer [] constantScope substitution name arguments alias

    and resolveNonAliasName state bindInitializer constantScope substitution name arguments =
        resolveNonAliasNameWithConstraints state bindInitializer [] constantScope substitution name arguments

    and resolveType state bindInitializer constantScope substitution syntax =
        resolveTypeWithConstraints state bindInitializer [] constantScope substitution syntax

    and resolveTypeExpression state bindInitializer constantScope substitution expression =
        resolveTypeExpressionWithConstraints state bindInitializer [] constantScope substitution expression

    and resolveInterfaceType state bindInitializer constantScope substitution syntax =
        resolveInterfaceTypeWithConstraints state bindInitializer [] constantScope substitution syntax

    and resolveConstantExtent state bindInitializer constantScope substitution code expression =
        resolveConstantExtentWithConstraints state bindInitializer [] constantScope substitution code expression

    and resolvePartialArguments state bindInitializer constantScope substitution name header arguments =
        resolvePartialArgumentsWithConstraints state bindInitializer [] constantScope substitution name header arguments

    and resolvePartialFunctionExpression state bindInitializer constantScope substitution expression =
        resolvePartialFunctionExpressionWithConstraints state bindInitializer [] constantScope substitution expression

    and resolveTokensWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (tokens: Token list)
        =
        if state.ResolvingTypeDepth >= 256 then
            Error(
                diagnosticAt
                    "SEM078"
                    state.Tree
                    (tokens |> List.tryHead |> Option.map _.Range)
                    "type nesting exceeds the bounded semantic depth"
            )
        else
            state.ResolvingTypeDepth <- state.ResolvingTypeDepth + 1

            try
                (withTypeDiagnostics state) (fun () ->
                    (resolveTokensUncheckedWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        tokens)
            finally
                state.ResolvingTypeDepth <- state.ResolvingTypeDepth - 1

    and resolveTokensUncheckedWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (tokens: Token list)
        =
        match TypeSyntaxBinding.classifyTokens state.Tree tokens with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.CallableTokens tokens)
        | Ok(TypeSyntaxBinding.FailureSetTokens tokens) ->
            let parsed, syntax = Parser.parseTypeTokens state.Tree.FileId tokens

            match syntaxDiagnostics parsed with
            | problem :: _ -> Error problem
            | [] ->
                (resolveTypeWithConstraints state bindInitializer constraints) constantScope substitution (Some syntax)
        | Ok(TypeSyntaxBinding.NamedTokens(name, arguments)) ->
            (resolveNameWithConstraints state bindInitializer constraints) constantScope substitution name arguments
        | Ok(TypeSyntaxBinding.FixedArrayTokens(element, extent)) ->
            let parsed, expression = Parser.parseExpressionTokens state.Tree.FileId extent

            match syntaxDiagnostics parsed, expression with
            | problem :: _, _ -> Error problem
            | [], expression ->
                (resolveConstantExtentWithConstraints state bindInitializer constraints)
                    constantScope
                    substitution
                    "SEM207"
                    expression
                |> Result.bind (fun length ->
                    (resolveTokensWithConstraints state bindInitializer constraints) constantScope substitution element
                    |> Result.map (fun element -> (requestFixedArray state) element length))

    and resolveNameWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (name: Token)
        (arguments: Token list list)
        =
        if not (Map.containsKey name.Text substitution) then
            admitModuleScope state name.Text name.Range

        (atWrittenSite state (Some name.Range)) (fun () ->
            if Map.containsKey name.Text substitution then
                (resolveNonAliasNameWithConstraints state bindInitializer constraints)
                    constantScope
                    substitution
                    name
                    arguments
            else
                match
                    Map.tryFind name.Text (DeclarationIndex.aliasesAt state.Names name.Range),
                    Map.tryFind name.Text (DeclarationIndex.importedAliasesAt state.Names name.Range)
                with
                | Some alias, _ ->
                    (resolveLocalAlias state bindInitializer) alias
                    |> Result.bind (fun alias ->
                        (applyAliasWithConstraints state bindInitializer constraints)
                            constantScope
                            substitution
                            name
                            arguments
                            alias)
                | None, Some alias ->
                    (applyAliasWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        name
                        arguments
                        alias
                | None, None ->
                    (resolveNonAliasNameWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        name
                        arguments)

    and resolveLocalAlias
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (alias: TypeAliasHeader)
        =
        match TypeSyntaxBinding.beginAlias state.TypeSyntax state.Tree alias with
        | Some result -> result
        | None ->
            let substitution = TypeSyntaxBinding.localAliasScope alias

            let result =
                (resolveType state bindInitializer) Map.empty substitution (Some alias.Syntax.Value)

            TypeSyntaxBinding.finishAlias state.TypeSyntax alias result

    and applyAliasWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (name: Token)
        (arguments: Token list list)
        (alias: SemanticTypeAlias)
        =
        match TypeSyntaxBinding.prepareAliasApplication state.Tree name arguments alias with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.ExistingAliasTarget typeId) -> Ok typeId
        | Ok(TypeSyntaxBinding.AliasArgumentDemands assigned) ->
            assigned
            |> List.map (fun (parameter, tokens) ->
                if TypeSyntaxBinding.isAliasHole tokens then
                    Ok None
                else
                    (resolveGenericArgumentWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        parameter
                        tokens
                    |> Result.bind (
                        TypeSyntaxBinding.finishGenericArgument state.Tree state.TypeCatalog name parameter
                    ))
            |> TypeSyntaxBinding.collectResults
            |> Result.bind ((instantiateAlias state) name alias)

    and instantiateAlias (state: State) (name: Token) (alias: SemanticTypeAlias) (slots: TypeId option list) =
        let prepared =
            TypeSyntaxBinding.prepareAliasSubstitution state.Tree name alias slots

        let rec substitute visiting typeId =
            let visiting, step =
                TypeSyntaxBinding.aliasStep
                    prepared
                    state.TypeCatalog
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                    visiting
                    typeId

            match step with
            | TypeSyntaxBinding.AliasValue value -> Ok value
            | TypeSyntaxBinding.AliasTuple elements ->
                elements
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.aliasTupleElements prepared)
                |> Result.map ((requestTupleType state) >> Some)
            | TypeSyntaxBinding.AliasFailureSet members ->
                members
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.aliasTupleElements prepared)
                |> Result.map (fun members ->
                    let identity, next =
                        SemanticTypeCatalog.requestFailureSet
                            state.TypeCatalog
                            state.Context
                            (Map.tryFind NeverType state.Names.AuthenticatedTypes)
                            members

                    state.Context <- next
                    Some identity)
            | TypeSyntaxBinding.AliasCallable contract ->
                TypeSyntaxBinding.aliasCallableMembers contract
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.aliasCallableContract prepared contract)
                |> Result.map ((requestCallableType state) >> Some)
            | TypeSyntaxBinding.AliasConstructor(template, arguments) ->
                arguments
                |> List.map (function
                    | None -> Ok None
                    | Some argument -> substitute visiting argument)
                |> TypeSyntaxBinding.collectResults
                |> Result.map ((requestConstructor state) template >> Some)
            | TypeSyntaxBinding.AliasApplication(template, arguments) ->
                arguments
                |> List.map (substitute visiting)
                |> TypeSyntaxBinding.collectResults
                |> Result.map (fun arguments ->
                    if arguments |> List.exists Option.isNone then
                        (requestConstructor state) ((applicationTemplateId state) template) arguments
                    else
                        (requestApplicationCore state) template (arguments |> List.choose id)
                    |> Some)
            | TypeSyntaxBinding.AliasFixedArray(element, length) ->
                substitute visiting element
                |> Result.bind (TypeSyntaxBinding.aliasArrayElement prepared)
                |> Result.map (fun element -> Some((requestFixedArray state) element length))

        substitute Set.empty alias.TargetTypeId
        |> Result.bind (TypeSyntaxBinding.finishAliasSubstitution prepared)

    and resolveNonAliasNameWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (name: Token)
        arguments
        =
        match
            TypeSyntaxBinding.classifyName
                state.Tree
                state.Builtins
                state.TypeCatalog
                substitution
                (DeclarationIndex.headersAt state.Names name.Range)
                (DeclarationIndex.importedTypesAt state.Names name.Range)
                name
                arguments
        with
        | Error problem -> Error problem
        | Ok(TypeSyntaxBinding.ResolvedName typeId) ->
            match
                SemanticTypeCatalog.tryParameter state.TypeCatalog typeId,
                SemanticTypeCatalog.tryConstantArgument state.TypeCatalog typeId
            with
            | Some { Kind = ConstKind _ }, _
            | _, Some _ -> Error(diagnostic "SEM078" state.Tree name.Range "a constant argument is not a runtime type")
            | _ -> Ok typeId
        | Ok(TypeSyntaxBinding.ConstructorName template) -> Ok((requestConstructor state) template [ None ])
        | Ok(TypeSyntaxBinding.ApplicationName template) ->
            arguments
            |> List.map ((resolveTokensWithConstraints state bindInitializer constraints) constantScope substitution)
            |> TypeSyntaxBinding.collectResults
            |> Result.map ((requestApplicationCore state) template)
        | Ok TypeSyntaxBinding.BoxName ->
            arguments
            |> List.map ((resolveTokensWithConstraints state bindInitializer constraints) constantScope substitution)
            |> TypeSyntaxBinding.collectResults
            |> Result.map (requestBoxApplication state)
        | Ok TypeSyntaxBinding.SmallListName ->
            let parsed, expression = Parser.parseExpressionTokens state.Tree.FileId arguments[1]

            match syntaxDiagnostics parsed with
            | problem :: _ -> Error problem
            | [] ->
                (resolveConstantExtentWithConstraints state bindInitializer constraints)
                    constantScope
                    substitution
                    "SEM225"
                    expression
                |> Result.bind (fun value ->
                    (resolveTokensWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        arguments[0]
                    |> Result.map (fun element ->
                        let storage = (requestFixedArray state) element value

                        (requestApplicationCore state) (BuiltinTemplate BuiltinSmallList) [ element; storage ]))
        | Ok(TypeSyntaxBinding.DeclaredName header) ->
            let prepared =
                TypeSyntaxBinding.prepareDeclaredArguments state.Tree name header arguments

            let slots =
                prepared.Assigned
                |> List.map (fun (parameter, tokens) ->
                    TypeSyntaxBinding.declaredArgumentTokens state.Tree name tokens
                    |> Result.bind (function
                        | None -> Ok None
                        | Some tokens ->
                            (resolveGenericArgumentWithConstraints state bindInitializer constraints)
                                constantScope
                                substitution
                                parameter
                                tokens
                            |> Result.bind (
                                TypeSyntaxBinding.finishGenericArgument state.Tree state.TypeCatalog name parameter
                            )))

            TypeSyntaxBinding.finishDeclaredArguments prepared slots
            |> Result.map (fun slots ->
                if slots |> List.exists Option.isNone then
                    (requestConstructor state) header.TypeId slots
                else
                    slots |> List.choose id |> (requestApplication state) header)

    and requestBoxApplication (state: State) arguments =
        (requestApplicationCore state) (BuiltinTemplate BuiltinBox) arguments

    and requestApplication (state: State) header arguments =
        (requestApplicationCore state) (DeclaredTemplate header.TypeId) arguments

    and requestApplicationCore (state: State) template arguments =
        TypeNormalization.requestApplication state.Normalization state.Context template arguments
        |> (finishTypeNormalization state)

    and resolveTypeWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        (substitution: Map<string, TypeId>)
        (syntax: TypeSyntax option)
        =
        (withTypeDiagnostics state) (fun () ->
            (atWrittenSite state (syntax |> Option.map _.Range)) (fun () ->
                match syntax with
                | Some syntax when state.DerivedTypeReferences.ContainsKey syntax ->
                    let identity = state.DerivedTypeReferences[syntax]

                    match Map.tryFind identity state.Names.AuthenticatedTypes with
                    | Some typeId -> Ok typeId
                    | None ->
                        Error(
                            diagnostic
                                "SEM040"
                                state.Tree
                                syntax.Range
                                $"derive requires canonical '{syntax.Name.Value.Text}'"
                        )
                | _ -> (resolveTypeCore state bindInitializer constraints) constantScope substitution syntax))

    and resolveTypeCore
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        (substitution: Map<string, TypeId>)
        (syntax: TypeSyntax option)
        =
        TypeSyntaxBinding.prepareTypeRequest state.Tree syntax
        |> Result.bind (function
            | TypeSyntaxBinding.UnitRequest -> Ok state.Builtins.Unit
            | TypeSyntaxBinding.FailureSetRequest(_, members) ->
                members
                |> List.map (fun member' ->
                    (resolveTypeWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        (Some member'))
                |> TypeSyntaxBinding.collectResults
                |> Result.map (fun members ->
                    let typeId, context =
                        SemanticTypeCatalog.requestFailureSet
                            state.TypeCatalog
                            state.Context
                            (Map.tryFind NeverType state.Names.AuthenticatedTypes)
                            members

                    state.Context <- context
                    typeId)
            | TypeSyntaxBinding.FixedArrayRequest(element, length) ->
                (resolveConstantExtentWithConstraints state bindInitializer constraints)
                    constantScope
                    substitution
                    "SEM207"
                    length
                |> Result.bind (fun value ->
                    (resolveTypeWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        (Some element)
                    |> Result.map (fun elementType -> (requestFixedArray state) elementType value))
            | TypeSyntaxBinding.TupleRequest(syntax, elements) ->
                elements
                |> List.map (
                    Some
                    >> (resolveTypeWithConstraints state bindInitializer constraints) constantScope substitution
                )
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (TypeSyntaxBinding.prepareTupleElements state.Tree state.Builtins.Allocator syntax)
                |> Result.map (requestTupleType state)
            | TypeSyntaxBinding.ForeignRequest(syntax, convention, parameters, result) ->
                let convention =
                    TypeSyntaxBinding.prepareForeignConvention state.Tree syntax convention

                let parameterTypes =
                    parameters
                    |> List.map (
                        Some
                        >> (resolveTypeWithConstraints state bindInitializer constraints) constantScope substitution
                    )

                let resultType =
                    (resolveTypeWithConstraints state bindInitializer constraints) constantScope substitution result

                TypeSyntaxBinding.finishForeignType convention parameterTypes resultType
                |> Result.map (fun (convention, parameters, result) ->
                    (requestForeignFunctionType state) convention parameters result)
            | TypeSyntaxBinding.CallableRequest(syntax, callable) ->
                let declaredEffects = bindDeclaredEffects callable.Effects

                let parameterTypes =
                    callable.Parameters
                    |> List.map (fun parameter ->
                        (resolveTypeWithConstraints state bindInitializer constraints)
                            constantScope
                            substitution
                            (Some parameter.Type))

                let resultType =
                    (resolveTypeWithConstraints state bindInitializer constraints)
                        constantScope
                        substitution
                        callable.Result

                let failureType =
                    match callable.Failure with
                    | Some failure ->
                        (resolveTypeWithConstraints state bindInitializer constraints)
                            constantScope
                            substitution
                            (Some failure)
                        |> Result.map Some
                    | None -> Ok None

                TypeSyntaxBinding.finishCallableType
                    state.Tree
                    syntax
                    callable
                    parameterTypes
                    resultType
                    failureType
                    declaredEffects
                    (validateBoundaryPath state bindInitializer)
                    (isWriteToken state)
                    (mayLendWrite state)
                    (BuiltinTypes.isCopyScalar state.Builtins)
                |> Result.map (requestCallableType state)
            | TypeSyntaxBinding.AssociatedNameRequest(syntax, qualified) ->
                TypeSyntaxBinding.resolveAssociatedName state.Tree state.Builtins substitution syntax qualified
            | TypeSyntaxBinding.AssociatedConstructorRequest(syntax, qualified) ->
                TypeSyntaxBinding.prepareAssociatedConstructor state.Tree substitution syntax qualified
                |> Result.bind (fun constructorId ->
                    syntax.Arguments
                    |> List.map (
                        _.Tokens
                        >> (resolveTokensWithConstraints state bindInitializer constraints) constantScope substitution
                    )
                    |> TypeSyntaxBinding.collectResults
                    |> Result.bind (
                        TypeSyntaxBinding.finishAssociatedConstructor
                            state.Tree
                            state.TypeCatalog
                            state.Builtins
                            syntax
                            qualified
                            constructorId
                    )
                    |> Result.map (fun (template, arguments) -> (requestApplicationCore state) template arguments))
            | TypeSyntaxBinding.NamedRequest(name, arguments) ->
                (resolveNameWithConstraints state bindInitializer constraints) constantScope substitution name arguments)
    // Completion caches both success and diagnostics; an active demand
    // is distinct from a completed failure and from the depth bound.
    // Publish generic template facts only after successful completion.
    // Finally clears the active marker even when infrastructure fails,
    // so a later demand cannot mistake abandoned work for recursion.
    and completeNominal
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: TypeHeader)
        : Result<SemanticTypeDefinition, Diagnostic list> =
        let outermost = TypeDefinitions.activeCount state.TypeDefinitions = 0

        match TypeDefinitions.beginNominal state.TypeDefinitions state.Tree header with
        | Some result -> result
        | None ->
            let result =
                try
                    let result =
                        (definitionFor state bindInitializer) header
                        |> TypeDefinitions.finishNominal state.TypeDefinitions header

                    // A completed nominal publishes its borrow view, which callable interning
                    // reads to complete a contract over it (EL1, CALLABLE-IDENTITY-EL1-001).
                    match result with
                    | Ok definition ->
                        SemanticTypeCatalog.registerBorrowType
                            state.TypeCatalog
                            definition.TypeId
                            (SemanticBorrowTypes.describe definition)
                    | Error _ -> ()

                    result
                finally
                    TypeDefinitions.leaveNominal state.TypeDefinitions header.TypeId

            if outermost then
                reconcileCallableIdentities state
                // Reconciliation may have rewritten the completed definition.
                TypeDefinitions.tryResult state.TypeDefinitions header.TypeId
                |> Option.defaultValue result
            else
                result

    // EL1 reconciliation (CALLABLE-IDENTITY-EL1-001, K4) at each outermost nominal
    // completion and after the nominal phase. A callable interned while a nominal it names
    // had no view yet (not started, or still being completed) has a spelling key; once
    // the views exist, completeIdentities re-keys a singleton reading in place and merges
    // colliding spellings into one representative, and every binder owner written so far
    // follows its maps. Fails closed: no provisional or retired callable identity survives.
    and reconcileCallableIdentities (state: State) =
        if not (SemanticTypeCatalog.unsettledCallables state.TypeCatalog state.Builtins).IsEmpty then
            let maps =
                SemanticTypeCatalog.completeIdentities state.TypeCatalog state.Builtins state.CheckInferenceWork

            if not maps.Types.IsEmpty && state.CallableIdentitiesSealed then
                invalidOp "EL1 callable identity reconciliation would merge identities after the nominal phase"

            if not maps.Types.IsEmpty then
                TypeDefinitions.rewriteIdentities state.TypeDefinitions maps
                TypeDefinitions.rewriteApplicationIdentities state.ApplicationDefinitions maps
                TypeSyntaxBinding.rewriteIdentities state.TypeSyntax maps
                DeclarationIndex.rewriteApplicationIdentities state.SourceApplications maps

            let retired =
                [ TypeDefinitions.namedTypes state.TypeDefinitions
                  TypeDefinitions.applicationNamedTypes state.ApplicationDefinitions
                  TypeSyntaxBinding.aliasTargets state.TypeSyntax
                  DeclarationIndex.applicationNamedTypes state.SourceApplications ]
                |> Seq.concat
                |> Seq.exists (fun typeId -> SemanticIdentity.typeId maps typeId <> typeId)

            if
                retired
                || not (SemanticTypeCatalog.unsettledCallables state.TypeCatalog state.Builtins).IsEmpty
            then
                invalidOp "EL1 callable identity reconciliation left a provisional or retired callable identity"

    and definitionFor
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: TypeHeader)
        : Result<SemanticTypeDefinition, Diagnostic list> =
        let substitution =
            header.Parameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList

        let constraints =
            match (resolveConstraints state bindInitializer) substitution header.Syntax.Constraints with
            | Ok constraints -> constraints
            | Error problem ->
                state.Errors.Add problem
                []

        let substitution =
            (withAssociatedTypes state bindInitializer) substitution constraints

        // The ordinary initializer owns exact usize typing, overflow and budgets;
        // the representation owner supplies parsed syntax without a callback.
        let packingValue =
            TypeDefinitions.packingExpression state.Tree header
            |> Option.map (Result.bind ((resolveConstantExtent state bindInitializer) Map.empty substitution "SEM242"))
            |> Option.map (
                Result.bind (function
                    | KnownExtent value -> Ok value
                    | DependentExtent _ ->
                        Error(
                            diagnostic
                                "SEM242"
                                state.Tree
                                header.Syntax.Range
                                "packing requires a concrete constant usize expression"
                        ))
            )

        let draft, opaqueType =
            TypeDefinitions.prepareDefinition state.Tree header packingValue

        // Each stored member resolves at its GR1 member site (RS6), numbered as the
        // definition stores them: the opaque representation, fields, then case payloads.
        let mutable member' = 0

        let resolveMember (syntax: TypeSyntax) =
            let index = member'
            member' <- member' + 1

            withApplicationDemand
                state
                { Parent = None
                  Member = Some(header.TypeId, index)
                  RecordsRequests = true }
                (fun () ->
                    (resolveTypeWithConstraints state bindInitializer constraints) Map.empty substitution (Some syntax))

        match opaqueType with
        | None -> ()
        | Some syntax ->
            let result = resolveMember syntax
            state.Context <- TypeDefinitions.finishOpaque draft syntax result state.Context

        for field in header.Syntax.Fields do
            let result = resolveMember field.Type
            state.Context <- TypeDefinitions.finishField draft field result state.Context

        for case in header.Syntax.Cases do
            let pending, demands, next = TypeDefinitions.prepareCase draft case state.Context
            state.Context <- next

            match pending with
            | None -> ()
            | Some pending ->
                for index, syntax in demands |> List.indexed do
                    let result = resolveMember syntax
                    state.Context <- TypeDefinitions.finishPayload draft pending index syntax result state.Context

                TypeDefinitions.finishCase draft pending

        let integerRepresentation =
            match header.Syntax.Kind, header.Syntax.Representation with
            | (EnumDeclaration | FlagsEnumDeclaration), Some syntax ->
                match
                    (resolveTypeWithConstraints state bindInitializer constraints) Map.empty substitution (Some syntax)
                with
                | Error problem ->
                    TypeDefinitions.addProblem draft problem
                    None
                | Ok typeId ->
                    match TypeDefinitions.integerWidth state.Builtins typeId with
                    | None ->
                        TypeDefinitions.addProblem
                            draft
                            (diagnostic
                                "SEM332"
                                state.Tree
                                syntax.Range
                                "finite scalar representation must be an admitted integer type")

                        None
                    | Some _ when
                        header.Syntax.Kind = FlagsEnumDeclaration
                        && not (TypeDefinitions.isUnsignedInteger state.Builtins typeId)
                        ->
                        TypeDefinitions.addProblem
                            draft
                            (diagnostic
                                "SEM333"
                                state.Tree
                                syntax.Range
                                "flags enum requires an unsigned integer representation")

                        None
                    | Some _ -> Some typeId
            | FlagsEnumDeclaration, None ->
                TypeDefinitions.addProblem
                    draft
                    (diagnostic
                        "SEM333"
                        state.Tree
                        header.Syntax.Range
                        "flags enum requires an explicit unsigned representation")

                None
            | _ -> None

        let assignments = ResizeArray<CaseId * uint64 * FiniteScalarCaseRole>()
        let seenBits = HashSet<uint64>()
        let mutable nextBits = 0UL
        let mutable atomBits = 0UL
        let mutable previousConstants = Map.empty<string, BoundExpression option>

        let signed =
            integerRepresentation
            |> Option.exists (TypeDefinitions.isUnsignedInteger state.Builtins >> not)

        let width =
            integerRepresentation
            |> Option.bind (TypeDefinitions.integerWidth state.Builtins)
            |> Option.defaultValue 32

        for caseId, name, origin, discriminant in TypeDefinitions.admittedCases draft do
            let assigned =
                match integerRepresentation, discriminant with
                | None, Some expression ->
                    TypeDefinitions.addProblem
                        draft
                        (diagnostic
                            "SEM339"
                            state.Tree
                            (expressionRange expression)
                            "explicit discriminants require an integer representation")

                    None
                | None, None -> None
                | Some _, None when header.Syntax.Kind = FlagsEnumDeclaration ->
                    TypeDefinitions.addProblem
                        draft
                        (diagnostic "SEM341" state.Tree origin "flags cases require an explicit bit value")

                    None
                | Some _, None ->
                    if assignments.Count = 0 then
                        Some(0UL, OrdinaryEnumCase)
                    else
                        match TypeDefinitions.successorBits signed width nextBits with
                        | Error message ->
                            TypeDefinitions.addProblem draft (diagnostic "SEM336" state.Tree origin message)
                            None
                        | Ok bits -> Some(bits, OrdinaryEnumCase)
                | Some integerType, Some expression ->
                    match
                        bindConstantInitializer
                            state
                            bindInitializer
                            (previousConstants,
                             [],
                             substitution,
                             None,
                             Some integerType,
                             expression,
                             expressionRange expression)
                    with
                    | Error problem ->
                        TypeDefinitions.addProblem draft problem
                        None
                    | Ok value ->
                        match TypeDefinitions.bitsOfInteger state.Builtins value with
                        | None ->
                            TypeDefinitions.addProblem
                                draft
                                (diagnostic
                                    "SEM335"
                                    state.Tree
                                    (expressionRange expression)
                                    "discriminant is not an admitted integer constant")

                            None
                        | Some bits ->
                            let role =
                                match header.Syntax.Kind with
                                | FlagsEnumDeclaration when bits <> 0UL && (bits &&& (bits - 1UL)) = 0UL -> FlagsAtom
                                | FlagsEnumDeclaration when (bits &&& ~~~atomBits) = 0UL -> FlagsComposite
                                | FlagsEnumDeclaration ->
                                    TypeDefinitions.addProblem
                                        draft
                                        (diagnostic
                                            "SEM338"
                                            state.Tree
                                            (expressionRange expression)
                                            "flags value contains undeclared bits")

                                    FlagsComposite
                                | _ -> OrdinaryEnumCase

                            Some(bits, role)

            match assigned with
            | None -> ()
            | Some(bits, role) ->
                if (role = OrdinaryEnumCase || role = FlagsAtom) && not (seenBits.Add bits) then
                    TypeDefinitions.addProblem
                        draft
                        (diagnostic "SEM334" state.Tree origin "duplicate finite-scalar discriminant")
                else
                    nextBits <- bits

                    if role = FlagsAtom then
                        atomBits <- atomBits ||| bits

                    let constantValue =
                        integerRepresentation
                        |> Option.map (fun integerType ->
                            if TypeDefinitions.isUnsignedInteger state.Builtins integerType then
                                { Kind = BoundUnsignedConstant bits
                                  Type = integerType
                                  Origin = origin }
                            elif integerType = state.Builtins.I32 then
                                { Kind = BoundInt32Constant(int32 bits)
                                  Type = integerType
                                  Origin = origin }
                            else
                                { Kind = BoundInt64Constant(int64 bits)
                                  Type = integerType
                                  Origin = origin })

                    previousConstants <- Map.add name constantValue previousConstants
                    assignments.Add(caseId, bits, role)

        TypeDefinitions.completeFiniteScalar draft state.Builtins integerRepresentation (assignments |> Seq.toList)

        match TypeDefinitions.finishDefinition draft state.Builtins.Unit with
        | Error problems -> Error problems
        | Ok definition ->
            publishFiniteScalarMembers state bindInitializer definition
            Ok definition

    and protocolInterface
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        origin
        identity
        : (InterfaceId * SemanticInterface<AssociatedConstantDefault>) option =
        match Map.tryFind identity state.AuthenticatedProtocols with
        | None -> None
        | Some interfaceId ->
            match findInterfaceDefinition state bindInitializer origin interfaceId with
            | Ok definition -> Some(interfaceId, definition)
            | Error problem ->
                state.Errors.Add problem
                None

    and publishFiniteScalarMembers
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (definition: SemanticTypeDefinition)
        =
        match definition.Kind with
        | EnumType
        | FlagsEnumType when TypeDefinitions.isTagOnly definition ->
            let origin = definition.Origin

            let occupied name =
                (definition.Cases |> List.exists (fun case -> case.Name = name))
                || (definition.Fields |> List.exists (fun field -> field.Name = name))
                || (state.FunctionDeclarations
                    |> List.exists (fun declaration ->
                        match declaration.Owner, declaration.Syntax.Name with
                        | Some owner, Some token when owner.TypeId = definition.TypeId && token.Text = name -> true
                        | _ -> false))
                || state.OwnedConstantNames.Contains(definition.TypeId, name)

            let reserve name =
                if occupied name || not (state.OwnedConstantNames.Add(definition.TypeId, name)) then
                    state.Errors.Add(diagnostic "SEM326" state.Tree origin $"duplicate inherent member '{name}'")

            let publish name value =
                if occupied name then
                    state.Errors.Add(diagnostic "SEM326" state.Tree origin $"duplicate inherent member '{name}'")
                elif state.OwnedConstantNames.Add(definition.TypeId, name) then
                    ConstantBinding.publishInherent
                        state.ConstantState
                        definition.TypeId
                        name
                        definition.Exported
                        origin
                        value
                else
                    state.Errors.Add(diagnostic "SEM326" state.Tree origin $"duplicate inherent member '{name}'")

            publish
                "Count"
                (FiniteScalarBinding.countConstant state.Builtins origin (TypeDefinitions.tableCases definition).Length)

            reserve "Cases"
            reserve "Equals"
            reserve "Hash"

            match definition.FiniteScalar with
            | Some _ -> reserve "TryFrom"
            | None -> ()

            match definition.Kind, definition.FiniteScalar with
            | FlagsEnumType, Some facts ->
                reserve "Has"
                reserve "IsEmpty"
                reserve "Bits"
                reserve "FromBitsTruncate"

                let emptyBits =
                    { Kind =
                        BoundUnary(
                            BoundIntegerConvert TruncatingIntegerConversion,
                            FiniteScalarBinding.bitsConstant state.Builtins origin facts 0UL
                        )
                      Type = definition.TypeId
                      Origin = origin }

                let allBits =
                    match facts.Kind with
                    | FlagsDomain bits -> bits
                    | _ -> 0UL

                let allValue =
                    { Kind =
                        BoundUnary(
                            BoundIntegerConvert TruncatingIntegerConversion,
                            FiniteScalarBinding.bitsConstant state.Builtins origin facts allBits
                        )
                      Type = definition.TypeId
                      Origin = origin }

                publish "Empty" emptyBits
                publish "All" allValue
            | _ -> ()

            let genericOwner =
                match DeclarationIndex.tryTemplate state.SourceTemplates definition.TypeId with
                | Some header -> not header.Parameters.IsEmpty
                | None -> false

            if TypeDefinitions.isTagOnly definition && not genericOwner then
                match protocolInterface state bindInitializer origin EqProtocol with
                | None -> ()
                | Some(eqId, eqInterface) ->
                    let eqConformanceId, next = SemanticContext.addConformance state.Context
                    state.Context <- next
                    let eqFunctionId, next = SemanticContext.addFunction state.Context
                    state.Context <- next
                    let eqBodyId, next = SemanticContext.addBody state.Context
                    state.Context <- next
                    let selfLocal, next = SemanticContext.addLocal state.Context
                    state.Context <- next
                    let otherLocal, next = SemanticContext.addLocal state.Context
                    state.Context <- next
                    let returnLocal, next = SemanticContext.addLocal state.Context
                    state.Context <- next

                    let eqHeader, eqFunction =
                        FiniteScalarBinding.eqMembers
                            state.Builtins
                            definition
                            eqConformanceId
                            eqFunctionId
                            eqBodyId
                            selfLocal
                            otherLocal
                            returnLocal

                    let eqSlot =
                        eqInterface.Methods
                        |> List.tryFind (fun method' -> method'.Name = "Equals")
                        |> Option.map _.FunctionId

                    match eqSlot with
                    | None -> ()
                    | Some slot ->
                        let origin = definition.Origin

                        let token text =
                            { Kind = Identifier
                              Text = text
                              Range = origin }

                        let typeSyntax text =
                            { Boundary = NamedTypeSyntax
                              Name = Some(token text)
                              Arguments = []
                              Associated = None
                              FixedArray = None
                              Range = origin }

                        let eqDraft =
                            { ConformanceId = eqConformanceId
                              Syntax =
                                { GenericParameters = []
                                  Target = typeSyntax definition.Name
                                  Interface = typeSyntax "Eq"
                                  Constraints = []
                                  AssociatedTypes = []
                                  AssociatedConsts = []
                                  AssociatedRelations = []
                                  Methods = []
                                  DeclarationOnly = false
                                  Range = origin }
                              TargetTypeId = definition.TypeId
                              Interface =
                                { InterfaceId = eqId
                                  SelfTypeId = eqInterface.SelfTypeId
                                  SelfKind = eqInterface.SelfKind
                                  Name = eqInterface.Name
                                  Parameters = eqInterface.Parameters
                                  Origin = origin }
                              InterfaceArguments = []
                              Constraints = []
                              Parameters = [] }

                        ConformanceDeclarations.registerDraft state.ConformanceDeclarations state.Normalization eqDraft

                        ConformanceDeclarations.publishCompleted
                            state.ConformanceDeclarations
                            { ConformanceId = eqConformanceId
                              DeclarationKey = None
                              ParentConformanceId = None
                              Parameters = []
                              Constraints = []
                              TargetTypeId = definition.TypeId
                              InterfaceId = eqId
                              InterfaceArguments = []
                              AssociatedTypes = []
                              AssociatedConstructors = []
                              AssociatedConsts = []
                              AssociatedRelations = []
                              MethodBindings =
                                [ { Slot = slot
                                    Target = eqFunctionId
                                    Kind = InherentFulfillment } ] }

                        state.Headers.Add eqHeader
                        state.FiniteScalarFunctions.Add eqFunction

                    match protocolInterface state bindInitializer origin HashProtocol with
                    | Some(hashId, hashInterface) ->
                        let hashMethod =
                            hashInterface.Methods |> List.tryFind (fun method' -> method'.Name = "Hash")

                        match hashMethod with
                        | Some method' when method'.ParameterTypes.Length = 2 ->
                            let hashStateType = method'.ParameterTypes[1]
                            let hashConformanceId, next = SemanticContext.addConformance state.Context
                            state.Context <- next
                            let hashFunctionId, next = SemanticContext.addFunction state.Context
                            state.Context <- next
                            let hashBodyId, next = SemanticContext.addBody state.Context
                            state.Context <- next
                            let hashSelf, next = SemanticContext.addLocal state.Context
                            state.Context <- next
                            let hashStateLocal, next = SemanticContext.addLocal state.Context
                            state.Context <- next
                            let hashReturn, next = SemanticContext.addLocal state.Context
                            state.Context <- next

                            let hashHeader, hashFunction =
                                FiniteScalarBinding.hashMembers
                                    definition
                                    hashStateType
                                    hashConformanceId
                                    hashFunctionId
                                    hashBodyId
                                    hashSelf
                                    hashStateLocal
                                    hashReturn

                            let origin = definition.Origin

                            let token text =
                                { Kind = Identifier
                                  Text = text
                                  Range = origin }

                            let typeSyntax text =
                                { Boundary = NamedTypeSyntax
                                  Name = Some(token text)
                                  Arguments = []
                                  Associated = None
                                  FixedArray = None
                                  Range = origin }

                            let hashDraft =
                                { ConformanceId = hashConformanceId
                                  Syntax =
                                    { GenericParameters = []
                                      Target = typeSyntax definition.Name
                                      Interface = typeSyntax "Hash"
                                      Constraints = []
                                      AssociatedTypes = []
                                      AssociatedConsts = []
                                      AssociatedRelations = []
                                      Methods = []
                                      DeclarationOnly = false
                                      Range = origin }
                                  TargetTypeId = definition.TypeId
                                  Interface =
                                    { InterfaceId = hashId
                                      SelfTypeId = hashInterface.SelfTypeId
                                      SelfKind = hashInterface.SelfKind
                                      Name = hashInterface.Name
                                      Parameters = hashInterface.Parameters
                                      Origin = origin }
                                  InterfaceArguments = []
                                  Constraints = []
                                  Parameters = [] }

                            ConformanceDeclarations.registerDraft
                                state.ConformanceDeclarations
                                state.Normalization
                                hashDraft

                            ConformanceDeclarations.publishCompleted
                                state.ConformanceDeclarations
                                { ConformanceId = hashConformanceId
                                  DeclarationKey = None
                                  ParentConformanceId = None
                                  Parameters = []
                                  Constraints = []
                                  TargetTypeId = definition.TypeId
                                  InterfaceId = hashId
                                  InterfaceArguments = []
                                  AssociatedTypes = []
                                  AssociatedConstructors = []
                                  AssociatedConsts = []
                                  AssociatedRelations = []
                                  MethodBindings =
                                    [ { Slot = method'.FunctionId
                                        Target = hashFunctionId
                                        Kind = InherentFulfillment } ] }

                            state.Headers.Add hashHeader
                            state.FiniteScalarFunctions.Add hashFunction
                        | _ -> ()
                    | None -> ()

            match definition.FiniteScalar with
            | Some facts when TypeDefinitions.isTagOnly definition && not genericOwner ->
                match protocolInterface state bindInitializer origin FromProtocol with
                | Some(fromId, fromInterface) ->
                    let fromMethod =
                        fromInterface.Methods |> List.tryFind (fun method' -> method'.Name = "From")

                    match fromMethod with
                    | Some method' when method'.ParameterTypes.Length = 1 ->
                        let fromConformanceId, next = SemanticContext.addConformance state.Context
                        state.Context <- next
                        let fromFunctionId, next = SemanticContext.addFunction state.Context
                        state.Context <- next
                        let fromBodyId, next = SemanticContext.addBody state.Context
                        state.Context <- next
                        let valueLocal, next = SemanticContext.addLocal state.Context
                        state.Context <- next
                        let returnLocal, next = SemanticContext.addLocal state.Context
                        state.Context <- next

                        let fromHeader, fromFunction =
                            FiniteScalarBinding.fromMembers
                                state.Builtins
                                definition
                                fromConformanceId
                                fromFunctionId
                                fromBodyId
                                valueLocal
                                returnLocal

                        let token text =
                            { Kind = Identifier
                              Text = text
                              Range = origin }

                        let typeSyntax text =
                            { Boundary = NamedTypeSyntax
                              Name = Some(token text)
                              Arguments = []
                              Associated = None
                              FixedArray = None
                              Range = origin }

                        let integerName =
                            IntegerConversion.name state.Builtins facts.IntegerType |> Option.get

                        let fromDraft =
                            { ConformanceId = fromConformanceId
                              Syntax =
                                { GenericParameters = []
                                  Target = typeSyntax integerName
                                  Interface =
                                    { typeSyntax "From" with
                                        Arguments =
                                            [ { Tokens = [ token definition.Name ]
                                                Range = origin } ] }
                                  Constraints = []
                                  AssociatedTypes = []
                                  AssociatedConsts = []
                                  AssociatedRelations = []
                                  Methods = []
                                  DeclarationOnly = false
                                  Range = origin }
                              TargetTypeId = facts.IntegerType
                              Interface =
                                { InterfaceId = fromId
                                  SelfTypeId = fromInterface.SelfTypeId
                                  SelfKind = fromInterface.SelfKind
                                  Name = fromInterface.Name
                                  Parameters = fromInterface.Parameters
                                  Origin = origin }
                              InterfaceArguments = [ definition.TypeId ]
                              Constraints = []
                              Parameters = [] }

                        ConformanceDeclarations.registerDraft
                            state.ConformanceDeclarations
                            state.Normalization
                            fromDraft

                        ConformanceDeclarations.publishCompleted
                            state.ConformanceDeclarations
                            { ConformanceId = fromConformanceId
                              DeclarationKey = None
                              ParentConformanceId = None
                              Parameters = []
                              Constraints = []
                              TargetTypeId = facts.IntegerType
                              InterfaceId = fromId
                              InterfaceArguments = [ definition.TypeId ]
                              AssociatedTypes = []
                              AssociatedConstructors = []
                              AssociatedConsts = []
                              AssociatedRelations = []
                              MethodBindings =
                                [ { Slot = method'.FunctionId
                                    Target = fromFunctionId
                                    Kind = InherentFulfillment } ] }

                        state.Headers.Add fromHeader
                        state.FiniteScalarFunctions.Add fromFunction
                    | _ -> ()
                | None -> ()
            | _ -> ()

            let errorTypeId =
                Map.tryFind NumericConversionErrorType state.Names.AuthenticatedTypes

            let errorDefinition =
                errorTypeId
                |> Option.bind (fun typeId ->
                    Map.tryFind typeId state.ImportedDefinitionsById
                    |> Option.orElseWith (fun () -> TypeDefinitions.tryCompleted state.TypeDefinitions typeId)
                    |> Option.orElseWith (fun () ->
                        state.Imports.Types
                        |> List.tryFind (fun definition -> definition.TypeId = typeId)))

            match definition.FiniteScalar, errorTypeId, errorDefinition with
            | Some facts, Some errorType, Some errorDef when TypeDefinitions.isTagOnly definition && not genericOwner ->
                let invalidCase =
                    errorDef.Cases |> List.tryFind (fun case -> case.Name = "InvalidDiscriminant")

                let undeclaredCase =
                    errorDef.Cases |> List.tryFind (fun case -> case.Name = "UndeclaredBits")

                match invalidCase, undeclaredCase with
                | Some invalid, Some undeclared ->
                    let tryFromProtocol = protocolInterface state bindInitializer origin TryFromProtocol

                    let tryFromConformanceId =
                        match tryFromProtocol with
                        | Some _ ->
                            let conformanceId, next = SemanticContext.addConformance state.Context
                            state.Context <- next
                            Some conformanceId
                        | None -> None

                    let tryFromFunctionId, next = SemanticContext.addFunction state.Context
                    state.Context <- next
                    let tryFromBodyId, next = SemanticContext.addBody state.Context
                    state.Context <- next

                    let nextLocal () =
                        let local, next = SemanticContext.addLocal state.Context
                        state.Context <- next
                        local

                    let valueLocal = nextLocal ()
                    let failureLocal = nextLocal ()

                    let tryFromHeader, tryFromFunction =
                        FiniteScalarBinding.tryFromMembers
                            state.Builtins
                            definition
                            errorType
                            invalid.CaseId
                            undeclared.CaseId
                            tryFromConformanceId
                            tryFromFunctionId
                            tryFromBodyId
                            nextLocal
                            valueLocal
                            failureLocal

                    match tryFromProtocol, tryFromConformanceId with
                    | Some(tryFromId, tryFromInterface), Some tryFromConformanceId ->
                        let tryFromMethod =
                            tryFromInterface.Methods
                            |> List.tryFind (fun method' -> method'.Name = "TryFrom")

                        match tryFromMethod with
                        | Some method' when method'.ParameterTypes.Length = 1 ->
                            let origin = definition.Origin

                            let token text =
                                { Kind = Identifier
                                  Text = text
                                  Range = origin }

                            let typeSyntax text =
                                { Boundary = NamedTypeSyntax
                                  Name = Some(token text)
                                  Arguments = []
                                  Associated = None
                                  FixedArray = None
                                  Range = origin }

                            let integerName =
                                IntegerConversion.name state.Builtins facts.IntegerType |> Option.get

                            let tryFromDraft =
                                { ConformanceId = tryFromConformanceId
                                  Syntax =
                                    { GenericParameters = []
                                      Target = typeSyntax definition.Name
                                      Interface =
                                        { typeSyntax "TryFrom" with
                                            Arguments =
                                                [ { Tokens = [ token integerName ]
                                                    Range = origin } ] }
                                      Constraints = []
                                      AssociatedTypes = []
                                      AssociatedConsts = []
                                      AssociatedRelations = []
                                      Methods = []
                                      DeclarationOnly = false
                                      Range = origin }
                                  TargetTypeId = definition.TypeId
                                  Interface =
                                    { InterfaceId = tryFromId
                                      SelfTypeId = tryFromInterface.SelfTypeId
                                      SelfKind = tryFromInterface.SelfKind
                                      Name = tryFromInterface.Name
                                      Parameters = tryFromInterface.Parameters
                                      Origin = origin }
                                  InterfaceArguments = [ facts.IntegerType ]
                                  Constraints = []
                                  Parameters = [] }

                            ConformanceDeclarations.registerDraft
                                state.ConformanceDeclarations
                                state.Normalization
                                tryFromDraft

                            ConformanceDeclarations.publishCompleted
                                state.ConformanceDeclarations
                                { ConformanceId = tryFromConformanceId
                                  DeclarationKey = None
                                  ParentConformanceId = None
                                  Parameters = []
                                  Constraints = []
                                  TargetTypeId = definition.TypeId
                                  InterfaceId = tryFromId
                                  InterfaceArguments = [ facts.IntegerType ]
                                  AssociatedTypes = []
                                  AssociatedConstructors = []
                                  AssociatedConsts = []
                                  AssociatedRelations = []
                                  MethodBindings =
                                    [ { Slot = method'.FunctionId
                                        Target = tryFromFunctionId
                                        Kind = InherentFulfillment } ] }
                        | _ -> ()
                    | _ -> ()

                    state.Headers.Add tryFromHeader
                    state.FiniteScalarFunctions.Add tryFromFunction
                | _ -> ()
            | _ -> ()
        | _ -> ()

    and resolveInterfaceTypeWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (syntax: TypeSyntax)
        =
        let bindsName name =
            ModuleScope.bindsName state.Scope name syntax.Range

        syntax.Name
        |> Option.iter (fun name ->
            if bindsName name.Text || (BuiltinPredicateIdentity.tryParse name.Text).IsNone then
                admitModuleScope state name.Text name.Range)

        InterfaceBinding.prepareReference
            state.Tree
            state.Builtins.Allocator
            bindsName
            (DeclarationIndex.interfacesAt state.Names syntax.Range)
            syntax
        |> Result.bind (fun header ->
            List.zip header.Parameters syntax.Arguments
            |> List.map (fun (parameter, item) ->
                resolveGenericArgumentWithConstraints
                    state
                    bindInitializer
                    constraints
                    constantScope
                    substitution
                    parameter
                    item.Tokens)
            |> TypeSyntaxBinding.collectResults
            |> Result.bind (InterfaceBinding.finishReference state.Tree state.Builtins.Allocator syntax header))

    and resolveConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (substitution: Map<string, TypeId>)
        (constraints: ConstraintSyntax list)
        =
        let rec resolve scope completed remaining =
            match remaining with
            | [] -> Ok(List.rev completed)
            | constraint' :: rest ->
                let rec resolveInterfaces completed scope interfaces =
                    match interfaces with
                    | [] -> resolve scope completed rest
                    | interfaceSyntax :: tail ->
                        match
                            (match
                                constraint'.Subject.Name, constraint'.Subject.Associated, constraint'.Subject.Arguments
                             with
                             | Some name, None, [] ->
                                 match Map.tryFind name.Text scope with
                                 | Some typeId -> Ok typeId
                                 | None ->
                                     (resolveType state bindInitializer) Map.empty scope (Some constraint'.Subject)
                             | _ -> (resolveType state bindInitializer) Map.empty scope (Some constraint'.Subject)),
                            (resolveInterfaceType state bindInitializer) Map.empty scope interfaceSyntax
                        with
                        | Ok subject, Ok(interface', arguments) ->
                            match
                                InterfaceBinding.finishConstraint
                                    state.Tree
                                    state.TypeCatalog
                                    constraint'.Subject
                                    subject
                                    interface'
                                    arguments
                            with
                            | Error problem -> Error problem
                            | Ok value ->
                                let completed = value :: completed
                                let scope = (withAssociatedTypes state bindInitializer) scope (List.rev completed)
                                resolveInterfaces completed scope tail
                        | Error problem, _
                        | _, Error problem -> Error problem

                resolveInterfaces completed scope constraint'.Interfaces

        resolve substitution [] constraints

    and findNominalDefinition (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        if state.Names.LocalTypeIds.Contains typeId then
            (tryDeclaredTemplate state) typeId
            |> Option.map ((completeNominal state bindInitializer) >> Result.map Some)
            |> Option.defaultValue (Ok None)
        else
            Ok(Map.tryFind typeId state.ImportedDefinitionsById)

    and substituteBoundaryType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        substitution
        typeId
        =
        match Map.tryFind typeId substitution with
        | Some replacement -> replacement
        | None ->
            match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true, application ->
                application.Arguments
                |> List.map ((substituteBoundaryType state bindInitializer) substitution)
                |> (requestApplicationCore state) application.Template
            | _ -> typeId

    and validateBoundaryPath
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        path
        =
        match path with
        | [] -> true
        | name :: rest ->
            let definition, substitution =
                match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                | true,
                  { Template = DeclaredTemplate template
                    Arguments = arguments } ->
                    (findNominalDefinition state bindInitializer) template,
                    List.zip
                        (((DeclarationIndex.templatesById state.SourceTemplates)[template]).Parameters
                         |> List.map _.TypeId)
                        arguments
                    |> Map.ofList
                | _ -> (findNominalDefinition state bindInitializer) typeId, Map.empty

            match TypeDefinitions.boundaryPathStep definition name rest with
            | TypeDefinitions.AcceptedPath -> true
            | TypeDefinitions.RejectedPath -> false
            | TypeDefinitions.FieldPaths candidates ->
                candidates
                |> List.exists (fun (fieldType, fieldPath) ->
                    (validateBoundaryPath state bindInitializer)
                        ((substituteBoundaryType state bindInitializer) substitution fieldType)
                        fieldPath)

    and completeInterface
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: InterfaceHeader)
        =
        match InterfaceBinding.beginCompletion state.InterfaceCompletions state.Tree header with
        | Some result -> result
        | None ->
            try
                (bindInterfaceDeclaration state bindInitializer) header
                |> InterfaceBinding.finishCompletion state.InterfaceCompletions state.Normalization header
            finally
                InterfaceBinding.leaveCompletion state.InterfaceCompletions header.InterfaceId

    and findInterfaceDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        range
        interfaceId
        =
        match Map.tryFind interfaceId (InterfaceBinding.headers state.InterfaceCompletions) with
        | Some header ->
            match (completeInterface state bindInitializer) header with
            | Ok definition -> Ok definition
            | Error(problem :: _) -> Error problem
            | Error [] -> invalidOp "interface completion omitted its diagnostic"
        | None ->
            match Map.tryFind interfaceId (InterfaceBinding.definitions state.InterfaceCompletions) with
            | Some definition -> Ok definition
            | None when interfaceId = BuiltinProtocolIdentity.allocatorInterfaceId ->
                Error(diagnostic "SEM180" state.Tree range "Allocator cannot be used as an opaque or erased interface")
            | None when BuiltinPredicateIdentity.isPredicate interfaceId ->
                Error(
                    diagnostic
                        "SEM180"
                        state.Tree
                        range
                        "a structural predicate is only a bound: it has no members, conformances or values"
                )
            | None -> invalidOp "interface identity has no registered declaration"

    and bindInterfaceDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: InterfaceHeader)
        : Result<SemanticInterface<AssociatedConstantDefault>, Diagnostic list> =
        let firstProblem = state.Errors.Count
        let draft = InterfaceBinding.prepareDeclaration state.Tree header

        for associated in header.Syntax.AssociatedTypes do
            let prepared, next =
                InterfaceBinding.prepareAssociatedType draft state.TypeCatalog associated state.Context

            state.Context <- next

            match prepared with
            | None -> ()
            | Some(name, parameter) ->
                let value =
                    associated.Value
                    |> Option.map (fun syntax ->
                        (resolveType state bindInitializer)
                            Map.empty
                            (InterfaceBinding.substitution draft)
                            (Some syntax))

                InterfaceBinding.finishAssociatedType draft state.TypeCatalog associated name parameter value

        InterfaceBinding.noteInProgressAssociated
            state.InterfaceCompletions
            header.InterfaceId
            (InterfaceBinding.associatedTypeItems draft)

        for associated in header.Syntax.AssociatedConsts do
            let result =
                (resolveType state bindInitializer)
                    Map.empty
                    (InterfaceBinding.substitution draft)
                    (Some associated.Type)
                |> Result.bind (fun typeId ->
                    if typeId = state.Builtins.StringView then
                        Error(
                            diagnostic
                                "SEM322"
                                state.Tree
                                associated.Type.Range
                                "text constants are admitted only at module and inherent scope; associated StringView constants are not admitted"
                        )
                    else
                        Ok typeId)

            InterfaceBinding.finishAssociatedConstant draft associated result

        for associated in header.Syntax.AssociatedRelations do
            InterfaceBinding.admitAssociatedRelation draft associated

        let methodBaseSubstitution =
            InterfaceBinding.associatedTypeSlots draft
            |> List.fold
                (fun substitution (name, slot) ->
                    Map.add
                        $"Self.{name}"
                        ((requestApplicationCore state)
                            (AssociatedTemplate slot)
                            (header.SelfTypeId :: (header.Parameters |> List.map _.TypeId)))
                        substitution)
                (InterfaceBinding.substitution draft)

        for syntax in header.Syntax.Methods do
            let prepared, next =
                InterfaceBinding.prepareMethod
                    state.Builtins
                    draft
                    state.TypeCatalog
                    methodBaseSubstitution
                    syntax
                    state.Context

            state.Context <- next

            match prepared with
            | None -> ()
            | Some(name, parameters, substitution) ->
                let methodConstraints =
                    match (resolveConstraints state bindInitializer) substitution syntax.Constraints with
                    | Ok constraints ->
                        if
                            constraints
                            |> List.exists (fun constraint' ->
                                constraint'.Subject = header.SelfTypeId
                                && constraint'.InterfaceId = header.InterfaceId)
                        then
                            InterfaceBinding.addProblem
                                draft
                                (diagnostic "SEM325" state.Tree syntax.Range "cyclic interface member completion")

                        constraints
                    | Error problem ->
                        InterfaceBinding.addProblem draft problem
                        []

                let substitution =
                    (withAssociatedTypes state bindInitializer) substitution methodConstraints

                let receiverTypes =
                    syntax.Receiver
                    |> Option.map (fun _ -> [ Ok header.SelfTypeId ])
                    |> Option.defaultValue []

                let parameterTypes =
                    receiverTypes
                    @ (syntax.Parameters
                       |> List.map (fun parameter ->
                           (resolveType state bindInitializer) Map.empty substitution (Some parameter.Type)))

                let resultType =
                    (resolveType state bindInitializer) Map.empty substitution syntax.ReturnType

                let failureType =
                    match syntax.InferredFailure with
                    | Some range ->
                        Some(
                            Error(
                                diagnostic
                                    "SEM412"
                                    state.Tree
                                    range
                                    "bare 'fails' is only admitted on private body-bearing functions; an interface method spells its failure type"
                            )
                        )
                    | None ->
                        syntax.FailureType
                        |> Option.map (fun syntax ->
                            (resolveType state bindInitializer) Map.empty substitution (Some syntax))

                let prepared, next =
                    InterfaceBinding.prepareResolvedMethod
                        draft
                        (DeclarationIndex.applicationsById state.SourceApplications)
                        state.Builtins
                        syntax
                        name
                        parameters
                        methodConstraints
                        (TypeSyntaxBinding.collectResults parameterTypes)
                        resultType
                        failureType
                        state.Context

                state.Context <- next

                match prepared with
                | None -> ()
                | Some method' ->
                    let explicitParameterTypes, resultType =
                        InterfaceBinding.methodBoundaryTypes method'

                    let validatePath root path =
                        let typeId =
                            match root with
                            | ReceiverRoot ->
                                if syntax.Receiver.IsSome then
                                    Some header.SelfTypeId
                                else
                                    None
                            | EnvironmentRoot -> None
                            | ParameterRoot index -> explicitParameterTypes |> List.tryItem index
                            | ResultRoot -> Some resultType

                        typeId
                        |> Option.exists (fun typeId -> (validateBoundaryPath state bindInitializer) typeId path)

                    let parameterType root =
                        match root with
                        | ParameterRoot index -> explicitParameterTypes |> List.tryItem index
                        | _ -> None

                    let writeToken root =
                        parameterType root |> Option.exists (isWriteToken state)

                    let lendsWrite root =
                        parameterType root |> Option.exists (mayLendWrite state)

                    let sourceLends =
                        SignatureBinding.sourceLends (BuiltinTypes.isCopyScalar state.Builtins) explicitParameterTypes

                    let relationResult =
                        bindFunctionRelations
                            syntax.Receiver
                            None
                            syntax.Parameters
                            validatePath
                            (syntax.FailureType.IsSome || syntax.InferredFailure.IsSome)
                            writeToken
                            lendsWrite
                            sourceLends
                            (fun name -> InterfaceBinding.tryRelation draft name)
                            syntax.Effects

                    let fixedArrays =
                        SemanticTypeCatalog.fixedArrays state.TypeCatalog
                        |> Seq.map (fun array -> array.TypeId, array)
                        |> Map.ofSeq

                    let builtinApplication typeId =
                        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                        | true, { Template = BuiltinTemplate builtin } -> Some builtin
                        | _ -> None

                    // The payload a builtin container or owner holds (its first argument), as
                    // MIR's classifier reads it (MirParameterPassing.borrowView), so the slot
                    // reading and the conformance check classify one type alike.
                    let heldPayload typeId =
                        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                        | true,
                          { Template = BuiltinTemplate(BuiltinList | BuiltinOwnedArray | BuiltinSmallList | BuiltinSmallListIterator | BuiltinBox | BuiltinShared | BuiltinAtomic)
                            Arguments = payload :: _ } -> Some payload
                        | _ -> None

                    let rec carriesBorrow visiting typeId =
                        if typeId = state.Builtins.StringView then
                            true
                        elif Set.contains typeId visiting then
                            false
                        else
                            let visiting = Set.add typeId visiting

                            match builtinApplication typeId, heldPayload typeId with
                            | Some(BuiltinView | BuiltinMutView | BuiltinSpan | BuiltinMutableSpan), _ -> true
                            | _, Some payload -> carriesBorrow visiting payload
                            | _ ->
                                match Map.tryFind typeId fixedArrays with
                                | Some array when not (ConstantExtent.isZero array.Length) ->
                                    carriesBorrow visiting array.ElementTypeId
                                | _ ->
                                    (tryObligationDefinition state bindInitializer) typeId
                                    |> Option.exists (fun (definition: SemanticTypeDefinition) ->
                                        match definition.Kind with
                                        | ViewType _
                                        | MutViewType _
                                        | SpanType _
                                        | MutableSpanType _
                                        | ViewStructType
                                        | RawPointerType((ReadPointer | MutablePointer | NullableReadPointer | NullableMutablePointer),
                                                         _) -> true
                                        | _ ->
                                            (definition.Fields
                                             |> List.exists (fun field -> carriesBorrow visiting field.Type))
                                            || (definition.Cases
                                                |> List.exists (fun case ->
                                                    case.Fields
                                                    |> List.exists (fun field -> carriesBorrow visiting field.Type))))

                    // The borrow sources of MirParameterPassing.borrowSource and the
                    // binder's callable check: storage that can back a view, heap
                    // owners, shared owners and callable environments.
                    let canLend typeId =
                        Map.containsKey typeId fixedArrays
                        || carriesBorrow Set.empty typeId
                        || (match builtinApplication typeId with
                            | Some(BuiltinBox | BuiltinList | BuiltinOwnedArray | BuiltinSmallList | BuiltinSmallListIterator | BuiltinShared | BuiltinAtomic) ->
                                true
                            | _ -> false)
                        || ((tryObligationDefinition state bindInitializer) typeId
                            |> Option.exists (fun (definition: SemanticTypeDefinition) ->
                                match definition.Kind with
                                | StructType
                                | ViewStructType
                                | UnionType
                                | FailureSetType _
                                | TupleType _ ->
                                    not definition.Fields.IsEmpty
                                    || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                                | OpaqueType _
                                | BoxType _
                                | ListType _
                                | SmallListType _
                                | SmallListIteratorType _
                                | OwnedArrayType _
                                | SharedType _
                                | AtomicType _
                                | CallableType _ -> true
                                | _ -> false))

                    // EL1 (decision RE3): stated result facts must be valid, and the default reading
                    // completes the undescribed borrowed paths into the stored slot descriptor, for a
                    // bodyless slot and for one with a default body alike (the default body and every
                    // member refine the completed slot). Only a path without a reading needs an
                    // annotation (SEM355, listing the fixes). A default body whose result type is
                    // built over Self (an adapter such as MapIterator[Self, …], whose completion may
                    // require this interface) is not read here: demanding that type during the
                    // interface's completion cycles, and its slot stays as stated, so the default
                    // body that borrows into it is rejected (SEM356), never admitted.
                    let rec overSelf visiting typeId =
                        typeId = header.SelfTypeId
                        || (not (Set.contains typeId visiting)
                            && (let visiting = Set.add typeId visiting

                                (match
                                    (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId
                                 with
                                 | true, application -> application.Arguments |> List.exists (overSelf visiting)
                                 | false, _ -> false)
                                || (Map.tryFind typeId fixedArrays
                                    |> Option.exists (fun array -> overSelf visiting array.ElementTypeId))))

                    let relationResult =
                        if
                            (syntax.DeclarationOnly || not (overSelf Set.empty resultType))
                            && carriesBorrow Set.empty resultType
                        then
                            match relationResult with
                            | Ok(relations, applications, accesses) ->
                                let resultFacts =
                                    RelationDescriptor.relations relations
                                    |> List.filter (function
                                        | SharedBorrow({ Root = ResultRoot }, _)
                                        | ExclusiveBorrow({ Root = ResultRoot }, _)
                                        | BackedBy({ Root = ResultRoot }, _) -> true
                                        | _ -> false)

                                let sourceValid source =
                                    let sourceType, mode =
                                        match source.Root with
                                        | ReceiverRoot when syntax.Receiver.IsSome ->
                                            Some header.SelfTypeId, syntax.Receiver
                                        | ParameterRoot index ->
                                            explicitParameterTypes |> List.tryItem index,
                                            syntax.Parameters |> List.tryItem index |> Option.map _.Mode
                                        | _ -> None, None

                                    mode <> Some Take
                                    && sourceType
                                       |> Option.exists (fun typeId ->
                                           (source.Root = ReceiverRoot || typeId = header.SelfTypeId || canLend typeId)
                                           && (validateBoundaryPath state bindInitializer) typeId source.Path)

                                let covers backing target =
                                    backing.Root = target.Root
                                    && (List.length backing.Path <= List.length target.Path)
                                    && (List.take (List.length backing.Path) target.Path = backing.Path)

                                let borrowFacts =
                                    resultFacts
                                    |> List.choose (function
                                        | SharedBorrow(target, sources) -> Some(target, sources, false)
                                        | ExclusiveBorrow(target, sources) -> Some(target, sources, true)
                                        | _ -> None)

                                let applied =
                                    applications
                                    |> List.exists (fun application -> application.Target.Root = ResultRoot)

                                let place (value: BoundaryPlace) =
                                    let root =
                                        match value.Root with
                                        | ReceiverRoot
                                        | EnvironmentRoot -> "self"
                                        | ResultRoot -> "result"
                                        | ParameterRoot index ->
                                            syntax.Parameters
                                            |> List.tryItem index
                                            |> Option.bind _.Name
                                            |> Option.map _.Text
                                            |> Option.defaultValue $"parameter{index}"

                                    root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

                                let report message (notes: string list) =
                                    InterfaceBinding.addProblem
                                        draft
                                        { diagnostic
                                              "SEM355"
                                              state.Tree
                                              name.Range
                                              $"interface method '{name.Text}' {message}" with
                                            Fixes = []
                                            Notes = notes |> List.map (fun hint -> $"hint: {hint}") }

                                // The receiver is Self: it can always back a result. Parameters are sources
                                // when their type can lend; a generic parameter is not a source here, so an
                                // implementation that returns from one does not refine the slot (SEM356).
                                let classifier =
                                    let describe typeId =
                                        match builtinApplication typeId with
                                        | Some(BuiltinView | BuiltinSpan) -> Some(BorrowLeaf false)
                                        | Some(BuiltinMutView | BuiltinMutableSpan) -> Some(BorrowLeaf true)
                                        | Some(BuiltinList | BuiltinOwnedArray | BuiltinSmallList | BuiltinSmallListIterator) ->
                                            Some(BorrowLender(heldPayload typeId |> Option.map List.singleton))
                                        | _ ->
                                            (tryObligationDefinition state bindInitializer) typeId
                                            |> Option.map SemanticBorrowTypes.describe

                                    let semantic =
                                        BorrowClassifier.create
                                            state.Builtins.StringView
                                            (fun _ -> false)
                                            (fun typeId ->
                                                Map.tryFind typeId fixedArrays
                                                |> Option.map (fun array ->
                                                    array.ElementTypeId, ConstantExtent.isZero array.Length))
                                            describe

                                    { semantic with
                                        Lends =
                                            fun typeId ->
                                                if typeId = header.SelfTypeId then
                                                    Some true
                                                else
                                                    semantic.Lends typeId |> Option.orElse (Some false) }

                                let sources =
                                    [ match syntax.Receiver with
                                      | Some Look ->
                                          yield
                                              { Place = { Root = ReceiverRoot; Path = [] }
                                                Authority = SharedSource }
                                      | Some Change ->
                                          yield
                                              { Place = { Root = ReceiverRoot; Path = [] }
                                                Authority = ExclusiveSource }
                                      // A Take receiver is a transfer source (BA1): Self may carry
                                      // any borrow, so it can back a writable path; the result keeps
                                      // what self carried, never self's own storage.
                                      | Some Take ->
                                          yield
                                              { Place = { Root = ReceiverRoot; Path = [] }
                                                Authority = TransferSource true }
                                      | None -> ()

                                      for index, parameter in syntax.Parameters |> List.indexed do
                                          match explicitParameterTypes |> List.tryItem index with
                                          | Some typeId ->
                                              match BorrowClassifier.authority classifier parameter.Mode typeId with
                                              | Some(Some authority) ->
                                                  yield
                                                      { Place =
                                                          { Root = ParameterRoot index
                                                            Path = [] }
                                                        Authority = authority }
                                              | _ -> ()
                                          | None -> () ]

                                // RE5 through its one classifier (BodylessReading.sharedOnWritable): a
                                // stated shared borrow never names a writable result path, except as
                                // the shared half of a mixed-authority pair (FN3 stage 2). A result
                                // whose borrows are not known yet (a generic Self) names none.
                                let sharedOnWritable =
                                    BodylessReading.sharedOnWritable classifier.BorrowShape resultFacts resultType
                                    |> Option.defaultValue []

                                let statedFactValid
                                    (target: BoundaryPlace, sources: BoundaryPlace list, exclusive: bool)
                                    =
                                    not (List.isEmpty sources)
                                    && List.forall sourceValid sources
                                    && (exclusive || not (List.contains target sharedOnWritable))
                                    && (resultFacts
                                        |> List.exists (function
                                            | BackedBy(backingTarget, backing) ->
                                                covers backingTarget target
                                                && List.forall sourceValid backing
                                                && List.forall (fun source -> List.contains source backing) sources
                                            | _ -> false))

                                if applied then
                                    relationResult
                                elif not (List.forall statedFactValid borrowFacts) then
                                    // The hint is the default reading when one exists, else each candidate.
                                    let hints =
                                        match
                                            BodylessReading.read classifier.BorrowShape (Some sources) [] resultType
                                        with
                                        | ReadingAdds(_ :: _ as added) ->
                                            match RelationDescriptor.create added with
                                            | Ok reading ->
                                                match RelationDescriptor.presentation place reading with
                                                | Some presentation ->
                                                    [ $"omit the facts: the default reading is [relation {presentation}]" ]
                                                | None ->
                                                    [ "omit the facts: every borrowed result path has a default reading" ]
                                            | Error _ -> []
                                        | ReadingMissing(problems, _) ->
                                            problems |> List.collect (BodylessReading.hints place)
                                        | ReadingAdds []
                                        | ReadingUndetermined -> []

                                    report
                                        "states result relation facts that do not name valid sources, backing and authority for its borrowed result"
                                        hints

                                    relationResult
                                else
                                    match
                                        BodylessReading.read
                                            classifier.BorrowShape
                                            (Some sources)
                                            (RelationDescriptor.relations relations)
                                            resultType
                                    with
                                    | ReadingAdds []
                                    | ReadingUndetermined -> relationResult
                                    | ReadingAdds added ->
                                        RelationDescriptor.relations relations @ added
                                        |> RelationDescriptor.create
                                        |> Result.map (fun completed -> completed, applications, accesses)
                                        |> Result.mapError (sprintf "%A")
                                    | ReadingMissing(problems, _) ->
                                        for problem in problems do
                                            match problem with
                                            | AmbiguousExclusiveSources(target, _) ->
                                                report
                                                    $"returns a writable borrow at '{place target}' that could come from several exclusive sources; state which one or list them"
                                                    (BodylessReading.hints place problem)
                                            | NoBackingSource(target, true) ->
                                                report
                                                    $"returns a writable borrow at '{place target}' but has no Change or write-token source that could back it"
                                                    []
                                            | NoBackingSource(target, false) ->
                                                report
                                                    $"returns a borrow at '{place target}' but has no source that could back it"
                                                    []

                                        relationResult
                            | Error _ -> relationResult
                        else
                            relationResult

                    InterfaceBinding.finishMethod draft method' relationResult

        // An interface cannot require a structural predicate of its implementers: the bound
        // belongs on the generic parameters that need it (decision GC4).
        let constraints =
            (resolveConstraints state bindInitializer) (InterfaceBinding.substitution draft) header.Syntax.Constraints
            |> Result.bind (fun values ->
                match
                    values
                    |> List.tryFind (fun value -> BuiltinPredicateIdentity.isPredicate value.InterfaceId)
                with
                | Some _ ->
                    Error(
                        diagnostic
                            "SEM181"
                            state.Tree
                            header.Syntax.Range
                            "an interface cannot require a structural predicate; bound the generic parameters that need it"
                    )
                | None -> Ok values)

        let completed =
            InterfaceBinding.completeDeclaration
                draft
                state.Builtins
                state.RawFfiPackage
                (state.ModuleAt header.Syntax.Range)
                state.CanonicalStdAuthority
                state.Names.AuthenticatedTypes
                constraints

        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        InterfaceBinding.finishDeclaration draft completed dependencyProblems
        |> Result.map (fun interface' ->
            let interface', defaults, next =
                InterfaceBinding.registerDefaultBodies interface' header.Syntax state.Context

            state.Context <- next

            // Interface signatures intern Self.Item as the associated
            // projection. Default templates bind that same name as a generic
            // slot so intern substitutes Owner.Item without a second lookup.
            // Replace only a whole parameter/result/failure type that is the
            // projection; nested MapIterator and callback shapes keep the
            // interned application so their fields still compare.
            let associatedSlotSubstitution =
                InterfaceBinding.associatedTypeSlots draft
                |> List.choose (fun (name, slot) ->
                    match Map.tryFind $"Self.{name}" methodBaseSubstitution with
                    | Some application when application <> slot -> Some(application, slot)
                    | _ -> None)
                |> Map.ofList

            let defaults =
                if associatedSlotSubstitution.IsEmpty then
                    defaults
                else
                    let rewrite typeId =
                        match Map.tryFind typeId associatedSlotSubstitution with
                        | Some slot -> slot
                        | None -> typeId

                    defaults
                    |> List.map (fun defaultHeader ->
                        { defaultHeader with
                            ParameterTypes = defaultHeader.ParameterTypes |> List.map rewrite
                            ResultType = rewrite defaultHeader.ResultType
                            FailureType = defaultHeader.FailureType |> Option.map rewrite })

            state.Headers.AddRange defaults
            interface')

    and withAssociatedTypes
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        substitution
        constraints
        =
        let projections =
            constraints
            |> List.collect (fun (constraint': SemanticConstraint) ->
                let items =
                    match
                        InterfaceBinding.associatedTypesForConstraint
                            state.InterfaceCompletions
                            constraint'.InterfaceId
                    with
                    | Some items -> items
                    | None ->
                        match
                            Map.tryFind constraint'.InterfaceId (InterfaceBinding.headers state.InterfaceCompletions)
                        with
                        | Some header ->
                            match (completeInterface state bindInitializer) header with
                            | Ok definition -> definition.AssociatedTypes
                            | Error problems ->
                                state.Errors.AddRange problems
                                []
                        | None ->
                            Map.tryFind
                                constraint'.InterfaceId
                                (InterfaceBinding.definitions state.InterfaceCompletions)
                            |> Option.map _.AssociatedTypes
                            |> Option.defaultValue []

                InterfaceBinding.associatedScopeCandidates substitution constraint' items)
            |> List.groupBy fst

        (substitution, projections)
        ||> List.fold (fun names (name, candidates) ->
            match candidates |> List.map snd |> List.distinct with
            | [ slot, arguments ] ->
                Map.add name ((requestApplicationCore state) (AssociatedTemplate slot) arguments) names
            | _ -> names)

    and declarationTrustedPrimitive (state: State) (declaration: FunctionDeclaration) =
        declaration.Syntax.Name
        |> Option.bind (fun name ->
            (match declaration.Owner with
             | Some owner ->
                 Ffi.trustedMemberKey
                     state.RawFfiPackage
                     (state.ModuleAt declaration.Syntax.Range)
                     owner.Name
                     name.Text
             | None -> Ffi.trustedFunctionKey state.RawFfiPackage (state.ModuleAt declaration.Syntax.Range) name.Text)
            |> (trustedPrimitive state))

    and bindFunctionDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (declaration: FunctionDeclaration)
        : Result<FunctionHeader, Diagnostic list> =
        let firstProblem = state.Errors.Count
        let draft = FunctionSignatures.prepareDeclaration state.Tree declaration
        let mutable completedHeader = None
        let owner = declaration.Owner
        let syntax = declaration.Syntax

        let ownerTypeId =
            owner
            |> Option.map (fun owner ->
                if owner.Parameters.IsEmpty then
                    owner.TypeId
                else
                    (requestApplicationCore state)
                        (DeclaredTemplate owner.TypeId)
                        (owner.Parameters |> List.map _.TypeId))

        let explicitSubstitution = FunctionSignatures.explicitSubstitution draft ownerTypeId

        for index, (parameter: ParameterSyntax) in syntax.Parameters |> List.indexed do
            if
                FunctionSignatures.isCapabilityWitness
                    (DeclarationIndex.interfacesAt state.Names parameter.Type.Range)
                    parameter
            then

                let resolved =
                    (resolveInterfaceType state bindInitializer) Map.empty explicitSubstitution parameter.Type

                state.Context <-
                    FunctionSignatures.admitCapabilityWitness draft state.TypeCatalog index resolved state.Context

        let parameters = FunctionSignatures.parameters draft
        let mutable substitution = explicitSubstitution
        let capabilityTypes = FunctionSignatures.capabilityTypes draft

        let allocate () =
            declaration.FunctionId, declaration.BodyId

        let trusted = (declarationTrustedPrimitive state) declaration
        FunctionSignatures.validateDeclaration draft (state.RawFfiAuthorizedAt declaration.Syntax.Range) trusted

        let resolveResultType constraints syntax =
            FunctionSignatures.prepareResultType state.Tree parameters.IsEmpty syntax
            |> Result.bind (function
                | FunctionSignatures.ResolvedDeclarationType typeId -> Ok typeId
                | FunctionSignatures.OrdinaryDeclarationType ordinary ->
                    (resolveTypeWithConstraints state bindInitializer constraints) Map.empty substitution ordinary
                | FunctionSignatures.InterfaceDeclarationType boundary ->
                    (resolveInterfaceTypeWithConstraints state bindInitializer constraints)
                        Map.empty
                        substitution
                        boundary
                    |> Result.bind (fun (interface', arguments) ->
                        (findInterfaceDefinition state bindInitializer) boundary.Range interface'.InterfaceId
                        |> Result.bind (fun semanticInterface ->
                            let result, next =
                                DeclarationContracts.admitOpaque
                                    state.BoundaryContracts
                                    state.Tree
                                    boundary.Range
                                    semanticInterface
                                    interface'
                                    arguments
                                    state.Context

                            match result with
                            | Ok typeId when next <> state.Context ->
                                state.Layers.Created(OwnedKey "opaque", [ IdentityClaim.ofType typeId ])
                            | _ -> ()

                            state.Context <- next
                            result)))

        let resolveParameterType constraints syntax =
            FunctionSignatures.prepareParameterType state.Tree parameters.IsEmpty capabilityTypes syntax
            |> Result.bind (function
                | FunctionSignatures.ResolvedDeclarationType typeId -> Ok typeId
                | FunctionSignatures.OrdinaryDeclarationType ordinary ->
                    (resolveTypeWithConstraints state bindInitializer constraints) Map.empty substitution ordinary
                | FunctionSignatures.InterfaceDeclarationType boundary ->
                    (resolveInterfaceTypeWithConstraints state bindInitializer constraints)
                        Map.empty
                        substitution
                        boundary
                    |> Result.bind (fun (interfaceHeader, arguments) ->
                        (findInterfaceDefinition state bindInitializer) boundary.Range interfaceHeader.InterfaceId
                        |> Result.bind (fun interface' ->
                            let result, next =
                                DeclarationContracts.admitErased
                                    state.BoundaryContracts
                                    state.Tree
                                    boundary.Range
                                    (DeclarationIndex.applicationsById state.SourceApplications)
                                    interface'
                                    interfaceHeader
                                    arguments
                                    state.Context

                            match result with
                            | Ok typeId when next <> state.Context ->
                                state.Layers.Created(
                                    DerivedKey(
                                        "erased",
                                        IdentityClaim.ofType interface'.SelfTypeId
                                        :: (arguments |> List.map IdentityClaim.ofType)
                                    ),
                                    [ IdentityClaim.ofType typeId ]
                                )
                            | Ok typeId -> state.Layers.Read(IdentityClaim.ofType typeId)
                            | Error _ -> ()

                            state.Context <- next
                            result)))

        // A member of a generic type relies on the type's own bounds (decision GC5): every
        // value of the owner's application was constructed under them.
        let ownerConstraints =
            match owner with
            | Some owner when not owner.Syntax.Constraints.IsEmpty ->
                (resolveConstraints state bindInitializer) explicitSubstitution owner.Syntax.Constraints
            | _ -> Ok []

        match
            ownerConstraints
            |> Result.bind (fun implied ->
                (resolveConstraints state bindInitializer) substitution syntax.Constraints
                |> Result.map (fun own -> implied @ own))
        with
        | Error problem -> FunctionSignatures.addProblem draft problem
        | Ok constraints ->
            let constraints = FunctionSignatures.withCapabilityConstraints draft constraints

            substitution <- (withAssociatedTypes state bindInitializer) substitution constraints

            match
                bindHeader
                    state.Tree
                    state.Builtins.I32
                    trusted
                    ownerTypeId
                    None
                    parameters
                    constraints
                    (resolveParameterType constraints)
                    (resolveResultType constraints)
                    (validateBoundaryPath state bindInitializer)
                    (isWriteToken state)
                    (mayLendWrite state)
                    (BuiltinTypes.isCopyScalar state.Builtins)
                    allocate
                    syntax
            with
            | Ok header ->
                completedHeader <- Some header

                DeclarationContracts.attachOpaqueFunction state.BoundaryContracts header.ResultType header.FunctionId
            | Error problem -> FunctionSignatures.addProblem draft problem

        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        FunctionSignatures.finishDeclaration draft completedHeader dependencyProblems

    and completeSignature
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (declaration: FunctionDeclaration)
        =
        match FunctionSignatures.beginSignature state.FunctionSignatures state.Tree declaration with
        | Some result -> result
        | None ->
            try
                (bindFunctionDeclaration state bindInitializer) declaration
                |> FunctionSignatures.finishSignature state.FunctionSignatures declaration.FunctionId
            finally
                FunctionSignatures.leaveSignature state.FunctionSignatures declaration.FunctionId

    and substituteType (state: State) substitution typeId =
        TypeNormalization.substitute state.Normalization state.Context substitution typeId
        |> (finishTypeNormalization state)

    // GR1 over type applications (RS6): an application whose demand chain already holds
    // an application of the same template, demanded by the same template member, with
    // strictly smaller arguments re-enters that member forever. It is SEM080 at the
    // declaring template (once per growing cycle) and is never materialized, so it
    // demands nothing further and the application closure ends.
    and refusesGrowingApplication (state: State) (application: TypeApplicationDraft) =
        if state.GrowingApplications.Contains application.TypeId then
            true
        else
            match InstantiationGrowth.tryEntry state.TypeGrowth application.TypeId with
            | Some({ Parent = Some _ } as entry) ->
                match InstantiationGrowth.tryGrowingAncestor state.TypeGrowth entry.Parent entry.Site entry.Size with
                | None -> false
                | Some(earlier, cycle) ->
                    state.GrowingApplications.Add application.TypeId |> ignore

                    if InstantiationGrowth.claimReport state.TypeGrowth cycle then
                        let describe = typeDisplay state

                        let declaration =
                            match entry.Site with
                            | TemplateMemberSite(declaration, _, _) -> Some declaration
                            | SourceTypeRequest -> None

                        let origin =
                            declaration
                            |> Option.bind (DeclarationIndex.tryTemplate state.SourceTemplates)
                            |> Option.map _.Syntax.Range

                        let earlierArguments = earlier.Arguments |> List.map describe |> String.concat ", "

                        let message =
                            $"generic application has expanding recursive value layout: '{describe application.TypeId}' re-enters its template with larger arguments than [{earlierArguments}]"

                        state.Errors.Add(
                            match origin with
                            | Some origin -> diagnostic "SEM080" state.Tree origin message
                            | None -> packageDiagnostic "SEM080" message
                        )

                    true
            | _ -> false

    and materializeApplication (state: State) application =
        // A hit records its touches inside `hasApplication`.
        if not (TypeDefinitions.hasApplication state.ApplicationDefinitions application.TypeId) then
            match application.Template with
            | ParameterTemplate _
            | AssociatedTemplate _ -> ()
            | BuiltinTemplate builtin ->
                TypeDefinitions.completeBuiltinApplication
                    state.ApplicationDefinitions
                    (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                    application
                    builtin
            | DeclaredTemplate applicationTemplate when
                TypeDefinitions.nominalFailed state.TypeDefinitions applicationTemplate
                ->
                ()
            | DeclaredTemplate _ when (refusesGrowingApplication state) application -> ()
            | DeclaredTemplate applicationTemplate ->
                let template = TypeDefinitions.template state.TypeDefinitions applicationTemplate
                // The materialized members are one keyed entry of the body that demands them.
                state.Layers.Open(DerivedKey("materialization", [ IdentityClaim.ofType application.TypeId ]))

                let substitution, draft =
                    TypeDefinitions.prepareMaterialization
                        ((DeclarationIndex.templatesById state.SourceTemplates)[applicationTemplate]).Parameters
                        application

                // Each substituted member demands its applications on behalf of this one,
                // at that member's GR1 site (RS6).
                let substituteMember member' typeId =
                    withApplicationDemand
                        state
                        { Parent = Some application.TypeId
                          Member = Some(applicationTemplate, member')
                          RecordsRequests = false }
                        (fun () -> (substituteType state) substitution typeId)

                let mutable member' = 0

                let cloneField field =
                    let fieldId, next =
                        TypeDefinitions.prepareMaterializedField draft field state.Context

                    if next <> state.Context then
                        state.Layers.Claim(IdentityClaim.ofField fieldId)

                    state.Context <- next
                    let type' = substituteMember member' field.Type
                    member' <- member' + 1

                    { field with
                        FieldId = fieldId
                        Type = type' }

                let fields = template.Fields |> List.map cloneField

                let cases =
                    template.Cases
                    |> List.map (fun case ->
                        let caseId, next = TypeDefinitions.prepareMaterializedCase draft case state.Context

                        if next <> state.Context then
                            state.Layers.Claim(IdentityClaim.ofCase caseId)

                        state.Context <- next

                        { case with
                            CaseId = caseId
                            Fields = case.Fields |> List.map cloneField })

                TypeDefinitions.publishMaterializedMappings draft

                DeclarationIndex.publishedMappings
                    state.SourceApplications
                    application.TypeId
                    application.FieldIds
                    application.CaseIds

                let materialized =
                    { template with
                        TypeId = application.TypeId
                        Kind =
                            match template.Kind with
                            | OpaqueType representation -> OpaqueType(substituteMember 0 representation)
                            | kind -> kind
                        Fields = fields
                        Cases = cases }

                // Publishing the definition belongs to the entry, so a replay publishes it exactly
                // when it creates the materialization.
                TypeDefinitions.addApplication state.ApplicationDefinitions (application.TypeId, materialized)

                SemanticTypeCatalog.registerBorrowType
                    state.TypeCatalog
                    application.TypeId
                    (SemanticBorrowTypes.describe materialized)

                state.Layers.Close()

    and findDefinition (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        (if (DeclarationIndex.applicationsById state.SourceApplications).ContainsKey typeId then
             Ok None
         else
             (findNominalDefinition state bindInitializer) typeId)
        |> Result.bind (function
            | Some definition -> Ok(Some definition)
            | None ->
                match TypeDefinitions.tryApplication state.ApplicationDefinitions typeId with
                | true, definition -> Ok(Some definition)
                | _ ->
                    match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                    | true, application ->
                        let completion =
                            match application.Template with
                            | DeclaredTemplate header when state.Names.LocalTypeIds.Contains header ->
                                (completeNominal state bindInitializer) (
                                    (DeclarationIndex.templatesById state.SourceTemplates)[header]
                                )
                                |> Result.map ignore
                            | _ -> Ok()

                        completion
                        |> Result.map (fun () ->
                            (materializeApplication state) application

                            match TypeDefinitions.tryApplication state.ApplicationDefinitions typeId with
                            | true, definition -> Some definition
                            | _ -> None)
                    | _ ->
                        Seq.concat
                            [ (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
                              (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
                              (SemanticTypeCatalog.aggregateDefinitions state.TypeCatalog)
                              state.SyntheticTypes ]
                        |> Seq.tryFind (fun definition -> definition.TypeId = typeId)
                        |> Option.orElseWith (fun () ->
                            match DeclarationContracts.tryErased state.BoundaryContracts typeId with
                            | true, draft -> Some(DeclarationContracts.definitionForErased draft)
                            | _ -> None)
                        |> Ok)

    and isRepresentedType (state: State) typeId =
        TypeDefinitions.hasNominalRepresentation
            state.Names.LocalTypeIds
            state.ImportedDefinitionsById
            state.TypeDefinitions
            (DeclarationIndex.applicationsById state.SourceApplications)
            typeId
        || DeclarationContracts.hasErased state.BoundaryContracts typeId
        || TypeDefinitions.hasStructuralRepresentation
            (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
            (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
            (SemanticTypeCatalog.aggregateDefinitions state.TypeCatalog)
            typeId

    // A type parameter outside every MustDrop scope has no obligation here: the call check
    // admits only arguments without one (decision BF-G3).
    and isMustDrop (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        (isMustDropUnder state bindInitializer) (fun _ -> false) typeId

    // The type parameters a constraint scope permits to carry a cleanup obligation (decision
    // BF-G3): its `requires T: MustDrop` subjects; the type parameters an interface fixes for
    // its own scope (ruling A: Self, the interface parameters and the associated slots of a
    // default template, which the conformance supplies); and the associated types of either
    // (ruling B: `I.Item` of a bounded `I`). Inside the scope they are MustDrop roots.
    and mustDropScope (state: State) (constraints: SemanticConstraint seq) =
        let subjects = GenericBounds.mustDropSubjects constraints

        (projectedFrom state) (fun typeId ->
            subjects.Contains typeId
            || InterfaceBinding.isOwnerTypeId state.InterfaceCompletions typeId)

    // Whether a type is one of `roots` or an associated type projected from one (`T.Item`,
    // `T.Item.Error`).
    and projectedFrom (state: State) (roots: TypeId -> bool) =
        let applications = DeclarationIndex.applicationsById state.SourceApplications

        let rec projected typeId =
            roots typeId
            || (match applications.TryGetValue typeId with
                | true,
                  { Template = AssociatedTemplate _
                    Arguments = subject :: _ } -> projected subject
                | _ -> false)

        projected

    // MustDrop where the type parameters `inScope` admits (see `mustDropScope`) are MustDrop
    // roots and every other one has none.
    and isMustDropUnder
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (inScope: TypeId -> bool)
        typeId
        =
        OwnershipObligations.requiresCleanup
            UnknownHasNoCleanup
            (OwnershipObligations.isCopyScalar state.Builtins)
            (fun typeId ->
                match SemanticTypeCatalog.tryFixedArray state.TypeCatalog typeId with
                | _ when inScope typeId -> Some OwnershipObligations.mustDropParameterShape
                | Some array -> Some(OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                | None ->
                    (match (findDefinition state bindInitializer) typeId with
                     | Ok definition -> definition
                     | Error problems ->
                         state.Errors.AddRange problems
                         None)
                    |> Option.map OwnershipObligations.semanticCleanupShape)
            typeId

    and crossingFacts (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        // The crossing memo and its cumulative edge/work gates are package-wide and unkeyed,
        // so a body that consults them cannot be replayed in a later request or merged from
        // a private worker snapshot (its hits and its work depend on what earlier bodies
        // cached). It binds fresh through the same owner instead.
        state.Layers.RefuseReplay "type crossing"

        Concurrency.queryCrossingFacts
            state.CrossingState
            (TypeDefinitions.crossingBuiltin state.Builtins)
            (fun typeId ->
                (findDefinition state bindInitializer) typeId
                |> Result.map (
                    TypeDefinitions.crossingShape (SemanticTypeCatalog.fixedArrays state.TypeCatalog) typeId
                ))
            typeId
        |> function
            | Ok facts -> facts
            | Error problems ->
                state.Errors.AddRange problems
                Set.empty

    and requireFfiValue (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        FfiBinding.requireValue
            state.Builtins
            (fun typeId ->
                match (findDefinition state bindInitializer) typeId with
                | Ok definition -> definition
                | Error problems ->
                    state.Errors.AddRange problems
                    None)
            (fun typeId ->
                (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                |> Seq.tryFind (fun array -> array.TypeId = typeId))
            typeId

    and completeExtern
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: FunctionHeader)
        =
        match FunctionSignatures.beginExtern state.ExternCompletions state.Tree header with
        | Some result -> result
        | None ->
            try
                (bindExternDeclaration state bindInitializer) header
                |> FunctionSignatures.finishExtern state.ExternCompletions header.FunctionId
            finally
                FunctionSignatures.leaveExtern state.ExternCompletions header.FunctionId

    and findFfiFunction (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) functionId =
        match
            state.Imports.Functions
            |> List.tryFind (fun function' -> function'.FunctionId = functionId)
        with
        | Some function' -> Some function'
        | None ->
            state.FunctionDeclarations
            |> Seq.tryFind (fun declaration ->
                declaration.FunctionId = functionId
                && (declaration.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "extern")))
            |> Option.bind (fun declaration ->
                match
                    (completeSignature state bindInitializer) declaration
                    |> Result.bind (completeExtern state bindInitializer)
                with
                | Ok function' -> Some function'
                | Error problems ->
                    state.Errors.AddRange problems
                    None)

    and bindExternDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (header: FunctionHeader)
        =
        let firstProblem = state.Errors.Count

        let declaring = header.Syntax.Range

        DeclarationContracts.externHeaderProblems state.Tree (state.ModuleLinkAt declaring) header
        |> state.Errors.AddRange

        for index, parameterType in header.ParameterTypes |> List.indexed do
            let result = (requireFfiValue state bindInitializer) parameterType

            DeclarationContracts.externParameterProblem state.Tree header index result
            |> Option.iter state.Errors.Add

        let result = (requireFfiValue state bindInitializer) header.ResultType

        DeclarationContracts.externResultProblem state.Tree header result
        |> Option.iter state.Errors.Add

        DeclarationContracts.externConventionProblem state.Tree header
        |> Option.iter state.Errors.Add

        let bound =
            FunctionSignatures.externHeader
                (state.ModuleAt declaring)
                (state.ModuleLinkAt declaring)
                (state.RawFfiAuthorizedAt declaring)
                header

        if state.Errors.Count = firstProblem then
            Ok bound
        else
            let problems = state.Errors |> Seq.skip firstProblem |> Seq.toList
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
            Error problems

    and containsCompletedType
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        needle
        typeId
        =
        // The containment memo and its cumulative work budget are package-wide and unkeyed, so
        // a body that consults them cannot be replayed in a later request (its hits and its work
        // depend on what earlier bodies cached).
        state.Layers.RefuseReplay "type containment"

        match TypeDefinitions.tryContainment state.TypeContainment needle typeId with
        | true, result -> result
        | _ ->
            let firstProblem = state.Errors.Count

            let result, completed =
                SemanticTypeGraph.containsWithWork
                    (fun () -> TypeDefinitions.tickContainment state.TypeContainment)
                    (fun current ->
                        match TypeDefinitions.tryContainment state.TypeContainment needle current with
                        | true, result -> Some result
                        | _ -> None)
                    (fun current ->
                        let definition =
                            match (findDefinition state bindInitializer) current with
                            | Ok definition -> definition
                            | Error problems ->
                                state.Errors.AddRange problems
                                None

                        TypeDefinitions.completedChildren
                            (DeclarationIndex.applicationsById state.SourceApplications)
                            (SemanticTypeCatalog.fixedArrays state.TypeCatalog)
                            definition
                            current)
                    needle
                    typeId

            if state.Errors.Count = firstProblem then
                for current, value in completed do
                    TypeDefinitions.cacheContainment state.TypeContainment needle current value

            result

    and tryDeclarationDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        =
        match (findNominalDefinition state bindInitializer) typeId with
        | Error problems ->
            state.Errors.AddRange problems
            None
        | Ok definition ->
            definition
            |> Option.orElseWith (fun () ->
                Seq.concat
                    [ (SemanticTypeCatalog.foreignDefinitions state.TypeCatalog)
                      (SemanticTypeCatalog.callableDefinitions state.TypeCatalog)
                      (SemanticTypeCatalog.aggregateDefinitions state.TypeCatalog) ]
                |> Seq.tryFind (fun definition -> definition.TypeId = typeId))

    and tryObligationDefinition
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        typeId
        =
        (match TypeDefinitions.builtinObligation state.Builtins typeId with
         | TypeDefinitions.ObligationDefinition definition -> definition
         | TypeDefinitions.ObligationDeclaration requested -> (tryDeclarationDefinition state bindInitializer) requested)
        |> Option.orElseWith (fun () -> TypeDefinitions.tryStructuralObligation state.TypeCatalog typeId)
        |> Option.orElseWith (fun () ->
            match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true, application when (refusesGrowingApplication state) application -> None
            | true, application ->
                match TypeDefinitions.applicationObligation state.Builtins typeId application with
                | TypeDefinitions.ObligationDefinition definition -> definition
                | TypeDefinitions.ObligationDeclaration template ->
                    (tryDeclarationDefinition state bindInitializer) template
                    |> Option.map (fun templateDefinition ->
                        let substitution =
                            List.zip
                                ((DeclarationIndex.templatesById state.SourceTemplates)[template]).Parameters
                                application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        // The query demands what a materialization would, at the same
                        // member sites, so GR1 sees one demand chain (RS6).
                        let substitute member' memberType =
                            withApplicationDemand
                                state
                                { Parent = Some typeId
                                  Member = Some(template, member')
                                  RecordsRequests = false }
                                (fun () -> (substituteType state) substitution memberType)

                        let mutable member' = 0

                        let substituteField (field: SemanticField) =
                            let type' = substitute member' field.Type
                            member' <- member' + 1
                            { field with Type = type' }

                        let fields = templateDefinition.Fields |> List.map substituteField

                        let cases =
                            templateDefinition.Cases
                            |> List.map (fun case ->
                                { case with
                                    Fields = case.Fields |> List.map substituteField })

                        { templateDefinition with
                            TypeId = typeId
                            Kind =
                                match templateDefinition.Kind with
                                | OpaqueType representation -> OpaqueType(substitute 0 representation)
                                | kind -> kind
                            Fields = fields
                            Cases = cases })
            | _ -> None)

    and isAllocatorImplementation
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        visiting
        typeId
        =
        match DeclarationContracts.tryAllocatorResult state.Builtins visiting typeId with
        | Some result -> result
        | None ->
            (tryDeclarationDefinition state bindInitializer) typeId
            |> Option.bind DeclarationContracts.allocatorRepresentation
            |> Option.exists (fun representation ->
                (isAllocatorImplementation state bindInitializer) (Set.add typeId visiting) representation)

    // The structural Copy predicate (decision GC4): a builtin Copy scalar, a type parameter a
    // `requires T: Copy` in scope proves, or an aggregate of Copy members with no move-only,
    // must-drop or storage-owner root. Checked from signatures only; no body is consulted.
    and isStructurallyCopy
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (availableConstraints: SemanticConstraint list)
        typeId
        =
        OwnershipObligations.isDispositionCopy
            (GenericBounds.copyBounds availableConstraints)
            (OwnershipObligations.isCopyScalar state.Builtins)
            (fun typeId ->
                match SemanticTypeCatalog.tryFixedArray state.TypeCatalog typeId with
                | Some array -> Some(OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId)
                | None ->
                    (tryObligationDefinition state bindInitializer) typeId
                    |> Option.map OwnershipObligations.semanticCopyShape)
            typeId

    // The bounds a generic type declares (`struct Cell[T] requires T: Copy`), checked where a value
    // of one of its applications is constructed: every value of the application originates at a
    // literal, so a literal whose arguments satisfy the bounds is the one check a value needs.
    and typeApplicationBoundProblem
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (availableConstraints: SemanticConstraint list)
        (range: TextRange)
        typeId
        =
        let application =
            match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
            | true,
              { Template = DeclaredTemplate templateId
                Arguments = arguments } -> Some(templateId, arguments)
            | _ ->
                SemanticTypeCatalog.tryApplicationById state.TypeCatalog typeId
                |> Option.map (fun application -> application.TemplateTypeId, application.Arguments)

        match application with
        | Some(templateId, arguments) ->
            let bounds =
                match (tryDeclaredTemplate state) templateId with
                | Some header when state.Names.LocalTypeIds.Contains templateId ->
                    let substitution =
                        header.Parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    (resolveConstraints state bindInitializer) substitution header.Syntax.Constraints
                    |> Result.toOption
                    |> Option.map (fun constraints -> header.Parameters |> List.map _.TypeId, header.Name, constraints)
                | _ ->
                    state.Imports.TypeTemplates
                    |> List.tryFind (fun template -> template.Definition.TypeId = templateId)
                    |> Option.filter (fun template -> not template.Constraints.IsEmpty)
                    |> Option.map (fun template ->
                        template.Parameters |> List.map _.TypeId, template.Definition.Name, template.Constraints)

            match bounds with
            | Some(parameters, name, constraints) when parameters.Length = arguments.Length ->
                let bindings = List.zip parameters arguments |> Map.ofList

                constraints
                |> List.tryFind (fun constraint' ->
                    not (
                        (conformancePrerequisitesSatisfied state bindInitializer)
                            availableConstraints
                            bindings
                            [ constraint' ]
                    ))
                |> Option.map (fun constraint' ->
                    let bound =
                        match BuiltinPredicateIdentity.tryInterface constraint'.InterfaceId with
                        | Some predicate -> $"the structural bound '{BuiltinPredicateIdentity.name predicate}'"
                        | None ->
                            InterfaceBinding.tryName state.InterfaceCompletions constraint'.InterfaceId
                            |> Option.map (fun interfaceName -> $"interface constraint '{interfaceName}'")
                            |> Option.defaultValue "an interface constraint"

                    diagnostic "SEM095" state.Tree range $"type argument does not satisfy {bound} of '{name}'")
            | _ -> None
        | _ -> None

    and resolveTypeExpressionWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        expression
        =
        match expression with
        | NameExpression name ->
            (resolveNameWithConstraints state bindInitializer constraints) constantScope substitution name []
        | BracketExpression(NameExpression name, arguments, _) ->
            (resolveNameWithConstraints state bindInitializer constraints)
                constantScope
                substitution
                name
                (arguments |> List.map _.Tokens)
        // An associated type of a generic parameter (`C.Size`) names its substitution, as
        // the type syntax does (TypeSyntaxBinding.resolveAssociatedName; decision D11).
        | MemberExpression(NameExpression qualifier, Some associated, _) when
            Map.containsKey $"{qualifier.Text}.{associated.Text}" substitution
            ->
            Ok(Map.find $"{qualifier.Text}.{associated.Text}" substitution)
        | _ ->
            Error(
                diagnostic
                    "SEM079"
                    state.Tree
                    (expressionRange expression)
                    "bracket suffix is neither a generic application nor an index"
            )

    and findFunctionHeader
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (token: Token)
        =
        let name = token.Text
        admitModuleScope state name token.Range

        match Map.tryFind name (ModuleScope.at state.Scope state.FunctionDeclarationsByName token.Range) with
        | Some declaration ->
            match (completeSignature state bindInitializer) declaration with
            | Ok header -> Ok(Some header)
            | Error(problem :: _) -> Error problem
            | Error [] -> invalidOp "signature completion omitted its diagnostic"
        | None -> Ok(Map.tryFind name (ModuleScope.at state.Scope state.ImportedFunctionHeadersByName token.Range))

    and declaredOwnerId (state: State) owner =
        match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue owner with
        | true, { Template = DeclaredTemplate header } -> header
        | _ -> owner

    // Every inherent declaration of the owner (or its template) with that name and receiver
    // shape, completed.
    and findDeclaredOwnedHeaders
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        hasReceiver
        owner
        name
        =
        let ownerId = (declaredOwnerId state) owner

        MemberBinding.declaredOwnedHeaders ownerId hasReceiver name state.FunctionDeclarations
        |> List.fold
            (fun result declaration ->
                result
                |> Result.bind (fun headers ->
                    match (completeSignature state bindInitializer) declaration with
                    | Ok header -> Ok(header :: headers)
                    | Error(problem :: _) -> Error problem
                    | Error [] -> invalidOp "signature completion omitted its diagnostic"))
            (Ok [])
        |> Result.map List.rev

    // The member candidates of a call on the owner `owner` (decisions MR1-MR3), for a nominal or
    // builtin owner and an application of a generic type alike. Tier 1 is the owner's inherent
    // members: its own, compiler-generated ones and, for an application, its template's members
    // (applyOwnedMember instantiates the selected one). Tier 2 is one member per conformance the
    // owner has, local or imported, concrete-application or generic head: among the conformances
    // to one interface at one interface argument list, sealed specialization keeps the most
    // specific (a child over its parent) before candidates are counted. A conformance member is
    // accessible wherever its conformance is (package-wide in its package; a dependency projects
    // only its public conformances), whether or not the interface is nameable; an inherent member
    // keeps its own visibility. A conformance slot bound to an inherent member carries that
    // member's identity, and selection counts one identity once, as inherent when the inherent
    // member is accessible. A slot its interface default fulfils has no header: the interface
    // route binds it.
    and memberCandidates
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (constraints: SemanticConstraint list)
        hasReceiver
        owner
        (name: string)
        (range: TextRange)
        =
        let shaped (header: FunctionHeader) =
            header.Name = name && header.Syntax.Receiver.IsSome = hasReceiver

        let applications = DeclarationIndex.applicationsById state.SourceApplications

        // A member of the owner itself, or of the template `owner` applies (its owner arguments
        // infer from `owner`; a bare generic parameter is never an owner).
        let ownedBy (header: FunctionHeader) =
            match header.OwnerTypeId with
            | Some ownerId when ownerId = owner -> true
            | Some ownerId ->
                not header.GenericParameters.IsEmpty
                && not (
                    header.GenericParameters
                    |> List.exists (fun parameter -> parameter.TypeId = ownerId)
                )
                && (FunctionApplications.inferOwnerArguments state.Builtins applications header owner).IsSome
            | None -> false

        let identity (header: FunctionHeader) = $"function:{header.FunctionId}"

        // A member called directly, unless it belongs to another application of a template that
        // owner-argument inference cannot instantiate for `owner` (a head that binds a constant
        // parameter): such a member is reached through the interface route.
        let direct (header: FunctionHeader) =
            match header.OwnerTypeId with
            | Some ownerId when ownerId <> owner && applications.ContainsKey ownerId -> ownedBy header
            | _ -> true

        let visible (header: FunctionHeader) =
            ModuleScope.memberVisible
                state.Scope
                header.Syntax.Range
                (Visibility.ofKeyword header.Syntax.Visibility)
                range

        // An interface's name and members, local or imported.
        let interfaceOf interfaceId =
            match Map.tryFind interfaceId (InterfaceBinding.headers state.InterfaceCompletions) with
            | Some header ->
                (completeInterface state bindInitializer) header
                |> Result.toOption
                |> Option.map (fun value -> value.Name, value.Methods)
            | None ->
                Map.tryFind interfaceId (InterfaceBinding.definitions state.InterfaceCompletions)
                |> Option.map (fun value -> value.Name, value.Methods)
                |> Option.orElseWith (fun () ->
                    state.Imports.Interfaces
                    |> List.tryFind (fun value -> value.InterfaceId = interfaceId)
                    |> Option.map (fun value -> value.Name, value.Methods))

        // The interface's slot of that name and receiver shape, and how the candidate names it.
        let slotOf interfaceId (arguments: TypeId list) =
            interfaceOf interfaceId
            |> Option.bind (fun (interfaceName, methods: SemanticInterfaceMethod list) ->
                methods
                |> List.tryFind (fun method' -> method'.Name = name && method'.HasReceiver = hasReceiver)
                |> Option.map (fun method' ->
                    MemberBinding.ConformanceMember(interfaceName, arguments |> List.map (typeDisplay state)), method'))

        let inherent (header: FunctionHeader) accessible =
            MemberBinding.memberCandidate (Some header) MemberBinding.InherentMember (identity header) accessible

        let conformanceMember header source identity =
            MemberBinding.memberCandidate header source identity true

        let templateOf typeId =
            match applications.TryGetValue typeId with
            | true, application -> Some(SemanticTypeCatalog.templateId state.Builtins application.Template)
            | _ -> None

        let ownerTemplate = templateOf owner

        // The interface arguments of a conformance that applies to `owner` (its head matches the
        // owner and its prerequisites hold), with the head's parameters substituted.
        let appliedArguments
            target
            (parameters: SemanticGenericParameter list)
            conformanceConstraints
            interfaceId
            (arguments: TypeId list)
            =
            if parameters.IsEmpty then
                if target = owner then Some arguments else None
            elif
                // Heads of different templates never match; only a candidate head is unified.
                match templateOf target, ownerTemplate with
                | Some targetTemplate, Some template -> targetTemplate <> template
                | _ -> false
            then
                None
            else
                TypeNormalization.matchPattern state.TypeCatalog target [] interfaceId owner [] interfaceId parameters
                |> Option.filter (fun bindings ->
                    (conformancePrerequisitesSatisfied state bindInitializer)
                        constraints
                        bindings
                        conformanceConstraints)
                |> Option.map (fun bindings -> arguments |> List.map ((substituteType state) bindings))

        (findDeclaredOwnedHeaders state bindInitializer) hasReceiver owner name
        |> Result.map (fun completed ->
            let localInherent =
                completed
                |> List.filter (fun header -> header.ConformanceId.IsNone && shaped header && ownedBy header)
                |> List.map (fun header -> inherent header (visible header))

            // Compiler-generated members of the owner (collection cleanups, finite-scalar
            // conversions) are inherent and have no source visibility of their own.
            let declaredIds =
                localInherent |> List.choose _.Header |> List.map _.FunctionId |> Set.ofList

            let generated =
                Seq.append state.CollectionCleanupHeaders state.Headers
                |> Seq.filter (fun header ->
                    header.OwnerTypeId = Some owner
                    && shaped header
                    && header.ConformanceId.IsNone
                    && not (declaredIds.Contains header.FunctionId))
                |> Seq.distinctBy _.FunctionId
                |> Seq.map (fun header -> inherent header true)
                |> Seq.toList

            // Imported conformance members: an explicit member's header is projected with the
            // type (its owner recovered), so it is excluded from the imported inherent members.
            let importedHeader functionId =
                Seq.append state.ImportedHeaders state.ImportedTemplateHeaders
                |> Seq.tryFind (fun header -> header.FunctionId = functionId)

            let explicitImportedTargets =
                state.Imports.Conformances
                |> List.collect (fun conformance ->
                    conformance.MethodBindings
                    |> List.filter (fun binding -> binding.Kind = ExplicitFulfillment)
                    |> List.map _.Target)
                |> Set.ofList

            let importedInherent =
                Seq.append state.ImportedHeaders state.ImportedTemplateHeaders
                |> Seq.filter (fun header ->
                    shaped header
                    && header.ConformanceId.IsNone
                    && not (explicitImportedTargets.Contains header.FunctionId)
                    && ownedBy header)
                |> Seq.distinctBy _.FunctionId
                |> Seq.map (fun header -> inherent header true)
                |> Seq.toList

            // The inherent member a conformance slot is bound to when the conformance does not
            // declare the member itself (conformance fulfilment prefers it over a default).
            let boundInherent =
                match localInherent @ generated with
                | [ candidate ] -> candidate.Header
                | _ -> None

            // In a generic body the owner is open (`Crate[U]`): a specialized parent's member is
            // reached through the interface route, which dispatches on the instantiated owner, so
            // the child that specializes the parent for the instantiation (`Crate[i32]`) still
            // wins (decision MR8). The candidate is then the conformance's slot, not the member
            // it binds. A closed owner already selected its most specific conformance statically.
            // Only a generic head can be a specialized parent.
            let specializedParents =
                lazy
                    ((ConformanceDeclarations.drafts state.ConformanceDeclarations
                      |> Seq.choose (fun draft ->
                          match
                              ConformanceDeclarations.tryParent state.ConformanceDeclarations draft.ConformanceId
                          with
                          | true, parent -> parent
                          | _ -> None)
                      |> Set.ofSeq)
                     + (state.Imports.Conformances |> List.choose _.ParentConformanceId |> Set.ofList))

            let openOwner =
                lazy
                    (let parameters =
                        SemanticTypeCatalog.parameters state.TypeCatalog
                        |> Seq.map _.TypeId
                        |> Set.ofSeq

                     let rec isOpen visiting typeId =
                         parameters.Contains typeId
                         || (not (Set.contains typeId visiting)
                             && match applications.TryGetValue typeId with
                                | true, application ->
                                    application.Arguments |> List.exists (isOpen (Set.add typeId visiting))
                                | _ -> false)

                     isOpen Set.empty owner)

            let dispatched
                (parameters: SemanticGenericParameter list)
                conformanceId
                (candidate: MemberBinding.MemberCandidate)
                =
                if
                    not parameters.IsEmpty
                    && specializedParents.Value.Contains conformanceId
                    && openOwner.Value
                then
                    { candidate with
                        Header = None
                        Identity = $"conformance:{conformanceId}" }
                else
                    candidate

            // Each applying conformance: its identity, parent, interface, applied interface
            // arguments and member candidate.
            let localConformances =
                ConformanceDeclarations.drafts state.ConformanceDeclarations
                |> Seq.choose (fun draft ->
                    let interfaceId = draft.Interface.InterfaceId

                    appliedArguments
                        draft.TargetTypeId
                        draft.Parameters
                        draft.Constraints
                        interfaceId
                        draft.InterfaceArguments
                    |> Option.bind (fun arguments ->
                        slotOf interfaceId arguments
                        |> Option.map (fun (source, _) ->
                            let explicit =
                                state.Headers
                                |> Seq.tryFind (fun header ->
                                    header.ConformanceId = Some draft.ConformanceId && shaped header)

                            let parent =
                                match
                                    ConformanceDeclarations.tryParent
                                        state.ConformanceDeclarations
                                        draft.ConformanceId
                                with
                                | true, parent -> parent
                                | _ -> None

                            let candidate =
                                match explicit |> Option.orElse boundInherent with
                                | Some header when direct header ->
                                    conformanceMember (Some header) source (identity header)
                                | Some header -> conformanceMember None source (identity header)
                                | None -> conformanceMember None source $"conformance:{draft.ConformanceId}"

                            draft.ConformanceId,
                            parent,
                            interfaceId,
                            arguments,
                            dispatched draft.Parameters draft.ConformanceId candidate)))
                |> Seq.toList

            let importedConformances =
                state.Imports.Conformances
                |> List.choose (fun conformance ->
                    appliedArguments
                        conformance.TargetTypeId
                        conformance.Parameters
                        conformance.Constraints
                        conformance.InterfaceId
                        conformance.InterfaceArguments
                    |> Option.bind (fun arguments ->
                        slotOf conformance.InterfaceId arguments
                        |> Option.bind (fun (source, method') ->
                            conformance.MethodBindings
                            |> List.tryFind (fun binding -> binding.Slot = method'.FunctionId)
                            |> Option.map (fun binding ->
                                let candidate =
                                    match binding.Kind, importedHeader binding.Target with
                                    | DefaultFulfillment, _
                                    | _, None ->
                                        conformanceMember None source $"conformance:{conformance.ConformanceId}"
                                    | _, Some header when direct header ->
                                        conformanceMember (Some header) source (identity header)
                                    | _, Some header -> conformanceMember None source (identity header)

                                conformance.ConformanceId,
                                conformance.ParentConformanceId,
                                conformance.InterfaceId,
                                arguments,
                                dispatched conformance.Parameters conformance.ConformanceId candidate))))

            // Sealed specialization: among the conformances to one interface at one argument
            // list, the most specific one provides the member.
            let conformanceCandidates =
                localConformances @ importedConformances
                |> List.groupBy (fun (_, _, interfaceId, arguments, _) -> interfaceId, arguments)
                |> List.collect (fun (_, group) ->
                    let parents =
                        group
                        |> List.map (fun (conformanceId, parent, _, _, _) -> conformanceId, parent)
                        |> Map.ofList

                    let selected =
                        Specialization.selectMostSpecific
                            (fun conformanceId -> Map.tryFind conformanceId parents |> Option.flatten)
                            (group |> List.map (fun (conformanceId, _, _, _, _) -> conformanceId))

                    group
                    |> List.filter (fun (conformanceId, _, _, _, _) -> selected |> Option.forall ((=) conformanceId))
                    |> List.map (fun (_, _, _, _, candidate) -> candidate))

            conformanceCandidates @ localInherent @ generated @ importedInherent)

    and validateCleanupGroup
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        (values: FunctionHeader list)
        =
        let firstProblem = state.Errors.Count
        let draft = DeclarationContracts.prepareCleanupGroup state.Tree values

        for cleanup in values do
            let ownerAdmitted = owner |> Option.map (isMustDrop state bindInitializer)

            DeclarationContracts.finishCleanupMember draft state.Builtins.Unit cleanup ownerAdmitted

        let dependencyProblems =
            if state.Errors.Count > firstProblem then
                let captured = state.Errors |> Seq.skip firstProblem |> Seq.toArray
                state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)
                captured
            else
                [||]

        DeclarationContracts.finishCleanupGroup draft dependencyProblems

    and completeDeclaredCleanups
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        =
        let ownerId = (declaredOwnerId state) owner

        state.FunctionDeclarations
        |> Seq.filter (fun declaration ->
            (declaration.Owner |> Option.exists (fun header -> header.TypeId = ownerId))
            && (declaration.Syntax.Attributes
                |> List.exists (fun attribute -> attribute.Text = "cleanup")))
        |> Seq.fold
            (fun result declaration ->
                result
                |> Result.bind (fun completed ->
                    match (completeSignature state bindInitializer) declaration with
                    | Ok header -> Ok(header :: completed)
                    | Error(problem :: _) -> Error problem
                    | Error [] -> invalidOp "signature completion omitted its diagnostic"))
            (Ok [])
        |> Result.map List.rev
        |> Result.bind (fun completed ->
            let declaredOwner = completed |> List.tryHead |> Option.bind _.OwnerTypeId

            (validateCleanupGroup state bindInitializer) declaredOwner completed
            |> Result.mapError (function
                | problem :: _ -> problem
                | [] -> invalidOp "cleanup validation omitted its diagnostic")
            |> Result.map (fun () -> completed))

    and completeCollectionCleanup
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (definition: SemanticTypeDefinition)
        =
        if state.CollectionCleanupHeaders.Exists(fun header -> header.OwnerTypeId = Some definition.TypeId) then
            state.Layers.ReadDerived("cleanup", [ IdentityClaim.ofType definition.TypeId ])
        else
            let firstProblem = state.Errors.Count

            let selected =
                match StorageBinding.collectionCleanupDemand definition with
                | StorageBinding.NoCollectionCleanup -> None
                | StorageBinding.ReferenceCleanup operation -> Some(operation, "Release")
                | StorageBinding.PayloadCleanup(payload, operation) ->
                    if (isMustDrop state bindInitializer) payload then
                        Some(operation, "DischargeRemaining")
                    else
                        None
                | StorageBinding.IteratorCleanup representation ->
                    match (findDefinition state bindInitializer) representation with
                    | Error problems ->
                        state.Errors.AddRange problems
                        None
                    | Ok definition ->
                        StorageBinding.iteratorCleanupPayload definition
                        |> Option.bind (fun payload ->
                            if (isMustDrop state bindInitializer) payload then
                                Some(BoundSmallListDischargeRemaining, "DischargeRemaining")
                            else
                                None)

            match selected with
            | Some(operation, cleanupName) when state.Errors.Count = firstProblem ->
                let functionId, next = SemanticContext.addFunction state.Context
                state.Context <- next
                let bodyId, next = SemanticContext.addBody state.Context
                state.Context <- next
                let ownerLocal, next = SemanticContext.addLocal state.Context
                state.Context <- next
                let returnLocal, next = SemanticContext.addLocal state.Context
                state.Context <- next

                // One keyed entry, closed after its header and function are published.
                state.Layers.Open(DerivedKey("cleanup", [ IdentityClaim.ofType definition.TypeId ]))

                for claim in
                    [ IdentityClaim.ofFunction functionId
                      IdentityClaim.ofBody bodyId
                      IdentityClaim.ofLocal ownerLocal
                      IdentityClaim.ofLocal returnLocal ] do
                    state.Layers.Claim claim

                let header, function' =
                    StorageBinding.collectionCleanup
                        state.Builtins.Unit
                        definition
                        operation
                        cleanupName
                        functionId
                        bodyId
                        ownerLocal
                        returnLocal

                state.CollectionCleanupHeaders.Add header
                state.CollectionCleanupFunctions.Add function'
                state.Layers.Close()
            | _ -> ()

    and findOwnedFunctionCandidates
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        hasReceiver
        owner
        name
        =
        (findDeclaredOwnedHeaders state bindInitializer) hasReceiver owner name
        |> Result.map (fun declared ->
            Seq.concat
                [ declared :> seq<FunctionHeader>
                  state.Headers :> seq<FunctionHeader>
                  state.CollectionCleanupHeaders :> seq<FunctionHeader>
                  state.ImportedHeaders :> seq<FunctionHeader>
                  state.ImportedTemplateHeaders :> seq<FunctionHeader> ]
            |> MemberBinding.availableOwnedCandidates hasReceiver name)

    and retainedCallbackFinishHeaders
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        ()
        =
        state.FunctionDeclarations
        |> Seq.filter (fun declaration ->
            (declarationTrustedPrimitive state) declaration = Some TrustedRetainedCallbackFinish)
        |> Seq.fold
            (fun result declaration ->
                result
                |> Result.bind (fun completed ->
                    match (completeSignature state bindInitializer) declaration with
                    | Ok header -> Ok(header :: completed)
                    | Error(problem :: _) -> Error problem
                    | Error [] -> invalidOp "signature completion omitted its diagnostic"))
            (Ok [])
        |> Result.map (fun completed ->
            Seq.concat
                [ List.rev completed :> seq<FunctionHeader>
                  state.Headers :> seq<FunctionHeader>
                  state.CollectionCleanupHeaders :> seq<FunctionHeader>
                  state.ImportedTemplateHeaders :> seq<FunctionHeader>
                  state.ImportedHeaders :> seq<FunctionHeader> ]
            |> MemberBinding.retainedCallbackFinishCandidates)

    and typeObligationFree (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        OwnershipObligations.classifyType
            (SemanticTypeCatalog.parameters state.TypeCatalog
             |> Seq.map _.TypeId
             |> Set.ofSeq)
            (tryObligationDefinition state bindInitializer)
            typeId
        |> OwnershipObligations.isNoopSafe

    // CE5's value proof over the environment classifier (CE4). The default-noop evidence
    // carries no MustDrop scope, so every type parameter fails closed as a MustDrop root.
    and expressionObligationFree
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        expression
        =
        let parameters =
            SemanticTypeCatalog.parameters state.TypeCatalog
            |> Seq.map _.TypeId
            |> Set.ofSeq

        OwnershipObligations.expressionObligationFree
            (OwnershipObligations.environmentCaptureObligation
                (OwnershipObligations.isCopyScalar state.Builtins)
                (fun typeId ->
                    if parameters.Contains typeId then
                        Some OwnershipObligations.mustDropParameterShape
                    else
                        match SemanticTypeCatalog.tryFixedArray state.TypeCatalog typeId with
                        | Some array ->
                            Some(OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                        | None ->
                            (tryObligationDefinition state bindInitializer) typeId
                            |> Option.map OwnershipObligations.semanticCleanupShape))
            expression

    and scopedCarrier (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        (tryObligationDefinition state bindInitializer) typeId
        |> Option.exists (fun definition ->
            definition.MoveOnlyRoot && definition.MustDropRoot && definition.NoSuspendRoot)

    and scopedCallable (state: State) (bindInitializer: InitializerRequest -> InitializerBindingResult) typeId =
        let pending = Stack<TypeId>()
        let visited = HashSet<TypeId>()
        let mutable found = false
        pending.Push typeId

        while not found && pending.Count > 0 do
            let current = pending.Pop()

            if visited.Add current then
                let scoped, children =
                    (tryObligationDefinition state bindInitializer) current
                    |> DeclarationContracts.scopedCallableShape

                found <- scoped
                children |> List.iter (fun field -> pending.Push field.Type)

        found

    and inferOwnerArguments (state: State) (candidate: FunctionHeader) actualOwner =
        FunctionApplications.inferOwnerArguments
            state.Builtins
            (DeclarationIndex.applicationsById state.SourceApplications)
            candidate
            actualOwner

    and appliedHeader (state: State) (template: FunctionHeader) arguments functionId bodyId =
        let substitution = FunctionApplications.appliedSubstitution template arguments
        let normalize = (substituteType state) substitution
        let ownerType = template.OwnerTypeId |> Option.map normalize

        let constraints =
            template.Constraints
            |> List.map (fun value ->
                { value with
                    Subject = normalize value.Subject
                    Arguments = value.Arguments |> List.map normalize })

        let parameterTypes = template.ParameterTypes |> List.map normalize
        let resultType = normalize template.ResultType
        let failureType = template.FailureType |> Option.map normalize

        FunctionApplications.finishAppliedHeader
            template
            functionId
            bodyId
            ownerType
            constraints
            parameterTypes
            resultType
            failureType

    and requestInterfaceFunctionApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        anchor
        (method': SemanticInterfaceMethod)
        arguments
        =
        FunctionApplications.prepareInterfaceApplication state.Tree state.TypeCatalog anchor method' arguments
        |> Result.bind (fun substitution ->
            let resultType = (substituteType state) substitution method'.ResultType

            if (scopedCallable state bindInitializer) resultType then
                let message = "scoped callable cannot escape through a function result"

                Error(
                    match anchor with
                    | Some range -> diagnostic "SEM299" state.Tree range message
                    | None -> packageDiagnostic "SEM299" message
                )
            else
                // A new application is one keyed entry that owns its registration writes.
                let fresh =
                    not (FunctionApplications.hasInterface state.FunctionApplications method'.FunctionId arguments)

                if fresh then
                    state.Layers.Open(
                        DerivedKey(
                            "interface-application",
                            IdentityClaim.ofFunction method'.FunctionId
                            :: (arguments |> List.map IdentityClaim.ofType)
                        )
                    )

                let functionId, next =
                    FunctionApplications.requestInterface
                        state.FunctionApplications
                        method'.FunctionId
                        arguments
                        state.Context

                if fresh then
                    state.Layers.Claim(IdentityClaim.ofFunction functionId)

                    state.Layers.Claim
                        { Domain = BodyDomain
                          Value = SemanticContext.next BodyDomain next - 1 }

                    state.Layers.Close()
                else
                    state.Layers.Read(IdentityClaim.ofFunction functionId)

                state.Context <- next
                Ok functionId)

    and expandInterfaceConstraints (state: State) constraints =
        TypeNormalization.expandConstraints state.Normalization state.Context constraints
        |> (finishNormalization state)

    // A conformance's prerequisites hold for one match when every constraint row holds for the
    // matched arguments; `isCopy` answers the structural Copy predicate (decision GC4).
    and conformancePrerequisitesSatisfiedWith
        (state: State)
        (isCopy: SemanticConstraint list -> TypeId -> bool)
        (availableConstraints: SemanticConstraint list)
        (bindings: Map<TypeId, TypeId>)
        (constraints: SemanticConstraint list)
        =
        constraints
        |> List.forall (fun (constraint': SemanticConstraint) ->
            let subject = (substituteType state) bindings constraint'.Subject

            let arguments = constraint'.Arguments |> List.map ((substituteType state) bindings)

            hasNominalConformanceWith state isCopy availableConstraints subject constraint'.InterfaceId arguments)

    and conformancePrerequisitesSatisfied
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        =
        conformancePrerequisitesSatisfiedWith state (isStructurallyCopy state bindInitializer)

    and fromInterfaceId (state: State) =
        InterfaceBinding.definitions state.InterfaceCompletions
        |> Map.tryPick (fun interfaceId definition ->
            if definition.Name = "From" && definition.Parameters.Length = 1 then
                Some interfaceId
            else
                None)

    // Identity and empty Never sources are eligible From facts. They must not
    // require a synthetic conformance; explicit From remains one nominal edge.
    // Map's omitted Error is Never: From[Never]. Available expanded constraints
    // still prove Strong → Gate; imported numeric From remains a nominal edge.
    and fromConstraintHolds (state: State) subject interfaceId interfaceArguments =
        match fromInterfaceId state, interfaceArguments, Map.tryFind NeverType state.Names.AuthenticatedTypes with
        | Some fromId, [ source ], neverType when interfaceId = fromId -> subject = source || neverType = Some source
        | _ -> false

    and hasNominalConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        subject
        interfaceId
        interfaceArguments
        =
        hasNominalConformanceWith
            state
            (isStructurallyCopy state bindInitializer)
            availableConstraints
            subject
            interfaceId
            interfaceArguments

    // Whether `subject` satisfies one constraint row: a structural predicate row by the shape
    // of the subject, an interface row by an available constraint or a matching conformance
    // whose own prerequisites hold.
    and hasNominalConformanceWith
        (state: State)
        (isCopy: SemanticConstraint list -> TypeId -> bool)
        availableConstraints
        subject
        interfaceId
        interfaceArguments
        =
        let availableConstraints = expandInterfaceConstraints state availableConstraints

        match BuiltinPredicateIdentity.tryInterface interfaceId with
        | Some BuiltinPredicateIdentity.Copy -> interfaceArguments.IsEmpty && isCopy availableConstraints subject
        // A permission (decision BF-G3): every argument satisfies it.
        | Some BuiltinPredicateIdentity.MustDrop -> interfaceArguments.IsEmpty
        | None ->
            fromConstraintHolds state subject interfaceId interfaceArguments
            || (availableConstraints
                |> List.exists (fun (available: SemanticConstraint) ->
                    available.Subject = subject
                    && available.InterfaceId = interfaceId
                    && available.Arguments = interfaceArguments))
            || not (
                Seq.isEmpty (
                    (matchingConformances state isCopy availableConstraints) subject interfaceId interfaceArguments
                )
            )

    // The conformances (declared here or imported) that satisfy one interface row for `subject`
    // and whose own prerequisites hold, lazily, as (parameters, prerequisites, bindings of the
    // match): the one matcher of nominal conformance evidence.
    and matchingConformances
        (state: State)
        (isCopy: SemanticConstraint list -> TypeId -> bool)
        availableConstraints
        subject
        interfaceId
        interfaceArguments
        =
        let applies target targetArguments candidateInterfaceId parameters prerequisites =
            TypeNormalization.matchPattern
                state.TypeCatalog
                target
                targetArguments
                candidateInterfaceId
                subject
                interfaceArguments
                interfaceId
                parameters
            |> Option.filter (fun bindings ->
                (conformancePrerequisitesSatisfiedWith state isCopy) availableConstraints bindings prerequisites)
            |> Option.map (fun bindings -> parameters, prerequisites, bindings)

        Seq.append
            (ConformanceDeclarations.drafts state.ConformanceDeclarations
             |> Seq.choose (fun conformance ->
                 applies
                     conformance.TargetTypeId
                     conformance.InterfaceArguments
                     conformance.Interface.InterfaceId
                     conformance.Parameters
                     conformance.Constraints))
            (state.Imports.Conformances
             |> Seq.choose (fun conformance ->
                 applies
                     conformance.TargetTypeId
                     conformance.InterfaceArguments
                     conformance.InterfaceId
                     conformance.Parameters
                     conformance.Constraints))

    and findFunctionHeaderById (state: State) functionId =
        Seq.concat
            [ state.Headers :> seq<FunctionHeader>
              state.ImportedTemplateHeaders :> seq<FunctionHeader>
              state.ImportedHeaders :> seq<FunctionHeader>
              state.CollectionCleanupHeaders :> seq<FunctionHeader>
              FunctionApplications.headers state.FunctionApplications ]
        |> Seq.tryFind (fun header -> header.FunctionId = functionId)

    // Generic adapter methods stay templates until the call site. A concrete
    // Cursor.Map uses the conformance target when it overrides; otherwise the
    // default body. I: Iterator is enough when no nominal draft exists.
    // Example: Cursor.Map infers Self from the receiver; its Error is the
    // normalized set I.Error | CallbackError, never an expected result.
    and findInterfaceDefaultHeader
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (availableConstraints: SemanticConstraint list)
        (subjectType: TypeId)
        (name: Token)
        =
        let matches =
            InterfaceBinding.definitions state.InterfaceCompletions
            |> Map.toList
            |> List.choose (fun (interfaceId, interface') ->
                if not interface'.Parameters.IsEmpty then
                    None
                else
                    interface'.Methods
                    |> List.tryFind (fun method' ->
                        method'.Name = name.Text
                        && method'.HasReceiver
                        && not method'.GenericParameters.IsEmpty)
                    |> Option.bind (fun method' ->
                        let constrained =
                            availableConstraints
                            |> List.exists (fun (constraint': SemanticConstraint) ->
                                constraint'.Subject = subjectType
                                && constraint'.InterfaceId = interfaceId
                                && constraint'.Arguments.IsEmpty)

                        if
                            not (
                                constrained
                                || hasNominalConformance
                                    state
                                    bindInitializer
                                    availableConstraints
                                    subjectType
                                    interfaceId
                                    []
                            )
                        then
                            None
                        else
                            let fulfillment =
                                Seq.append
                                    (ConformanceDeclarations.completed state.ConformanceDeclarations)
                                    state.Imports.Conformances
                                |> Seq.tryPick (fun (conformance: SemanticConformance) ->
                                    TypeNormalization.matchPattern
                                        state.TypeCatalog
                                        conformance.TargetTypeId
                                        conformance.InterfaceArguments
                                        conformance.InterfaceId
                                        subjectType
                                        []
                                        interfaceId
                                        conformance.Parameters
                                    |> Option.bind (fun _ ->
                                        conformance.MethodBindings
                                        |> List.tryFind (fun binding -> binding.Slot = method'.FunctionId)
                                        |> Option.bind (fun binding -> findFunctionHeaderById state binding.Target)
                                        |> Option.filter (fun header -> not header.GenericParameters.IsEmpty)))

                            let header =
                                fulfillment
                                |> Option.orElseWith (fun () ->
                                    method'.DefaultImplementation |> Option.bind (findFunctionHeaderById state))

                            header |> Option.map (fun header -> header, method'.GenericParameters)))

        match matches |> List.distinctBy (fun (header, _) -> header.FunctionId) with
        | [ candidate ] -> Ok(Some candidate)
        | [] -> Ok None
        | _ ->
            Error(diagnostic "SEM106" state.Tree name.Range $"constrained interface method '{name.Text}' is ambiguous")

    // Self and associated slots are the finite prefix, so Counter.Map
    // substitutes Item before `|value| value + 1` is typed. Imported default
    // headers must keep Self.Item/Self.Error distinct from method Item/Error;
    // match method slots by type identity rather than suffix position.
    and defaultOwnerArguments
        (state: State)
        (template: FunctionHeader)
        (methodParameters: SemanticGenericParameter list)
        (receiverType: TypeId)
        (methodExplicit: TypeId option list)
        =
        template.GenericParameters
        |> List.mapi (fun index parameter ->
            match
                methodParameters
                |> List.tryFindIndex (fun methodParameter -> methodParameter.TypeId = parameter.TypeId)
            with
            | Some methodIndex -> methodExplicit[methodIndex]
            | None when parameter.Name = "Self" -> Some receiverType
            | None when index = 0 && template.HasReceiver -> Some receiverType
            | None when parameter.Kind = ConcreteTypeKind ->
                Some((requestApplicationCore state) (AssociatedTemplate parameter.TypeId) [ receiverType ])
            | None -> None)

    and ensureDefaultNoopConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        interfaceId
        arguments
        (payloadEvidence: BoundExpression list)
        =
        // CE5: an unmarked callable payload is obligation-free by its type contract, for
        // one-shot boundaries and slots alike; a `must_drop` one needs the value proof at a
        // one-shot boundary (no evidence for a slot).
        let payloadAdmitted =
            match arguments with
            | [ payload ] ->
                match (tryObligationDefinition state bindInitializer) payload with
                | Some { Kind = CallableType contract } when not contract.MustDrop -> true
                | Some { Kind = CallableType _ } ->
                    not payloadEvidence.IsEmpty
                    && (payloadEvidence |> List.forall (expressionObligationFree state bindInitializer))
                | _ -> (typeObligationFree state bindInitializer) payload
            | _ -> false

        let admitted, next =
            ConformanceDeclarations.admitDefault
                state.ConformanceDeclarations
                state.Normalization
                state.Builtins
                (InterfaceBinding.definitions state.InterfaceCompletions)
                state.Imports.Conformances
                interfaceId
                arguments
                payloadAdmitted
                state.Context

        // A default-noop conformance admitted in a body is one shared keyed entry.
        let subjects =
            IdentityClaim.ofInterface interfaceId
            :: (arguments |> List.map IdentityClaim.ofType)

        if next <> state.Context then
            state.Layers.Created(
                DerivedKey("default-noop", subjects),
                [ { Domain = ConformanceDomain
                    Value = SemanticContext.next ConformanceDomain next - 1 } ]
            )
        elif admitted then
            state.Layers.ReadDerived("default-noop", subjects)

        state.Context <- next
        admitted

    // The ordinary admission of explicit or solved generic arguments against a
    // template's parameters and constraints: arity, kinds, allocator arguments,
    // default-noop evidence and every bound under the caller's constraints.
    // Function applications and interface-method slot applications share it.
    // `useRange` is the call that requests the application; an unsatisfied bound is reported
    // there when the request comes from a call, else at the template.
    and validateGenericArguments
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (useRange: TextRange option)
        availableConstraints
        (template: FunctionHeader)
        arguments
        =
        let availableConstraints = (expandInterfaceConstraints state) availableConstraints

        let kindMismatch =
            FunctionApplications.kindMismatch state.TypeCatalog template.GenericParameters arguments

        let allocatorArgumentsAdmitted =
            template.GenericParameters.Length = arguments.Length
            && (List.zip template.GenericParameters arguments
                |> List.forall (fun (parameter, argument) ->
                    not ((isAllocatorImplementation state bindInitializer) Set.empty argument)
                    || FunctionApplications.allowsAllocatorArgument template parameter))

        let preparedArguments =
            if template.GenericParameters.Length <> arguments.Length then
                Error(
                    diagnostic
                        "SEM076"
                        state.Tree
                        template.Syntax.Range
                        $"function '{template.Name}' expects {template.GenericParameters.Length} generic arguments, found {arguments.Length}"
                )
            else
                match FunctionApplications.kindProblem state.Tree state.TypeCatalog template kindMismatch with
                | Some problem -> Error problem
                | None ->
                    let hasAllocator =
                        arguments
                        |> List.exists ((isAllocatorImplementation state bindInitializer) Set.empty)

                    FunctionApplications.prepareSourceArguments
                        state.Tree
                        template
                        arguments
                        hasAllocator
                        allocatorArgumentsAdmitted

        match preparedArguments with
        | Error problem -> Error problem
        | Ok substitution ->
            let invalidDefaultNoop =
                template.Constraints
                |> List.tryFind (fun constraint' ->
                    let subject = (substituteType state) substitution constraint'.Subject

                    if
                        FunctionApplications.isDefaultNoopSubject
                            state.InterfaceCompletions
                            state.Builtins
                            subject
                            constraint'.InterfaceId

                    then
                        let interfaceArguments =
                            constraint'.Arguments |> List.map ((substituteType state) substitution)

                        state.DefaultNoopEvidence.IsSome
                        && not (
                            (ensureDefaultNoopConformance state bindInitializer)
                                constraint'.InterfaceId
                                interfaceArguments
                                (FunctionApplications.defaultNoopPayloadEvidence
                                    template
                                    state.DefaultNoopEvidence
                                    constraint')
                        )
                    else
                        false)

            match invalidDefaultNoop with
            | Some _ -> Error(FunctionApplications.missingDefaultNoopProblem state.Tree template)
            | None ->
                match (firstUnsatisfiedConstraint state bindInitializer) availableConstraints template substitution with
                | Some(constraint': SemanticConstraint) ->
                    let subject = (substituteType state) substitution constraint'.Subject

                    let defaultNoopMissing =
                        FunctionApplications.isDefaultNoopSubject
                            state.InterfaceCompletions
                            state.Builtins
                            subject
                            constraint'.InterfaceId


                    // The requirement with the call's type arguments substituted, and the
                    // arguments themselves (DIAG-003 item 18): `requires u64: From[T]` with
                    // T = i32 reads `u64: From[i32]`.
                    let display = typeDisplay state

                    let requirement =
                        let interfaceArguments =
                            constraint'.Arguments
                            |> List.map ((substituteType state) substitution >> display)

                        let name =
                            InterfaceBinding.tryName state.InterfaceCompletions constraint'.InterfaceId
                            |> Option.defaultValue "an interface"

                        let applied =
                            if interfaceArguments.IsEmpty then
                                name
                            else
                                name + "[" + String.concat ", " interfaceArguments + "]"

                        let chosen =
                            List.zip template.GenericParameters arguments
                            |> List.map (fun (parameter, argument) -> $"{parameter.Name} = {display argument}")
                            |> String.concat ", "

                        $"'{display subject}: {applied}'"
                        + (if chosen = "" then "" else $" with {chosen}")

                    Error(
                        FunctionApplications.constraintProblem
                            state.Tree
                            template
                            useRange
                            state.InterfaceCompletions
                            constraint'.InterfaceId
                            defaultNoopMissing
                            requirement
                    )
                | None ->
                    match
                        (unpermittedObligationArgument state bindInitializer)
                            availableConstraints
                            template
                            useRange
                            substitution
                            arguments
                    with
                    | Some problem -> Error problem
                    | None -> Ok substitution

    // The first constraint row of `template` that the substituted arguments do not satisfy
    // under the caller's constraints: default-noop evidence, the allocator protocol, or nominal
    // conformance.
    and firstUnsatisfiedConstraint
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        (template: FunctionHeader)
        substitution
        =
        template.Constraints
        |> List.tryFind (fun (constraint': SemanticConstraint) ->
            let subject = (substituteType state) substitution constraint'.Subject

            let interfaceArguments =
                constraint'.Arguments |> List.map ((substituteType state) substitution)

            let defaultNoopWitness =
                FunctionApplications.isDefaultNoopSubject
                    state.InterfaceCompletions
                    state.Builtins
                    subject
                    constraint'.InterfaceId

            let nominallySatisfied =
                if defaultNoopWitness then
                    state.DefaultNoopEvidence.IsNone
                    || (ensureDefaultNoopConformance state bindInitializer)
                        constraint'.InterfaceId
                        interfaceArguments
                        (FunctionApplications.defaultNoopPayloadEvidence template state.DefaultNoopEvidence constraint')
                else
                    (hasNominalConformance state bindInitializer)
                        availableConstraints
                        subject
                        constraint'.InterfaceId
                        interfaceArguments

            let allocatorSatisfied =
                constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                && (isAllocatorImplementation state bindInitializer) Set.empty subject
                && interfaceArguments.IsEmpty

            not (
                FunctionApplications.constraintSatisfied
                    availableConstraints
                    subject
                    constraint'.InterfaceId
                    interfaceArguments
                    allocatorSatisfied
                    nominallySatisfied
            ))

    // The obligation check of one application (decision BF-G3), read from signatures only: a
    // generic parameter outside the template's MustDrop scope whose argument carries a cleanup
    // obligation, then a parametric conformance that one of the template's constraint rows
    // selects whose binding carries one. Both are reported at this call, where the types are
    // chosen, never inside a conformance's methods (BA12). The caller's own MustDrop scope
    // carries an obligation.
    and unpermittedObligationArgument
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        (template: FunctionHeader)
        useRange
        substitution
        arguments
        =
        // A substituted available row whose subject is concrete (`i32: MustDrop`
        // after `Item = i32`) permits nothing: that type keeps its exact cleanup
        // shape and must not become an assumed-obligation MustDrop root.
        let concrete typeId =
            OwnershipObligations.isCopyScalar state.Builtins typeId
            || (SemanticTypeCatalog.tryFixedArray state.TypeCatalog typeId).IsSome
            || (SemanticTypeCatalog.tryTuple state.TypeCatalog typeId).IsSome
            || (SemanticTypeCatalog.tryCallable state.TypeCatalog typeId).IsSome
            || (match (findDefinition state bindInitializer) typeId with
                | Ok(Some _) -> true
                | _ -> false)

        let permittingConstraints =
            availableConstraints
            |> Seq.filter (fun (constraint': SemanticConstraint) ->
                not (GenericBounds.isMustDropRow constraint'.InterfaceId constraint'.Arguments)
                || not (concrete constraint'.Subject))

        let carries =
            (isMustDropUnder state bindInitializer) ((mustDropScope state) permittingConstraints)

        match
            (firstUnpermittedObligation state carries)
                ((mustDropScope state) template.Constraints)
                template.Constraints
                substitution
                (List.zip template.GenericParameters arguments)
        with
        | Some(parameter, argument) ->
            Some(
                FunctionApplications.unpermittedObligationProblem
                    state.Tree
                    template
                    useRange
                    parameter
                    ((typeDisplay state) argument)
            )
        | None ->
            (unpermittedConformanceArgument state bindInitializer availableConstraints carries)
                Set.empty
                substitution
                template.Constraints
            |> Option.map (fun (interfaceId, subject, argument) ->
                FunctionApplications.unpermittedConformanceObligationProblem
                    state.Tree
                    template
                    useRange
                    (InterfaceBinding.tryName state.InterfaceCompletions interfaceId
                     |> Option.defaultValue "an interface")
                    ((typeDisplay state) subject)
                    ((typeDisplay state) argument))

    // The first generic parameter outside `permitted` whose argument, or an associated type of
    // it that `constraints` name (ruling B: `I.Item` of an unbounded `I`), carries a cleanup
    // obligation.
    and firstUnpermittedObligation
        (state: State)
        (carries: TypeId -> bool)
        (permitted: TypeId -> bool)
        (constraints: SemanticConstraint list)
        substitution
        (pairs: (SemanticGenericParameter * TypeId) list)
        =
        let associatedArguments (parameter: SemanticGenericParameter) argument =
            constraints
            |> List.filter (fun constraint' -> constraint'.Subject = parameter.TypeId)
            |> List.collect (fun constraint' ->
                let interfaceArguments =
                    constraint'.Arguments |> List.map ((substituteType state) substitution)

                InterfaceBinding.associatedTypesForConstraint state.InterfaceCompletions constraint'.InterfaceId
                |> Option.orElseWith (fun () ->
                    Map.tryFind constraint'.InterfaceId (InterfaceBinding.definitions state.InterfaceCompletions)
                    |> Option.map _.AssociatedTypes)
                |> Option.defaultValue []
                |> List.map (fun (_, slot, _) ->
                    (requestApplicationCore state) (AssociatedTemplate slot) (argument :: interfaceArguments)))

        pairs
        |> List.tryPick (fun (parameter: SemanticGenericParameter, argument) ->
            if
                not (permitted parameter.TypeId)
                && (carries argument
                    || associatedArguments parameter argument |> List.exists carries)
            then
                Some(parameter, argument)
            else
                None)

    // A conformance is a template too: its methods were checked with every parameter outside
    // its MustDrop scope free of obligations (decision BF-G3). So a constraint row that a
    // parametric conformance satisfies checks that conformance's bindings like arguments, and
    // the conformances its own prerequisites select in turn: `Iterator` of `MapIterator[Gen]`
    // binds its `I` to `Gen`, whose `Item` must not carry an obligation. A row an available
    // constraint satisfies selects no conformance.
    and unpermittedConformanceArgument
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        (carries: TypeId -> bool)
        (visited: Set<TypeId * InterfaceId>)
        substitution
        (constraints: SemanticConstraint list)
        =
        constraints
        |> List.tryPick (fun (constraint': SemanticConstraint) ->
            let subject = (substituteType state) substitution constraint'.Subject

            let interfaceArguments =
                constraint'.Arguments |> List.map ((substituteType state) substitution)

            let available =
                availableConstraints
                |> List.exists (fun (available: SemanticConstraint) ->
                    available.Subject = subject
                    && available.InterfaceId = constraint'.InterfaceId
                    && available.Arguments = interfaceArguments)

            if
                Option.isSome (BuiltinPredicateIdentity.tryInterface constraint'.InterfaceId)
                || available
                || visited.Contains(subject, constraint'.InterfaceId)
            then
                None
            else
                let visited = visited.Add(subject, constraint'.InterfaceId)

                (matchingConformances state (isStructurallyCopy state bindInitializer) availableConstraints)
                    subject
                    constraint'.InterfaceId
                    interfaceArguments
                // A conformance without parameters binds nothing an argument could carry.
                |> Seq.filter (fun (parameters, _, _) -> not (List.isEmpty parameters))
                |> Seq.tryPick (fun (parameters: SemanticGenericParameter list, prerequisites, bindings) ->
                    let pairs =
                        parameters
                        |> List.choose (fun parameter ->
                            Map.tryFind parameter.TypeId bindings
                            |> Option.map (fun argument -> parameter, argument))

                    match
                        (firstUnpermittedObligation state carries)
                            ((mustDropScope state) prerequisites)
                            prerequisites
                            bindings
                            pairs
                    with
                    | Some(_, argument) -> Some(constraint'.InterfaceId, subject, argument)
                    | None ->
                        (unpermittedConformanceArgument state bindInitializer availableConstraints carries)
                            visited
                            bindings
                            prerequisites))


    and requestFunctionApplicationWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        availableConstraints
        (template: FunctionHeader)
        arguments
        =
        (requestFunctionApplicationAt state bindInitializer) None availableConstraints template arguments

    // The application a call at `useRange` requests (None: a declaration-level request).
    and requestFunctionApplicationAt
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (useRange: TextRange option)
        availableConstraints
        (template: FunctionHeader)
        arguments
        =
        atInferredSite state useRange (fun () ->
            match
                (validateGenericArguments state bindInitializer) useRange availableConstraints template arguments
            with
            | Error problem -> Error problem
            | Ok _ ->
                match FunctionApplications.tryHeader state.FunctionApplications (template.FunctionId, arguments) with
                | true, application ->
                    state.Layers.Read(IdentityClaim.ofFunction application.FunctionId)
                    Ok application
                | _ ->
                    // One keyed entry: the template and its arguments, with the applied header's demands.
                    state.Layers.Open(
                        DerivedKey(
                            "application",
                            IdentityClaim.ofFunction template.FunctionId
                            :: (arguments |> List.map IdentityClaim.ofType)
                        )
                    )

                    let functionId, next = SemanticContext.addFunction state.Context
                    state.Context <- next
                    state.Layers.Claim(IdentityClaim.ofFunction functionId)
                    let bodyId, next = SemanticContext.addBody state.Context
                    state.Context <- next
                    state.Layers.Claim(IdentityClaim.ofBody bodyId)

                    let application = (appliedHeader state) template arguments functionId bodyId

                    let scopedResultEscapes =
                        (scopedCallable state bindInitializer) application.ResultType
                        && not (
                            template.Syntax.DeclarationOnly
                            && (scopedCarrier state bindInitializer) application.ResultType
                        )

                    let finished =
                        FunctionApplications.finishSourceApplication
                            state.Tree
                            state.FunctionApplications
                            template
                            arguments
                            functionId
                            bodyId
                            application
                            scopedResultEscapes

                    state.Layers.Close()
                    finished
            |> Result.map (fun application ->
                useRange
                |> Option.filter (SyntheticOrigin.isSynthetic >> not)
                |> Option.iter (fun origin -> state.FunctionApplicationOrigins.Offer(application.FunctionId, origin))

                application))

    and requestFunctionApplication
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        template
        arguments
        =
        (requestFunctionApplicationWithConstraints state bindInitializer) [] template arguments

    and resolveFunctionExpression
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constantScope
        availableConstraints
        substitution
        expression
        =
        match expression with
        | NameExpression name ->
            (findFunctionHeader state bindInitializer) name
            |> Result.bind (MemberBinding.plainFunction state.Tree name)
        | BracketExpression(NameExpression name, arguments, _) ->
            (findFunctionHeader state bindInitializer) name
            |> Result.bind (MemberBinding.genericFunction state.Tree name)
            |> Result.bind (MemberBinding.functionAddress state.Tree name arguments.Length)
            |> Result.bind (fun header ->
                let sourceParameters = FunctionSignatures.sourceGenericParameters header

                List.zip sourceParameters arguments
                |> List.map (fun ((_, parameter), item) ->
                    resolveGenericArgumentWithConstraints
                        state
                        bindInitializer
                        availableConstraints
                        constantScope
                        substitution
                        parameter
                        item.Tokens)
                |> TypeSyntaxBinding.collectResults
                |> Result.bind (fun arguments ->
                    let supplied =
                        List.zip sourceParameters arguments
                        |> List.map (fun ((_, parameter), argument) -> parameter.TypeId, argument)

                    if sourceParameters.Length = header.GenericParameters.Length then
                        (requestFunctionApplicationWithConstraints state bindInitializer)
                            availableConstraints
                            header
                            arguments
                    else
                        let substitution = supplied |> Map.ofList

                        Ok
                            { header with
                                OwnerTypeId = header.OwnerTypeId |> Option.map ((substituteType state) substitution)
                                ParameterTypes =
                                    header.ParameterTypes |> List.map ((substituteType state) substitution)
                                ResultType = (substituteType state) substitution header.ResultType
                                FailureType = header.FailureType |> Option.map ((substituteType state) substitution) }))
        | _ -> Error(diagnostic "SEM031" state.Tree (expressionRange expression) "call target must be a function name")

    // One indexed mapping serves selected functions and nominal expression owners.
    // Omitted slots remain open; resolution keeps the caller constraints and scope.
    and resolvePartialParameterArgumentsWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (name: Token)
        sourceParameters
        totalCount
        arguments
        =
        let rec bind remaining nextPosition labeled assigned =
            match remaining with
            | [] -> Ok([ 0 .. totalCount - 1 ] |> List.map (fun index -> Map.tryFind index assigned))
            | item :: rest ->
                MemberBinding.preparePartialArgument state.Tree name sourceParameters nextPosition labeled assigned item
                |> Result.bind (function
                    | MemberBinding.PartialPlaceholder -> bind rest (nextPosition + 1) labeled assigned
                    | MemberBinding.PartialNamed(index, tokens) ->
                        let parameter =
                            sourceParameters |> List.find (fun (candidate, _) -> candidate = index) |> snd

                        (resolveGenericArgumentWithConstraints state bindInitializer constraints)
                            constantScope
                            substitution
                            parameter
                            tokens
                        |> Result.bind (fun argument -> bind rest nextPosition true (Map.add index argument assigned))
                    | MemberBinding.PartialPositional tokens ->
                        (resolveGenericArgumentWithConstraints state bindInitializer constraints)
                            constantScope
                            substitution
                            (snd sourceParameters[nextPosition])
                            tokens
                        |> Result.bind (fun argument ->
                            let index, _ = sourceParameters[nextPosition]
                            bind rest (nextPosition + 1) false (Map.add index argument assigned)))

        bind arguments 0 false Map.empty

    and resolvePartialArgumentsWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        (name: Token)
        header
        arguments
        =
        resolvePartialParameterArgumentsWithConstraints
            state
            bindInitializer
            constraints
            constantScope
            substitution
            name
            (FunctionSignatures.sourceGenericParameters header)
            header.GenericParameters.Length
            arguments
        |> Result.map (fun arguments -> header, arguments)

    and resolvePartialFunctionExpressionWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        expression
        =
        match expression with
        | BracketExpression(NameExpression name, arguments, _) ->
            (findFunctionHeader state bindInitializer) name
            |> Result.bind (MemberBinding.genericFunction state.Tree name)
            |> Result.bind (fun header ->
                (resolvePartialArgumentsWithConstraints state bindInitializer constraints)
                    constantScope
                    substitution
                    name
                    header
                    arguments)
        | _ -> Error(diagnostic "SEM031" state.Tree (expressionRange expression) "call target must be a function name")

    and completeConformance
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (syntax: ConformanceSyntax)
        =
        match ConformanceDeclarations.beginCompletion state.ConformanceDeclarations state.Tree syntax with
        | Some result -> result
        | None ->
            try
                let result =
                    (bindConformanceDeclaration state bindInitializer) syntax
                    |> Result.map (fun (draft, methodHeaders) ->
                        ConformanceDeclarations.registerDraft state.ConformanceDeclarations state.Normalization draft

                        state.Headers.AddRange methodHeaders
                        draft)

                ConformanceDeclarations.finishCompletion state.ConformanceDeclarations syntax result
            finally
                ConformanceDeclarations.leaveCompletion state.ConformanceDeclarations syntax

    and bindConformanceDeclaration
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        (syntax: ConformanceSyntax)
        : Result<ConformanceDraft * FunctionHeader list, Diagnostic list> =
        let firstProblem = state.Errors.Count

        let draft, next =
            ConformanceDeclarations.prepareDeclaration state.Builtins state.Tree state.TypeCatalog syntax state.Context

        state.Context <- next
        let substitution = ConformanceDeclarations.substitution draft

        match
            (resolveType state bindInitializer) Map.empty substitution (Some syntax.Target),
            ((resolveInterfaceType state bindInitializer) Map.empty substitution syntax.Interface
             |> Result.bind (fun (interface', arguments) ->
                 match Map.tryFind interface'.InterfaceId (InterfaceBinding.headers state.InterfaceCompletions) with
                 | Some header ->
                     match (completeInterface state bindInitializer) header with
                     | Ok _ -> Ok(interface', arguments)
                     | Error(problem :: _) -> Error problem
                     | Error [] -> invalidOp "interface completion omitted its diagnostic"
                 // Nothing conforms to a structural predicate: it is only a bound (decision GC4).
                 | None when BuiltinPredicateIdentity.isPredicate interface'.InterfaceId ->
                     Error(
                         diagnostic
                             "SEM180"
                             state.Tree
                             syntax.Interface.Range
                             $"'{interface'.Name}' is a structural predicate: nothing conforms to it, it is only a bound"
                     )
                 | None -> Ok(interface', arguments)))
        with
        | Error problem, _
        | _, Error problem -> ConformanceDeclarations.addProblem draft problem
        | Ok targetTypeId, Ok(interface', interfaceArguments) ->
            // Package ownership (generics-interfaces "Package ownership and coherence"):
            // a builtin head (scalar, builtin template application, tuple, callable or
            // fixed array) has no package owner, so only the package of the interface
            // or of a nominal interface argument may declare its conformance.
            // Projection publishes by the same predicate.
            let builtinHead =
                (BuiltinTypeIdentity.all
                 |> List.exists (fun (identity, _) -> BuiltinTypes.id state.Builtins identity = targetTypeId))
                || (match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue targetTypeId with
                    | true, { Template = BuiltinTemplate _ } -> true
                    | _ -> false)
                || (SemanticTypeCatalog.tryTuple state.TypeCatalog targetTypeId).IsSome
                || (SemanticTypeCatalog.tryCallable state.TypeCatalog targetTypeId).IsSome
                || (SemanticTypeCatalog.tryFixedArray state.TypeCatalog targetTypeId).IsSome

            let localInterface =
                Map.containsKey interface'.InterfaceId (InterfaceBinding.headers state.InterfaceCompletions)

            // A generic interface's identity includes its arguments (`From[Meters]`):
            // a nominal argument this package declares makes the row this package's.
            let localNominal typeId =
                state.Names.LocalTypeIds.Contains typeId
                || (match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId with
                    | true, { Template = DeclaredTemplate header } -> state.Names.LocalTypeIds.Contains header
                    | _ -> false)

            if
                FloatOperation.isFloat state.Builtins targetTypeId
                && (state.AuthenticatedProtocols
                    |> Map.exists (fun identity interfaceId ->
                        interfaceId = interface'.InterfaceId
                        && not (AuthenticatedProtocolIdentity.admitsFloatTarget identity)))
            then
                ConformanceDeclarations.addProblem
                    draft
                    (diagnostic
                        "SEM381"
                        state.Tree
                        syntax.Range
                        "IEEE floats cannot conform to Eq or Ord; use Float.TotalCompare for total order")
            elif
                builtinHead
                && not localInterface
                && not (List.exists localNominal interfaceArguments)
            then
                ConformanceDeclarations.addProblem
                    draft
                    (diagnostic
                        "SEM414"
                        state.Tree
                        syntax.Target.Range
                        $"a builtin head has no package owner: only the package declaring '{interface'.Name}' or one of its interface arguments may declare this conformance")

            match (findDefinition state bindInitializer) targetTypeId, interface'.Name, interfaceArguments with
            | Ok(Some definition), _, [] when
                TypeDefinitions.isTagOnly definition
                && (Map.tryFind EqProtocol state.AuthenticatedProtocols = Some interface'.InterfaceId
                    || Map.tryFind HashProtocol state.AuthenticatedProtocols = Some interface'.InterfaceId)
                ->
                ConformanceDeclarations.addProblem
                    draft
                    (diagnostic
                        "SEM340"
                        state.Tree
                        syntax.Range
                        "tag-only enums and flags already have intrinsic Eq and Hash")
            | _ -> ()

            let conformanceId, next =
                ConformanceDeclarations.prepareTarget
                    draft
                    state.Builtins
                    state.TypeCatalog
                    (InterfaceBinding.definitions state.InterfaceCompletions)
                    targetTypeId
                    interface'
                    state.Context

            state.Context <- next

            let identityPackage =
                if System.String.IsNullOrWhiteSpace state.RawFfiPackage then
                    "buk.source"
                else
                    state.RawFfiPackage

            let conformanceKey =
                SemanticTypeCatalog.conformanceKey
                    state.TypeCatalog
                    (identityPackage + "/" + state.ModuleAt syntax.Range)
                    interface'.InterfaceId
                    targetTypeId
                    interfaceArguments
                    (ConformanceDeclarations.parameters draft)

            for parameter in ConformanceDeclarations.parameters draft do
                SemanticTypeCatalog.registerStableTypeKey
                    state.TypeCatalog
                    parameter.TypeId
                    (StableIdentity.nestedKey conformanceKey "parameter" parameter.Name)

            let resolvedConstraints =
                (resolveConstraints state bindInitializer) (Map.add "Self" targetTypeId substitution) syntax.Constraints
                |> Result.map (fun constraints ->
                    match state.DerivedRequirements.TryGetValue syntax with
                    | true, (parameters, requirements) ->
                        let bindings =
                            parameters
                            |> List.map (fun parameter -> parameter.TypeId, substitution[parameter.Name])
                            |> Map.ofList

                        constraints
                        @ (requirements
                           |> List.map (fun requirement ->
                               { requirement with
                                   Subject = (substituteType state) bindings requirement.Subject
                                   Arguments = requirement.Arguments |> List.map ((substituteType state) bindings) }))
                        |> List.distinct
                    | _ -> constraints)

            let constraints =
                ConformanceDeclarations.completeTarget
                    draft
                    state.TypeCatalog
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    conformanceId
                    targetTypeId
                    interface'
                    interfaceArguments
                    resolvedConstraints

            let conformanceSubstitution =
                (withAssociatedTypes state bindInitializer) (Map.add "Self" targetTypeId substitution) constraints

            for methodSyntax in syntax.Methods do
                let allParameters, methodSubstitution, next =
                    ConformanceDeclarations.prepareMethod
                        state.Builtins
                        draft
                        state.TypeCatalog
                        conformanceSubstitution
                        methodSyntax
                        state.Context

                state.Context <- next

                methodSyntax.Name
                |> Option.iter (fun name ->
                    let methodKey = StableIdentity.nestedKey conformanceKey "member" name.Text

                    for parameter in allParameters do
                        if
                            ConformanceDeclarations.parameters draft
                            |> List.exists (fun owner -> owner.TypeId = parameter.TypeId)
                            |> not
                        then
                            SemanticTypeCatalog.registerStableTypeKey
                                state.TypeCatalog
                                parameter.TypeId
                                (StableIdentity.nestedKey methodKey "parameter" parameter.Name))

                let allocate () =
                    let functionId, next = SemanticContext.addFunction state.Context
                    state.Context <- next
                    let bodyId, next = SemanticContext.addBody state.Context
                    state.Context <- next
                    functionId, bodyId

                match (resolveConstraints state bindInitializer) methodSubstitution methodSyntax.Constraints with
                | Error problem -> ConformanceDeclarations.addProblem draft problem
                | Ok methodConstraints ->
                    let constraints = constraints @ methodConstraints |> List.distinct

                    let methodSubstitution =
                        (withAssociatedTypes state bindInitializer) methodSubstitution constraints

                    match
                        bindHeader
                            state.Tree
                            state.Builtins.I32
                            None
                            (Some targetTypeId)
                            (Some conformanceId)
                            allParameters
                            constraints
                            ((resolveType state bindInitializer) Map.empty methodSubstitution)
                            ((resolveType state bindInitializer) Map.empty methodSubstitution)
                            (validateBoundaryPath state bindInitializer)
                            (isWriteToken state)
                            (mayLendWrite state)
                            (BuiltinTypes.isCopyScalar state.Builtins)
                            allocate
                            methodSyntax
                    with
                    | Error problem -> ConformanceDeclarations.addProblem draft problem
                    | Ok methodHeader -> ConformanceDeclarations.addHeader draft methodHeader



        let dependencyProblems = state.Errors |> Seq.skip firstProblem |> Seq.toList

        if state.Errors.Count > firstProblem then
            state.Errors.RemoveRange(firstProblem, state.Errors.Count - firstProblem)

        ConformanceDeclarations.finishDeclaration draft dependencyProblems

    and resolveConstantExtentWithConstraints
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        constantScope
        substitution
        code
        expression
        =
        resolveConstantExtentWithBudget
            state
            bindInitializer
            constraints
            (ConstantBinding.budget state.ConstantState)
            constantScope
            substitution
            code
            expression

    // Annotations use the declaration budget; repeat discovery shares the live
    // body's budget. Both use this one typed constant/normalization owner.
    and resolveConstantExtentWithBudget
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        constraints
        budget
        constantScope
        substitution
        code
        expression
        =
        let parameters =
            SemanticTypeCatalog.parameters state.TypeCatalog
            |> Seq.filter (fun parameter -> substitution |> Map.exists (fun _ typeId -> typeId = parameter.TypeId))
            |> Seq.toList

        (bindConstantExpressionWithConstraints state bindInitializer constraints None) (
            constantScope,
            parameters,
            substitution,
            None,
            (Some state.Builtins.USize),
            expression,
            (expressionRange expression)
        )
        |> Result.bind (fun value ->
            match value.Kind with
            | _ when value.Type = state.Builtins.USize ->
                ConstantBinding.requestArgumentWithBudget
                    budget
                    state.TypeCatalog
                    state.Context
                    state.Builtins
                    state.Tree
                    value
                |> Result.bind (fun (typeId, context) ->
                    state.Context <- context

                    match SemanticTypeCatalog.constantExtent state.TypeCatalog state.Builtins typeId with
                    | Some extent -> Ok extent
                    | None ->
                        Error(
                            diagnostic code state.Tree value.Origin "type extent requires a constant usize expression"
                        ))
            | _ -> Error(diagnostic code state.Tree value.Origin "type extent requires a constant usize expression"))

    // Preparation and selection belong to ConformanceBinding. This driver only
    // sequences shared normalization and the selected initializer demands.
    and resolveConstrainedConstant (state: State) constraints subject name range =
        let signatures =
            [ yield!
                  state.Imports.Interfaces
                  |> List.map (fun value ->
                      value.InterfaceId,
                      value.SelfTypeId,
                      value.Parameters,
                      value.AssociatedConsts |> List.map (fun (name, valueType, _) -> name, valueType))
              yield!
                  InterfaceBinding.definitions state.InterfaceCompletions
                  |> Map.toList
                  |> List.map (fun (_, value) ->
                      value.InterfaceId,
                      value.SelfTypeId,
                      value.Parameters,
                      value.AssociatedConsts |> List.map (fun (name, valueType, _) -> name, valueType)) ]
            |> List.distinctBy (fun (identity, _, _, _) -> identity)

        let candidates =
            expandInterfaceConstraints state constraints
            |> List.filter (fun requirement -> requirement.Subject = subject)
            |> List.collect (fun requirement ->
                signatures
                |> List.choose (fun (identity, self, parameters, members) ->
                    if
                        identity <> requirement.InterfaceId
                        || parameters.Length <> requirement.Arguments.Length
                    then
                        None
                    else
                        members
                        |> List.tryFind (fst >> (=) name)
                        |> Option.map (fun (_, valueType) ->
                            let substitution =
                                List.zip parameters requirement.Arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList
                                |> Map.add self subject

                            { Subject = subject
                              Interface = identity
                              Arguments = requirement.Arguments
                              Name = name },
                            substituteType state substitution valueType)))
            |> List.distinct

        match candidates with
        | [] -> Ok None
        | [ selection, valueType ] when Meta.isScalarConstantType state.Builtins valueType ->
            Ok(
                Some
                    { Kind = BoundAssociatedConstant selection
                      Type = valueType
                      Origin = range }
            )
        | [ _ ] ->
            Error(diagnostic "SEM322" state.Tree range "associated constant requires an admitted scalar value type")
        | _ -> Error(diagnostic "SEM326" state.Tree range $"ambiguous associated constant '{name}'")

    and resolveAssociatedConstant (state: State) bindInitializer subject name range =
        let matches =
            ConformanceBinding.associatedConstantCandidates
                name
                state.Imports.Conformances
                state.ConformanceDeclarations
                (InterfaceBinding.definitions state.InterfaceCompletions)
            |> List.choose (fun candidate ->
                // Subject inference supplies the full interface head; the existing
                // matcher authenticates that exact head and its prerequisites.
                TypeNormalization.matchPattern
                    state.TypeCatalog
                    candidate.Target
                    []
                    candidate.Interface
                    subject
                    []
                    candidate.Interface
                    candidate.Parameters
                |> Option.bind (fun inferred ->
                    if
                        candidate.Parameters
                        |> List.exists (fun parameter -> not (Map.containsKey parameter.TypeId inferred))
                    then
                        None
                    else
                        let arguments = candidate.Arguments |> List.map (substituteType state inferred)

                        TypeNormalization.matchConformance
                            state.Normalization
                            state.Context
                            candidate.Id
                            subject
                            arguments
                        |> finishNormalization state
                        |> Option.map (fun bindings -> candidate, bindings)))

        ConformanceBinding.selectAssociatedConstant state.Tree name range (matches |> List.map fst)
        |> Result.bind (function
            | None -> Ok None
            | Some candidate ->
                let bindings =
                    matches |> List.find (fun (matched, _) -> matched.Id = candidate.Id) |> snd

                let key = candidate.Id, subject, name

                match ConstantBinding.beginAssociated state.ConstantState state.Tree key range with
                | Some result -> result |> Result.map Some
                | None ->
                    ConstantBinding.enterAssociated state.ConstantState key

                    try
                        let result =
                            resolveSelectedAssociatedConstant
                                state
                                bindInitializer
                                subject
                                name
                                range
                                bindings
                                candidate

                        ConstantBinding.finishAssociated state.ConstantState key result
                        result |> Result.map (fun value -> Some { value with Origin = range })
                    finally
                        ConstantBinding.leaveAssociated state.ConstantState key)

    and resolveSelectedAssociatedConstant (state: State) bindInitializer subject name range bindings candidate =
        let normalize substitution value =
            substituteConstantRecipe state substitution value
            |> Result.bind (ConstantBinding.evaluateInitializer state.ConstantState state.Builtins state.Tree range)

        match candidate.Source with
        | ConformanceBinding.ImportedConstant value ->
            // The selected imported slot already carries its substituted scalar
            // type (which may come from an associated type). Check its declared
            // default in the interface scope before accepting the supplied value.
            let interface' =
                state.Imports.Interfaces
                |> List.find (fun item -> item.InterfaceId = candidate.Interface)

            let arguments = candidate.Arguments |> List.map (substituteType state bindings)

            let substitution =
                List.zip interface'.Parameters arguments
                |> List.fold (fun scope (parameter, argument) -> Map.add parameter.TypeId argument scope) bindings
                |> Map.add interface'.SelfTypeId subject

            let defaultValue =
                interface'.AssociatedConsts
                |> List.find (fun (slot, _, _) -> slot = name)
                |> fun (_, _, value) -> value

            (match defaultValue with
             | None -> Ok()
             | Some pending -> normalize substitution pending |> Result.map ignore)
            |> Result.bind (fun () -> normalize bindings value)
        | ConformanceBinding.DeclaredConstant(conformance, interface', valueType, pending) ->
            let arguments =
                conformance.InterfaceArguments |> List.map (substituteType state bindings)

            let substitution =
                List.zip interface'.Parameters arguments
                |> List.fold (fun scope (parameter, argument) -> Map.add parameter.TypeId argument scope) bindings
                |> Map.add interface'.SelfTypeId subject

            let valueType = substituteType state substitution valueType

            let bind scope expression =
                bindConstantInitializer
                    state
                    bindInitializer
                    (Map.empty, [], scope, None, Some valueType, expression, expressionRange expression)

            let defaultScope =
                List.zip interface'.Parameters arguments
                |> List.map (fun (parameter, argument) -> parameter.Name, argument)
                |> Map.ofList
                |> Map.add "Self" subject
            // Evaluate declaration-scoped defaults before choosing an override.
            let defaultValue =
                match pending with
                | None -> Ok None
                | Some(NormalizedDefault value) -> normalize substitution value |> Result.map Some
                | Some(DefaultInitializer expression) -> bind defaultScope expression |> Result.map Some

            defaultValue
            |> Result.bind (ConformanceBinding.selectDeclaredConstant state.Tree name range valueType conformance)
            |> Result.bind (function
                | ConformanceBinding.DefaultConstant value -> Ok value
                | ConformanceBinding.SuppliedConstant(item, expression) ->
                    let scope =
                        conformance.Parameters
                        |> List.map (fun parameter -> parameter.Name, substituteType state bindings parameter.TypeId)
                        |> Map.ofList
                        |> Map.add "Self" subject

                    resolveType state bindInitializer Map.empty scope (Some item.Type)
                    |> Result.bind (ConformanceBinding.constantAnnotation state.Tree item.Range name valueType)
                    |> Result.bind (fun () -> bind scope expression))

    and resolveConstant
        (state: State)
        (bindInitializer: InitializerRequest -> InitializerBindingResult)
        owner
        name
        range
        =
        match
            owner
            |> Option.bind (fun identity ->
                match (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue identity with
                | true,
                  { Template = DeclaredTemplate template
                    Arguments = arguments } -> Some(template, arguments)
                | _ -> None)
        with
        | Some(template, arguments) ->
            // The declaration cache contains only its abstract recipe. Every
            // application supplies its exact arguments before scalar evaluation.
            resolveConstant state bindInitializer (Some template) name range
            |> Result.bind (fun (value: BoundExpression) ->
                match value.Kind, tryDeclaredTemplate state template with
                | BoundStringConstant _, Some header when header.Parameters.Length = arguments.Length ->
                    Ok { value with Origin = range }
                | _, Some header when header.Parameters.Length = arguments.Length ->
                    let substitution =
                        List.zip header.Parameters arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    ConstantBinding.normalizeRecipe state.ConstantState state.Builtins state.Tree Map.empty value
                    |> Result.bind (fun term ->
                        ConstantBinding.normalizeAppliedRecipe
                            state.ConstantState
                            state.Normalization
                            state.Context
                            substitution
                            term
                        |> finishNormalization state)
                    |> Result.bind (fun term ->
                        let value = Meta.expressionOfConstantTerm range term

                        ConstantBinding.requestArgument
                            state.ConstantState
                            state.TypeCatalog
                            state.Context
                            state.Builtins
                            state.Tree
                            value
                        |> Result.map (fun (_, context) ->
                            state.Context <- context
                            value))
                | _ ->
                    Error(
                        diagnostic
                            "SEM322"
                            state.Tree
                            range
                            "inherent constant owner has an invalid generic application"
                    ))
        | None ->
            // A module constant resolves in the using module's namespace: its own declaration, a
            // package import, else a dependency import.
            let key =
                match owner with
                | Some typeId -> ConstantOwner.Type typeId, name
                | None ->
                    match Map.tryFind name (ModuleScope.at state.Scope state.ModuleConstants range) with
                    | Some owner -> owner, name
                    | None -> invalidOp $"module constant '{name}' is resolved where no constant has that name"

            // An owned constant of another module's type is visible only when `internal` or
            // `export`. Bodies, constant initializers and extents all resolve here.
            if owner.IsSome then
                match DeclarationIndex.tryConstantSource state.ConstantDeclarations key with
                | true, syntax ->
                    ModuleScope.checkMember state.Scope syntax.Range (Visibility.ofKeyword syntax.Visibility) name range
                | _ -> ()

            let resolveCurrent () =
                match ConstantBinding.beginNamed state.ConstantState state.Tree key range with
                | Some result -> result
                | None when state.ConstantScheduling ->
                    match DeclarationIndex.tryConstantSource state.ConstantDeclarations key with
                    | true, _ ->
                        let dependency = fst key, snd key

                        match ConstantBinding.currentNamed state.ConstantState with
                        | Some current when requestConstantDependency state current dependency ->
                            Error(
                                diagnostic "SEM325" state.Tree range $"cyclic constant dependency through '{snd key}'"
                            )
                        | _ -> raise (PendingConstantDependency(fst key, snd key))
                    | _ -> resolveConstantDeclaration state bindInitializer key range
                | None -> resolveConstantDeclaration state bindInitializer key range

            if state.ConstantScheduling then
                resolveCurrent ()
            else
                beginConstantSchedule state key

                try
                    let mutable pending = tryTakeConstantPending state

                    while pending.IsSome do
                        let current = pending.Value

                        let currentRange =
                            match DeclarationIndex.tryConstantSource state.ConstantDeclarations current with
                            | true, syntax -> syntax.Range
                            | _ -> range

                        try
                            resolveConstantDeclaration state bindInitializer current currentRange |> ignore
                        with PendingConstantDependency(dependencyOwner, dependencyName) ->
                            queueConstantRetry state current (dependencyOwner, dependencyName)

                        pending <- tryTakeConstantPending state
                finally
                    endConstantSchedule state

                match ConstantBinding.beginNamed state.ConstantState state.Tree key range with
                | Some result -> result
                | None -> invalidOp $"constant scheduler did not complete '{name}'"

    and resolveConstantDeclaration (state: State) bindInitializer (key: ConstantKey) range =
        let owner = ConstantOwner.typeId (fst key)

        match ConstantBinding.beginNamed state.ConstantState state.Tree key range with
        | Some result -> result
        | None ->
            let syntax = DeclarationIndex.constantSource state.ConstantDeclarations key

            ConstantBinding.enterNamed state.ConstantState key

            let parameters =
                owner
                |> Option.bind (fun typeId -> (tryDeclaredTemplate state) typeId)
                |> Option.map _.Parameters
                |> Option.defaultValue []

            let substitution =
                parameters
                |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                |> Map.ofList

            try
                let result =
                    (match syntax.Type with
                     | Some type' ->
                         (resolveType state bindInitializer) Map.empty substitution (Some type')
                         |> Result.map Some
                     | None -> Ok None)
                    |> Result.bind (fun declaredType ->
                        let request =
                            (Map.empty, parameters, substitution, syntax.Name, declaredType, syntax.Value, syntax.Range)

                        match declaredType, syntax.Value with
                        | Some typeId, StringExpression _ when typeId = state.Builtins.StringView ->
                            bindConstantExpressionWithConstraints state bindInitializer [] (Some key) request
                        | Some typeId, _ when typeId = state.Builtins.StringView ->
                            Error(
                                diagnostic
                                    "SEM322"
                                    state.Tree
                                    (expressionRange syntax.Value)
                                    "a text constant takes a single string literal"
                            )
                        | _, StringExpression _ ->
                            Error(
                                diagnostic
                                    "SEM322"
                                    state.Tree
                                    (expressionRange syntax.Value)
                                    "a text constant requires an explicit StringView annotation and a single string literal"
                            )
                        | _ ->
                            (if parameters.IsEmpty then
                                 bindConstantInitializerWithKey state bindInitializer (Some key)
                             else
                                 bindConstantRecipeWithKey state bindInitializer (Some key))
                                request)

                ConstantBinding.finishNamed state.ConstantState key syntax range result
            with PendingConstantDependency _ ->
                ConstantBinding.abortNamed state.ConstantState key
                reraise ()

    // Partial call inference substitutes the completed header in its original
    // owner/constraint/parameter/result/failure order. Each demand may intern a
    // type; this uses the same declaration context as ordinary applications.
    let specializePartialFunction (state: State) (template: FunctionHeader) supplied =
        let substitution = supplied |> Map.ofList

        { template with
            OwnerTypeId = template.OwnerTypeId |> Option.map ((substituteType state) substitution)
            Constraints =
                template.Constraints
                |> List.map (fun constraint' ->
                    { constraint' with
                        Subject = (substituteType state) substitution constraint'.Subject
                        Arguments = constraint'.Arguments |> List.map ((substituteType state) substitution) })
            ParameterTypes = template.ParameterTypes |> List.map ((substituteType state) substitution)
            ResultType = (substituteType state) substitution template.ResultType
            FailureType = template.FailureType |> Option.map ((substituteType state) substitution) }

    // ClosureBinding owns the environment schema. This declaration driver selects
    // captured generic parameters, allocates IDs, substitutes fields and publishes
    // either a concrete definition or a template and its materialized application.
    // Keep field allocation before its substitution and register template parameters
    // before constructing fields; nested demands share this declaration cursor.
    let allocateClosureEnvironment
        (state: State)
        bindInitializer
        (syntheticTypeTemplates: LayerList<SemanticTypeTemplate>)
        origin
        (steps: GeneratedStep list)
        (enclosingParameters: SemanticGenericParameter list)
        (enclosingConstraints: SemanticConstraint list)
        (captures: (PassingMode * TypeId * TextRange) list)
        =
        let mentions (parameter: SemanticGenericParameter) typeId =
            (containsCompletedType state bindInitializer) parameter.TypeId typeId

        // An environment template is closed under its constraints: it carries every enclosing
        // constraint whose subject mentions one of its parameters, and the parameters those
        // constraints mention, so each associated projection a capture names (`I.Item`) keeps
        // the constraint that proves it.
        let constrains (selected: SemanticGenericParameter list) (constraint': SemanticConstraint) =
            selected
            |> List.exists (fun parameter -> mentions parameter constraint'.Subject)

        let rec closeOverConstraints (selected: SemanticGenericParameter list) =
            let needed =
                enclosingParameters
                |> List.filter (fun parameter ->
                    selected |> List.contains parameter
                    || enclosingConstraints
                       |> List.exists (fun constraint' ->
                           constrains selected constraint'
                           && (constraint'.Subject :: constraint'.Arguments |> List.exists (mentions parameter))))

            if needed.Length = selected.Length then
                selected
            else
                closeOverConstraints needed

        let environmentParameters =
            enclosingParameters
            |> List.filter (fun parameter ->
                captures
                |> List.exists (fun (_, captureType, _) -> mentions parameter captureType))
            |> closeOverConstraints

        // The environment is owned by the closure's body: one keyed entry with its nested demands.
        state.Layers.Open(OwnedKey "environment")
        let typeId, next = SemanticContext.addType state.Context
        state.Context <- next
        state.Layers.Claim(IdentityClaim.ofType typeId)

        let templateParameters =
            environmentParameters
            |> List.map (fun parameter ->
                let parameterTypeId, next = SemanticContext.addType state.Context

                state.Context <- next
                state.Layers.Claim(IdentityClaim.ofType parameterTypeId)

                let templateParameter =
                    { parameter with
                        TypeId = parameterTypeId }

                SemanticTypeCatalog.registerParameter state.TypeCatalog templateParameter

                templateParameter)

        let parameterSubstitution =
            List.zip environmentParameters templateParameters
            |> List.map (fun (argument, parameter) -> argument.TypeId, parameter.TypeId)
            |> Map.ofList

        let fields =
            captures
            |> List.mapi (fun index (_, captureType, captureOrigin) ->
                let fieldId, next = SemanticContext.addField state.Context
                state.Context <- next
                state.Layers.Claim(IdentityClaim.ofField fieldId)

                { FieldId = fieldId
                  Name = $"capture{index}"
                  Type =
                    if Map.isEmpty parameterSubstitution then
                        captureType
                    else
                        (substituteType state) parameterSubstitution captureType
                  Origin = captureOrigin })

        let definition = ClosureBinding.environmentDefinition origin steps typeId fields

        if environmentParameters.IsEmpty then
            state.SyntheticTypes.Add definition
            state.Layers.Close()
            typeId, (fields |> List.map _.FieldId), typeId
        else
            let templateHeader =
                ClosureBinding.environmentHeader origin typeId definition.Name templateParameters

            DeclarationIndex.registerGeneratedTemplate state.SourceTemplates state.TypeCatalog templateHeader

            TypeDefinitions.registerTemplate state.TypeDefinitions typeId definition

            syntheticTypeTemplates.Add
                { Definition = definition
                  Parameters = templateParameters
                  Constraints =
                    enclosingConstraints
                    |> List.filter (constrains environmentParameters)
                    |> List.map (fun constraint' ->
                        { constraint' with
                            Subject = (substituteType state) parameterSubstitution constraint'.Subject
                            Arguments =
                                constraint'.Arguments |> List.map ((substituteType state) parameterSubstitution) }) }

            let applicationTypeId =
                (requestApplicationCore state)
                    (DeclaredTemplate templateHeader.TypeId)
                    (environmentParameters |> List.map _.TypeId)

            let application =
                (DeclarationIndex.applicationsById state.SourceApplications)[applicationTypeId]

            (materializeApplication state) application
            state.Layers.Close()
            applicationTypeId, (application.FieldIds |> List.map snd), typeId

    // Interface selection is owned by MemberBinding. This driver executes the
    // associated-type and generic-method demands it selects, preserving eager
    // constraint/opaque/erased/concrete matching and all diagnostic ordering.
    // It also returns the selected slot contract as a template: unapplied for
    // InferMethodArguments, so the caller infers against the slot's bounds.
    // `qualifier` narrows selection to one interface: an interface-qualified call `I.M(receiver,
    // ...)` (decision MR4) selects only the slot of the receiver type's conformance to I.
    let resolveInterfaceSlotWith
        (qualifier: InterfaceId option)
        (state: State)
        bindInitializer
        authenticatedProtocols
        (header: FunctionHeader)
        substitution
        constantScope
        protocol
        subjectType
        (name: Token)
        (methodArguments: MemberBinding.InterfaceMethodArguments)
        =
        let tree = state.Tree
        let builtins = state.Builtins
        let authenticatedTypes = state.Names.AuthenticatedTypes

        let selectedInterface =
            match qualifier with
            | Some interfaceId -> Some interfaceId
            | None ->
                protocol
                |> Option.bind (fun identity -> Map.tryFind identity authenticatedProtocols)

        let validProtocol =
            MemberBinding.validInterfaceProtocol
                builtins.Bool
                authenticatedTypes
                authenticatedProtocols
                state.InterfaceCompletions
                protocol

        // Selection sees only the interface, its arguments and the slot's name;
        // a written arity is checked on the selected slot. NoMethodArguments
        // keeps generic slots out of selection.
        let matchMethod (interface': SemanticInterface<AssociatedConstantDefault>) (arguments: TypeId list) =
            MemberBinding.interfaceMethod validProtocol protocol selectedInterface name.Text interface'
            |> Option.filter (fun _ -> qualifier |> Option.forall ((=) interface'.InterfaceId))
            |> Option.filter (fun method' ->
                match methodArguments with
                | MemberBinding.NoMethodArguments -> method'.GenericParameters.IsEmpty
                | _ -> true)
            |> Option.map (fun method' ->
                (interface'.InterfaceId, arguments, method'.FunctionId), (interface', method'))

        // The selected slot's contract under Self, the interface arguments and
        // the associated projections. A default body of this interface binds
        // each associated slot as its own generic parameter and publishes a
        // whole parameter/result/failure type that is the Self projection as
        // that slot (completeInterface). A sibling call on the interface's own
        // Self and parameters reads a whole projection the same way, so
        // Self.Error propagates by identity and a whole Self.Item flows
        // unchanged; nested projections keep the interned application, exactly
        // as the default header does. The slot's own method parameters stay
        // generic: the result is the template that written, solved and
        // inferred method arguments are admitted against.
        let slotTemplate
            (interface': SemanticInterface<AssociatedConstantDefault>)
            arguments
            (method': SemanticInterfaceMethod)
            =
            let interfaceSubstitution =
                MemberBinding.interfaceSubstitution subjectType interface' arguments
                |> fun bindings ->
                    (bindings, interface'.AssociatedTypes)
                    ||> List.fold (fun bindings (_, slot, _) ->
                        Map.add
                            slot
                            ((requestApplicationCore state) (AssociatedTemplate slot) (subjectType :: arguments))
                            bindings)

            let ownSlot =
                if
                    subjectType = interface'.SelfTypeId
                    && arguments = (interface'.Parameters |> List.map _.TypeId)
                then
                    interface'.AssociatedTypes
                    |> List.choose (fun (_, slot, _) ->
                        Map.tryFind slot interfaceSubstitution
                        |> Option.map (fun projection -> projection, slot))
                    |> Map.ofList
                else
                    Map.empty

            // One substitution pass over the slot's own types: constructor
            // applications such as Self[A] must see Self and A together.
            let contract (bindings: Map<TypeId, TypeId>) typeId =
                let substituted = (substituteType state) bindings typeId
                Map.tryFind substituted ownSlot |> Option.defaultValue substituted

            let substitute = contract interfaceSubstitution

            let applied supplied (template: FunctionHeader) =
                let substitute =
                    contract (MemberBinding.methodSubstitution method' supplied interfaceSubstitution)

                { template with
                    ParameterTypes = method'.ParameterTypes |> List.map substitute
                    ResultType = substitute method'.ResultType
                    FailureType = method'.FailureType |> Option.map substitute }

            applied,
            { header with
                Syntax =
                    { header.Syntax with
                        Range = name.Range }
                FunctionId = method'.FunctionId
                Name = method'.Name
                OwnerTypeId = None
                ConformanceId = None
                IsCleanup = false
                HasReceiver = method'.HasReceiver
                GenericParameters = method'.GenericParameters
                GenerativeParameter = None
                Constraints =
                    method'.Constraints
                    |> List.map (fun constraint' ->
                        { constraint' with
                            Subject = substitute constraint'.Subject
                            Arguments = constraint'.Arguments |> List.map substitute })
                ParameterNames = method'.ParameterNames
                ParameterRoles = method'.ParameterRoles
                ParameterModes = method'.ParameterModes
                ParameterTypes = method'.ParameterTypes |> List.map substitute
                ResultType = substitute method'.ResultType
                FailureType = method'.FailureType |> Option.map substitute
                Pure = method'.Pure
                NoAlloc = method'.NoAlloc
                NonBlocking = method'.NonBlocking
                NoPanic = method'.NoPanic
                NoTrap = method'.NoTrap }

        // Written and solved method arguments are one demand: the ordinary
        // generic-argument admission checks them against the selected slot's
        // own parameters and bounds before the slot application and the
        // member applications are requested. Omitted arguments of a generic
        // slot leave it unapplied for the caller's inference.
        let applySelected
            (interface': SemanticInterface<AssociatedConstantDefault>, method': SemanticInterfaceMethod)
            arguments
            =
            let applied, template = slotTemplate interface' arguments method'
            let generics = method'.GenericParameters

            let supplied =
                match methodArguments with
                | MemberBinding.NoMethodArguments
                | MemberBinding.InferMethodArguments -> Ok []
                | MemberBinding.SyntaxMethodArguments syntax when syntax.Length <> generics.Length ->
                    Error(
                        diagnostic
                            "SEM076"
                            tree
                            name.Range
                            $"interface method '{method'.Name}' expects {generics.Length} generic arguments, found {syntax.Length}"
                    )
                | MemberBinding.SyntaxMethodArguments syntax ->
                    List.zip generics syntax
                    |> List.map (fun (parameter, item) ->
                        resolveGenericArgumentWithConstraints
                            state
                            bindInitializer
                            header.Constraints
                            constantScope
                            substitution
                            parameter
                            item.Tokens)
                    |> TypeSyntaxBinding.collectResults
                | MemberBinding.SolvedMethodArguments supplied -> Ok supplied

            supplied
            |> Result.bind (fun supplied ->
                if supplied.IsEmpty then
                    Ok(method'.FunctionId, template)
                else
                    (validateGenericArguments state bindInitializer)
                        (Some name.Range)
                        header.Constraints
                        template
                        supplied
                    |> Result.bind (fun _ ->
                        (requestInterfaceFunctionApplication state bindInitializer) (Some name.Range) method' supplied
                        |> Result.map (fun functionId -> functionId, applied supplied template)))
            |> Result.map (fun (functionId, contract) ->
                ((interface'.InterfaceId,
                  arguments,
                  functionId,
                  contract.HasReceiver,
                  contract.ParameterNames,
                  contract.ParameterRoles,
                  contract.ParameterModes,
                  contract.ParameterTypes,
                  contract.ResultType,
                  contract.FailureType)
                : MemberBinding.SelectedInterfaceMethod),
                contract)

        let constraints =
            if protocol.IsNone then
                header.Constraints
            else
                (expandInterfaceConstraints state) header.Constraints

        let constraintMatches =
            constraints
            |> List.choose (fun constraint' ->
                // A structural predicate row supplies no members.
                if
                    constraint'.Subject <> subjectType
                    || BuiltinPredicateIdentity.isPredicate constraint'.InterfaceId
                then
                    None
                else
                    matchMethod
                        (InterfaceBinding.definitions state.InterfaceCompletions).[constraint'.InterfaceId]
                        constraint'.Arguments)

        let opaqueMatches =
            match DeclarationContracts.tryOpaque state.BoundaryContracts subjectType with
            | true, draft ->
                matchMethod
                    (InterfaceBinding.definitions state.InterfaceCompletions).[draft.Interface.InterfaceId]
                    draft.InterfaceArguments
                |> Option.toList
            | _ -> []

        let erasedMatches =
            match DeclarationContracts.tryErased state.BoundaryContracts subjectType with
            | true, draft ->
                matchMethod
                    (InterfaceBinding.definitions state.InterfaceCompletions).[draft.Interface.InterfaceId]
                    draft.InterfaceArguments
                |> Option.toList
            | _ -> []

        let concreteMatches =
            match selectedInterface with
            | Some interfaceId when
                (hasNominalConformance state bindInitializer) header.Constraints subjectType interfaceId []
                ->
                matchMethod (InterfaceBinding.definitions state.InterfaceCompletions).[interfaceId] []
                |> Option.toList
            | Some _ -> []
            | None ->
                // MapIterator.Next is only the Iterator slot. Unconstrained
                // instance calls still use the nominal conformance, the same
                // path Counter.Map already uses for generic defaults.
                InterfaceBinding.definitions state.InterfaceCompletions
                |> Map.toList
                |> List.choose (fun (interfaceId, interface') ->
                    if
                        interface'.Parameters.IsEmpty
                        && (hasNominalConformance state bindInitializer) header.Constraints subjectType interfaceId []
                    then
                        matchMethod interface' []
                    else
                        None)

        let candidates =
            erasedMatches @ opaqueMatches @ constraintMatches @ concreteMatches
            |> Map.ofList

        MemberBinding.selectInterfaceMethod
            tree
            name
            selectedInterface
            validProtocol
            (erasedMatches |> List.map fst)
            (opaqueMatches |> List.map fst)
            (constraintMatches |> List.map fst)
            (concreteMatches |> List.map fst)
        |> Result.bind (fun ((_, arguments, _) as key) -> applySelected candidates[key] arguments)

    let resolveInterfaceSlot state = resolveInterfaceSlotWith None state

    let resolveInterfaceMethod
        (state: State)
        bindInitializer
        authenticatedProtocols
        header
        substitution
        constantScope
        protocol
        subjectType
        name
        methodArguments
        =
        resolveInterfaceSlot
            state
            bindInitializer
            authenticatedProtocols
            header
            substitution
            constantScope
            protocol
            subjectType
            name
            methodArguments
        |> Result.map fst

    // Exact protocol conversion selection is shared by failure propagation and
    // numeric From/TryFrom. It never chains: one nominal conformance must match
    // the concrete source and target pair.
    let private selectProtocolConversion
        (state: State)
        bindInitializer
        constraints
        authenticatedProtocols
        protocol
        source
        target
        =
        let matching =
            Map.tryFind protocol authenticatedProtocols
            |> Option.map (fun interfaceId ->
                Seq.append (ConformanceDeclarations.completed state.ConformanceDeclarations) state.Imports.Conformances
                |> Seq.choose (fun conformance ->
                    TypeNormalization.matchPattern
                        state.TypeCatalog
                        conformance.TargetTypeId
                        conformance.InterfaceArguments
                        conformance.InterfaceId
                        target
                        [ source ]
                        interfaceId
                        conformance.Parameters
                    |> Option.filter (fun substitution ->
                        conformancePrerequisitesSatisfied
                            state
                            bindInitializer
                            constraints
                            substitution
                            conformance.Constraints)
                    |> Option.map (fun substitution -> conformance.ConformanceId, (conformance, substitution)))
                |> Map.ofSeq)
            |> Option.defaultValue Map.empty

        let selected =
            Specialization.selectMostSpecific
                (fun identity -> Map.tryFind identity matching |> Option.bind (fst >> _.ParentConformanceId))
                (matching |> Map.keys |> Seq.toList)
            |> Option.bind (fun identity -> Map.tryFind identity matching)

        let available =
            Seq.concat
                [ state.Headers :> seq<_>
                  state.ImportedHeaders
                  state.ImportedTemplateHeaders
                  FunctionApplications.headers state.FunctionApplications ]
            |> Seq.map (fun header -> header.FunctionId, header)
            |> Map.ofSeq

        let candidate =
            selected
            |> Option.bind (fun (conformance, substitution) ->
                match conformance.MethodBindings with
                | [ binding ] ->
                    let application =
                        FunctionApplications.drafts state.FunctionApplications
                        |> Seq.tryFind (fun application -> application.FunctionId = binding.Target)

                    match application with
                    | Some application ->
                        Some(
                            application.Template,
                            application.Arguments |> List.map (substituteType state substitution)
                        )
                    | None ->
                        match
                            state.Imports.FunctionApplications
                            |> List.tryFind (fun application -> application.FunctionId = binding.Target)
                        with
                        | Some application ->
                            Map.tryFind application.TemplateFunctionId available
                            |> Option.map (fun header ->
                                header, application.Arguments |> List.map (substituteType state substitution))
                        | None ->
                            Map.tryFind binding.Target available
                            |> Option.map (fun header ->
                                header,
                                header.GenericParameters
                                |> List.map (fun parameter -> substituteType state substitution parameter.TypeId))
                | _ -> None)

        match candidate with
        | Some(header, arguments) when not arguments.IsEmpty ->
            requestFunctionApplicationWithConstraints state bindInitializer constraints header arguments
            |> Result.map Some
        | _ -> Ok(candidate |> Option.map fst)

    // Generic Error: From[I.Error] has no nominal conformance. The From.From
    // slot is the constraint witness; identity and Never never need a method.
    let private resolveConstrainedFromConversion
        (state: State)
        (constraints: SemanticConstraint list)
        authenticatedProtocols
        source
        target
        range
        =
        match Map.tryFind FromProtocol authenticatedProtocols with
        | None -> MemberBinding.resolveFailureConversion state.Tree source target range None
        | Some fromId ->
            let proved =
                MemberBinding.constraintProvesConversion constraints fromId source target

            match proved, Map.tryFind fromId (InterfaceBinding.definitions state.InterfaceCompletions) with
            | true, Some(interface': SemanticInterface<AssociatedConstantDefault>) ->
                match
                    interface'.Methods
                    |> List.tryFind (fun method' ->
                        not method'.HasReceiver
                        && method'.ParameterModes = [ Take ]
                        && method'.ParameterRoles = [ Ordinary ]
                        && method'.FailureType.IsNone
                        && method'.Pure
                        && method'.NoAlloc
                        && method'.Execution = Direct
                        && method'.GenericParameters.IsEmpty)
                with
                | Some method' ->
                    let substitution = MemberBinding.interfaceSubstitution target interface' [ source ]

                    let parameterTypes =
                        method'.ParameterTypes
                        |> List.map (fun typeId -> substituteType state substitution typeId)

                    let resultType = substituteType state substitution method'.ResultType

                    if parameterTypes = [ source ] && resultType = target then
                        Ok(BoundFailureFrom method'.FunctionId)
                    else
                        MemberBinding.resolveFailureConversion state.Tree source target range None
                | None -> MemberBinding.resolveFailureConversion state.Tree source target range None
            | _ -> MemberBinding.resolveFailureConversion state.Tree source target range None

    // Complete collection and declared cleanups before exact candidate selection.
    // Cached completion wins after those demands; specialization is requested only
    // for the single admitted generic candidate, using the enclosing constraints.
    let resolveFailureConversion
        (state: State)
        bindInitializer
        (constraints: SemanticConstraint list)
        authenticatedProtocols
        source
        target
        range
        =
        if source = target then
            Ok BoundFailureIdentity
        elif Map.tryFind NeverType state.Names.AuthenticatedTypes = Some source then
            Ok BoundFailureIdentity
        else
            let direct source =
                if
                    source = target
                    || Map.tryFind NeverType state.Names.AuthenticatedTypes = Some source
                then
                    Ok BoundFailureIdentity
                else
                    selectProtocolConversion
                        state
                        bindInitializer
                        constraints
                        authenticatedProtocols
                        FromProtocol
                        source
                        target
                    |> Result.bind (function
                        | Some candidate ->
                            MemberBinding.resolveFailureConversion state.Tree source target range (Some candidate)
                        | None ->
                            resolveConstrainedFromConversion
                                state
                                constraints
                                authenticatedProtocols
                                source
                                target
                                range)

            let sourceMembers = SemanticTypeCatalog.tryFailureSet state.TypeCatalog source
            let targetMembers = SemanticTypeCatalog.tryFailureSet state.TypeCatalog target

            match sourceMembers, targetMembers with
            | _, Some targetMembers ->
                let members = sourceMembers |> Option.defaultValue [ source ]

                match
                    members
                    |> List.tryFind (fun member' -> not (List.contains member' targetMembers))
                with
                | Some missing ->
                    Error(
                        diagnostic
                            "SEM385"
                            state.Tree
                            range
                            $"failure set is missing member '{(typeDisplay state) missing}'; include that member in the target failure set"
                    )
                | None -> Ok(BoundFailureSet(source, target, members |> List.map (fun member' -> member', None)))
            | Some members, None ->
                members
                |> List.map (fun member' ->
                    direct member'
                    |> Result.map (function
                        | BoundFailureIdentity -> member', None
                        | BoundFailureFrom functionId -> member', Some functionId
                        | BoundFailureSet _ -> invalidOp "direct failure conversion returned a set plan")
                    |> Result.mapError (fun problem ->
                        { problem with
                            Message =
                                $"failure-set member '{(typeDisplay state) member'}' needs one direct From conversion to '{(typeDisplay state) target}'; add a unary derived From case to that nominal error" }))
                |> TypeSyntaxBinding.collectResults
                |> Result.map (fun members -> BoundFailureSet(source, target, members))
            | None, None -> direct source

    let resolveNumericConversion
        (state: State)
        bindInitializer
        constraints
        authenticatedProtocols
        protocol
        source
        target
        range
        =
        selectProtocolConversion state bindInitializer constraints authenticatedProtocols protocol source target
        |> Result.bind (function
            | Some candidate when
                candidate.ParameterModes = [ if protocol = TryFromProtocol then Look else Take ]
                && candidate.ParameterRoles = [ Ordinary ]
                && candidate.ParameterTypes = [ source ]
                && candidate.ResultType = target
                && (match protocol with
                    | FromProtocol -> candidate.FailureType.IsNone
                    | TryFromProtocol ->
                        candidate.FailureType = Map.tryFind NumericConversionErrorType state.Names.AuthenticatedTypes
                    | _ -> false)
                ->
                Ok candidate
            | _ ->
                Error(
                    diagnostic
                        "SEM205"
                        state.Tree
                        range
                        "numeric conversion requires one exact From or TryFrom conformance"
                ))

    // The one exact @cleanup of `actualOwner`. A generic cleanup is applied as a call at
    // `useRange` (the `use` that demands it), so its argument checks report there.
    let resolveCleanup
        (state: State)
        bindInitializer
        (header: FunctionHeader)
        completedCleanupHeaders
        (useRange: TextRange option)
        actualOwner
        =
        let tree = state.Tree
        let errors = state.Errors
        let headers = state.Headers

        let requestFunctionApplication =
            (requestFunctionApplicationAt state bindInitializer) useRange header.Constraints

        match (findDefinition state bindInitializer) actualOwner with
        | Ok(Some definition) -> (completeCollectionCleanup state bindInitializer) definition
        | Ok None -> ()
        | Error problems -> errors.AddRange problems

        (completeDeclaredCleanups state bindInitializer) actualOwner
        |> Result.bind (fun declared ->
            match DeclarationContracts.tryCleanup completedCleanupHeaders actualOwner with
            | true, cleanup -> Ok(Some cleanup)
            | _ ->
                let candidates =
                    Seq.concat
                        [ declared :> seq<FunctionHeader>
                          headers :> seq<FunctionHeader>
                          state.CollectionCleanupHeaders :> seq<FunctionHeader>
                          state.ImportedHeaders :> seq<FunctionHeader>
                          state.ImportedTemplateHeaders :> seq<FunctionHeader> ]
                    |> MemberBinding.cleanupCandidates
                        state.Builtins
                        (DeclarationIndex.applicationsById state.SourceApplications)
                        actualOwner

                match candidates with
                | [] -> Ok None
                | [ cleanup, [] ] -> Ok(Some cleanup)
                | [ cleanup, arguments ] -> requestFunctionApplication cleanup arguments |> Result.map Some
                | _ ->
                    Error(diagnostic "SEM160" tree header.Syntax.Range "type has more than one exact @cleanup method"))

    // Complete owner candidates before selecting and specializing the unique inferred match.
    // Conformance members are never candidates here: member selection (memberCandidates) owns
    // them, including the conformances whose prerequisites an owner does not meet.
    // A generic member is applied as a call at the member name, so its argument checks report there.
    let resolveOwnedFunction (state: State) bindInitializer constraints hasReceiver actualOwner (name: Token) =
        let requestFunctionApplication =
            (requestFunctionApplicationAt state bindInitializer) (Some name.Range) constraints

        (findOwnedFunctionCandidates state bindInitializer) hasReceiver actualOwner name.Text
        |> Result.map (List.filter (fun candidate -> candidate.ConformanceId.IsNone))
        |> Result.bind (fun available ->
            // A member whose generic parameters the owner fixes exists for this owner only when
            // its constraints hold there: a conformance whose prerequisites (including a structural
            // bound) the owner does not satisfy does not match, local or imported alike. An inherent
            // member dropped that way is a bound its owner fails, reported at the call (SEM095).
            let admitted, dropped =
                MemberBinding.ownedCandidates
                    state.Builtins
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    hasReceiver
                    actualOwner
                    name.Text
                    available
                |> List.partition (fun (candidate: FunctionHeader, inferred) ->
                    not (
                        candidate.GenericParameters
                        |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                    )
                    || (conformancePrerequisitesSatisfied state bindInitializer)
                        constraints
                        inferred
                        candidate.Constraints)

            let conformanceMember (candidate: FunctionHeader) =
                candidate.ConformanceId.IsSome
                || (state.Imports.Conformances
                    |> List.exists (fun conformance ->
                        conformance.MethodBindings
                        |> List.exists (fun binding -> binding.Target = candidate.FunctionId)))

            match admitted, dropped with
            | [], (candidate, inferred) :: _ when not (conformanceMember candidate) ->
                candidate.GenericParameters
                |> List.map (fun parameter -> inferred[parameter.TypeId])
                |> (requestFunctionApplicationAt state bindInitializer) (Some name.Range) constraints candidate
                |> Result.map Some
            | candidates, _ ->
                match candidates with
                | [] -> Ok None
                | [ candidate, inferred ] when
                    candidate.GenericParameters
                    |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                    ->
                    candidate.GenericParameters
                    |> List.map (fun parameter -> inferred[parameter.TypeId])
                    |> requestFunctionApplication candidate
                    |> Result.map Some
                | [ candidate, _ ] -> Ok(Some candidate)
                | _ ->
                    Error(diagnostic "SEM106" state.Tree name.Range $"generic owner method '{name.Text}' is ambiguous"))

    // A selected member of the owner's template (an inherent member, or a generic-head conformance
    // member) instantiated for the application `owner`: its owner arguments infer from `owner`,
    // exactly as the generic owner route does; a member of the owner itself is returned as is. An
    // owner bound the application fails is reported at the member use (`useRange`, SEM095).
    let applyOwnedMember
        (state: State)
        bindInitializer
        constraints
        (useRange: TextRange)
        actualOwner
        (target: FunctionHeader)
        =
        if target.OwnerTypeId = Some actualOwner || target.GenericParameters.IsEmpty then
            Ok target
        else
            match inferOwnerArguments state target actualOwner with
            | Some(_, inferred) when
                target.GenericParameters
                |> List.forall (fun parameter -> Map.containsKey parameter.TypeId inferred)
                ->
                target.GenericParameters
                |> List.map (fun parameter -> inferred[parameter.TypeId])
                |> (requestFunctionApplicationAt state bindInitializer) (Some useRange) constraints target
            | _ -> Ok target

    // Explicit method arguments use the same completed candidate source and enclosing constraints.
    let ownedMemberTarget (state: State) bindInitializer constraints hasReceiver owner (name: Token) selection =
        match selection with
        | MemberBinding.SelectedMember target ->
            applyOwnedMember state bindInitializer constraints name.Range owner target
            |> Result.map Some
        | MemberBinding.InterfaceRouteMember -> Ok None
        | MemberBinding.InaccessibleMember target ->
            ModuleScope.checkMember
                state.Scope
                target.Syntax.Range
                (Visibility.ofKeyword target.Syntax.Visibility)
                name.Text
                name.Range

            applyOwnedMember state bindInitializer constraints name.Range owner target
            |> Result.map Some
        | MemberBinding.NoMember -> resolveOwnedFunction state bindInitializer constraints hasReceiver owner name

    let resolveMember (state: State) bindInitializer constraints hasReceiver owner (name: Token) =
        memberCandidates state bindInitializer constraints hasReceiver owner name.Text name.Range
        |> Result.bind (MemberBinding.selectMember state.Tree hasReceiver name (typeDisplay state owner))
        |> Result.bind (ownedMemberTarget state bindInitializer constraints hasReceiver owner name)

    let resolveOwnedGenericApplication
        (state: State)
        bindInitializer
        constraints
        actualOwner
        (name: Token)
        methodArguments
        =
        let requestFunctionApplication =
            (requestFunctionApplicationAt state bindInitializer) (Some name.Range) constraints

        (findOwnedFunctionCandidates state bindInitializer) true actualOwner name.Text
        |> Result.bind (fun available ->
            let candidates =
                MemberBinding.ownedGenericCandidates
                    state.Builtins
                    (DeclarationIndex.applicationsById state.SourceApplications)
                    actualOwner
                    name.Text
                    methodArguments
                    available

            match candidates with
            | [] -> Ok None
            | [ candidate, arguments ] -> requestFunctionApplication candidate arguments |> Result.map Some
            | _ -> Error(diagnostic "SEM106" state.Tree name.Range $"generic owner method '{name.Text}' is ambiguous"))

    // Select the partial owner method before resolving its supplied argument syntax.
    let resolvePartialOwnedFunctionExpressionWithConstraints
        (state: State)
        bindInitializer
        constraints
        substitution
        scope
        actualOwner
        (name: Token)
        arguments
        =
        (findOwnedFunctionCandidates state bindInitializer) false actualOwner name.Text
        |> Result.bind (MemberBinding.partialOwnedFunction state.Tree actualOwner name)
        |> Result.bind (fun candidate ->
            (resolvePartialArgumentsWithConstraints state bindInitializer constraints)
                scope
                substitution
                name
                candidate
                arguments)

    let resolvePartialOwnedFunctionExpression state bindInitializer substitution scope actualOwner name arguments =
        resolvePartialOwnedFunctionExpressionWithConstraints
            state
            bindInitializer
            []
            substitution
            scope
            actualOwner
            name
            arguments


    // Admit the opaque implementation, complete its definition, then request disposal facts in order.
    let bindOpaqueReturn (state: State) bindInitializer opaqueType (value: BoundExpression) =
        let tree = state.Tree
        let importedConformances = state.Imports.Conformances
        let draft = DeclarationContracts.opaque state.BoundaryContracts opaqueType

        MemberBinding.prepareOpaqueReturn tree state.ConformanceDeclarations importedConformances draft value
        |> Result.bind (fun () ->
            (findDefinition state bindInitializer) value.Type
            |> Result.mapError (function
                | problem :: _ -> problem
                | [] -> invalidOp "type completion omitted its diagnostic")
            |> Result.bind (fun definition ->
                let isMustDrop = (isMustDrop state bindInitializer) value.Type

                MemberBinding.completeOpaqueReturn tree state.BoundaryContracts opaqueType value isMustDrop definition))

    // Authentication selects the exact template of the compiler-known identity, with the arity of
    // its arguments, before any application demand. Compiler-produced types (the Option of a range
    // member, the Result of `attempt`) are identities, never names resolved in a module's view.
    let requestAuthenticatedGenericApplication (state: State) identity (arguments: TypeId list) =
        Map.tryFind identity state.Names.AuthenticatedTypes
        |> Option.bind (fun templateType ->
            state.Names.UniqueHeaders @ state.Names.ImportedTypeHeaders
            |> List.tryFind (fun template ->
                template.TypeId = templateType && template.Parameters.Length = arguments.Length)
            |> Option.map (fun template -> (requestApplication state) template arguments))

    let requestAuthenticatedApplication (state: State) identity payload =
        requestAuthenticatedGenericApplication state identity [ payload ]

    // Complete and check the authenticated rejection template before demanding its concrete fields.
    let requestRejectedApplication (state: State) bindInitializer payload error =
        Map.tryFind RejectedType state.Names.AuthenticatedTypes
        |> Option.bind (fun templateType ->
            state.Names.UniqueHeaders @ state.Names.ImportedTypeHeaders
            |> List.tryFind (fun template -> template.TypeId = templateType))
        |> Option.filter (fun template ->
            template.Parameters.Length = 2
            && (match (findDefinition state bindInitializer) template.TypeId with
                | Ok(Some definition) -> StorageBinding.isRejectedTemplate definition
                | Error problems ->
                    state.Errors.AddRange problems
                    false
                | _ -> false))
        |> Option.bind (fun template ->
            let typeId = (requestApplication state) template [ payload; error ]

            match (findDefinition state bindInitializer) typeId with
            | Ok(Some definition) -> StorageBinding.rejectedFields typeId definition
            | Error problems ->
                state.Errors.AddRange problems
                None
            | _ -> None)

    // Materialize the inline storage representation before requesting and materializing its iterator.
    let requestFixedArrayIterator (state: State) payload storage =
        let smallList =
            (requestApplicationCore state) (BuiltinTemplate BuiltinSmallList) [ payload; storage ]

        materializeApplication state ((DeclarationIndex.applicationsById state.SourceApplications)[smallList])

        let iterator =
            (requestApplicationCore state) (BuiltinTemplate BuiltinSmallListIterator) [ smallList ]

        materializeApplication state ((DeclarationIndex.applicationsById state.SourceApplications)[iterator])

        iterator

    // Inference can intern constructors before reporting a conflict. Always adopt
    // its context, including exceptions, before the body/declaration merge returns
    // control to ordinary binding. ExpressionInference owns the actual solver.
    // A conflict retains its candidate arguments for discovery's fixed-value
    // diagnostic context; ordinary binding consumes only the source problem.
    let inferFunctionArguments
        (state: State)
        rigidTypes
        template
        explicitArguments
        priorInferred
        actualTypes
        expectedResult
        =
        let tree = state.Tree
        let context = ref state.Context

        try
            ExpressionInference.inferArguments
                state.CheckInferenceWork
                (TypeNormalization.neverType state.Normalization)
                rigidTypes
                state.TypeCatalog
                (DeclarationIndex.applicationsById state.SourceApplications)
                state.Builtins
                context
                tree
                template
                explicitArguments
                priorInferred
                actualTypes
                expectedResult
        finally
            state.Context <- context.Value

    // Expression construction selects a nominal declaration before solving its
    // omitted arguments. Type annotations still use strict type-syntax admission.
    let selectedNominal (state: State) bindInitializer constraints constantScope substitution expression =
        let selected =
            match expression with
            | NameExpression name -> Some(name, [])
            | BracketExpression(NameExpression name, arguments, _) -> Some(name, arguments)
            | _ -> None

        selected
        |> Option.bind (fun (name, arguments) ->
            Map.tryFind name.Text (DeclarationIndex.headersAt state.Names name.Range)
            |> Option.map (fun header ->
                admitModuleScope state name.Text name.Range
                header)
            |> Option.filter (fun header -> not header.Parameters.IsEmpty)
            |> Option.bind (fun header ->
                // Invalid partial syntax returns to ordinary strict admission. No
                // supplied slot is discarded to make a malformed owner inferable.
                resolvePartialParameterArgumentsWithConstraints
                    state
                    bindInitializer
                    constraints
                    constantScope
                    substitution
                    name
                    (List.indexed header.Parameters)
                    header.Parameters.Length
                    arguments
                |> Result.toOption
                |> Option.bind (fun explicitArguments ->
                    findDefinition state bindInitializer header.TypeId
                    |> Result.toOption
                    |> Option.flatten
                    |> Option.map (fun definition -> header, definition, explicitArguments))))

    let contextualNominal (state: State) expression expected =
        match expression, expected with
        | NameExpression name, Some expected ->
            match
                BuiltinTypeIdentity.tryParse name.Text,
                (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue expected
            with
            | Some identity, (true, application) when
                SemanticTypeCatalog.templateId state.Builtins application.Template = BuiltinTypes.id
                    state.Builtins
                    identity
                ->
                Some expected
            | _ -> None
        | _ -> None

    let inferShapeArguments (state: State) rigidTypes (header: TypeHeader) explicitArguments prior equations =
        let context = ref state.Context

        try
            ExpressionInference.inferEquations
                state.CheckInferenceWork
                (TypeNormalization.neverType state.Normalization)
                rigidTypes
                state.TypeCatalog
                (DeclarationIndex.applicationsById state.SourceApplications)
                state.Builtins
                context
                state.Tree
                header.Parameters
                header.Syntax.Range
                $"nominal type '{header.Name}'"
                explicitArguments
                prior
                equations
            |> Result.mapError fst
        finally
            state.Context <- context.Value

    // The constant-evaluation problems (Meta) a substitution can raise without a source range.
    let private constantSubstitutionProblems =
        set [ "SEM322"; "SEM323"; "SEM324"; "SEM325"; "SEM327" ]

    // The constant evaluator substitutes without source (Meta). A substitution problem that
    // `substitute` raises belongs to the use site of the application it substitutes
    // (DIAG-003 item 25), so it is located there instead of reported against the package.
    let private atConstantUseSite (state: State) (origin: TextRange) substitute =
        let firstError = state.Errors.Count
        let result = substitute ()

        if not (SyntheticOrigin.isSynthetic origin) then
            for index in firstError .. state.Errors.Count - 1 do
                let problem = state.Errors[index]

                if problem.Range.IsNone && constantSubstitutionProblems.Contains problem.Id then
                    state.Errors[index] <-
                        { problem with
                            FileId = Some state.Tree.FileId
                            Range = Some origin }

        result

    // Request an application demanded at `site` by `caller` (None for a concrete body),
    // unless the demand chain already instantiated that site with strictly smaller
    // arguments: Buk monomorphizes, so that chain never ends (GR1, SEM385). A refused
    // request of a cycle already reported is None without a second diagnostic.
    let requestBoundedApplication
        (state: State)
        request
        (caller: FunctionId option)
        (site: FunctionApplications.GrowthSite)
        (origin: TextRange)
        (template: FunctionHeader)
        (arguments: TypeId list)
        =
        match FunctionApplications.tryHeader state.FunctionApplications (template.FunctionId, arguments) with
        | true, header ->
            state.Layers.Read(IdentityClaim.ofFunction header.FunctionId)
            Ok(Some header)
        | _ ->
            let growth = FunctionApplications.growth state.FunctionApplications

            let size =
                InstantiationGrowth.size
                    (growthChildren state)
                    (SemanticTypeCatalog.growthWeight state.TypeCatalog)
                    arguments

            match InstantiationGrowth.tryGrowingAncestor growth caller site size with
            | Some(_, cycle) when not (InstantiationGrowth.claimReport growth cycle) -> Ok None
            | Some(earlier, _) ->
                let describe = typeDisplay state

                let render values =
                    values |> List.map describe |> String.concat ", "

                Error(
                    diagnostic
                        "SEM385"
                        state.Tree
                        origin
                        $"generic instantiation grows without bound: '{template.Name}' is instantiated here with [{render arguments}] after [{render earlier.Arguments}]"
                )
            | None ->
                request template arguments
                |> Result.map (fun (header: FunctionHeader) ->
                    InstantiationGrowth.record growth header.FunctionId caller site size arguments
                    Some header)

    // The source range of the first call, thunk or interface call to `target` in `statements`.
    let private siteOrigin (statements: BoundStatement list) (matches: BoundExpression -> bool) =
        let rec expression (value: BoundExpression) =
            if matches value then
                Some value.Origin
            else
                BoundFlow.expressionChildren value |> List.tryPick expression

        let rec statement value =
            match value with
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _)
            | BoundReturn(_, value, _)
            | BoundUse(_, _, _, value, _) -> expression value
            | BoundFieldAssignment(target, value, _) ->
                expression target |> Option.orElseWith (fun () -> expression value)
            | BoundIf(condition, yes, no, _) ->
                expression condition
                |> Option.orElseWith (fun () -> List.tryPick statement yes)
                |> Option.orElseWith (fun () -> List.tryPick statement no)
            | BoundWhile(condition, body, _) ->
                expression condition
                |> Option.orElseWith (fun () -> List.tryPick statement body)
            | BoundLoop(body, _)
            | BoundAwaitFor(body, _)
            | BoundBlock(body, _) -> List.tryPick statement body
            | _ -> None

        List.tryPick statement statements

    // Demand the implementation of every interface call in a body under one
    // substitution: the applied template's for a generic caller, the identity
    // for a concrete body. Interface arguments are substituted per conformance
    // candidate before prerequisite checking, and the most specific matching
    // conformance is selected, as dispatch selects it. The selected binding
    // names the implementation (an inherent application, a member template or
    // a default application recipe); its arguments are substituted by the
    // conformance bindings and method arguments, so a generic conformance's
    // inherited default is demanded exactly like any other implementation.
    let private completeInterfaceDependencies
        (state: State)
        bindInitializer
        (owner: FunctionId)
        (caller: FunctionId option)
        (ownerRange: TextRange)
        (substitution: Map<TypeId, TypeId>)
        (availableConstraints: SemanticConstraint list)
        (calls: (TypeId * InterfaceId * TypeId list * FunctionId) list)
        (originAt: TypeId -> FunctionId -> TextRange option)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        (semanticConformances: seq<SemanticConformance>)
        =
        let functionApplicationState = state.FunctionApplications
        let headers = state.Headers
        let importedTemplateHeaders = state.ImportedTemplateHeaders
        let typeCatalog = state.TypeCatalog
        let errors = state.Errors
        let substituteType = substituteType state

        let requestFunctionApplication =
            requestFunctionApplicationWithConstraints state bindInitializer availableConstraints

        let requestInterfaceFunctionApplication =
            requestInterfaceFunctionApplication state bindInitializer

        let conformancePrerequisitesSatisfied =
            conformancePrerequisitesSatisfied state bindInitializer

        // Most bodies make no interface call; index the slots only when one does.
        let interfaceApplicationsById =
            lazy
                ((FunctionApplications.interfaces functionApplicationState)
                 |> Seq.map (fun application -> application.FunctionId, application)
                 |> Map.ofSeq)

        calls
        |> List.iter (fun (subject, interfaceId, interfaceArguments, slot) ->
            let templateSlot, methodArguments =
                match Map.tryFind slot interfaceApplicationsById.Value with
                | None -> slot, []
                | Some application ->
                    application.TemplateFunctionId, application.Arguments |> List.map (substituteType substitution)

            let method' =
                semanticInterfacesById[interfaceId].Methods
                |> List.find (fun method' -> method'.FunctionId = templateSlot)

            if not methodArguments.IsEmpty then
                requestInterfaceFunctionApplication None method' methodArguments |> ignore

            let actualSubject = substituteType substitution subject

            let matching =
                semanticConformances
                |> Seq.choose (fun conformance ->
                    TypeNormalization.matchPattern
                        typeCatalog
                        conformance.TargetTypeId
                        conformance.InterfaceArguments
                        conformance.InterfaceId
                        actualSubject
                        (interfaceArguments |> List.map (substituteType substitution))
                        interfaceId
                        conformance.Parameters
                    |> Option.filter (fun bindings ->
                        conformancePrerequisitesSatisfied availableConstraints bindings conformance.Constraints)
                    |> Option.map (fun bindings -> conformance.ConformanceId, (conformance, bindings)))
                |> Map.ofSeq

            Specialization.selectMostSpecific
                (fun identity -> Map.tryFind identity matching |> Option.bind (fst >> _.ParentConformanceId))
                (matching |> Map.keys |> Seq.toList)
            |> Option.bind (fun identity -> Map.tryFind identity matching)
            |> Option.iter (fun (conformance, bindings) ->
                conformance.MethodBindings
                |> List.tryFind (_.Slot >> (=) templateSlot)
                |> Option.iter (fun { Target = target } ->
                    let implementation =
                        match
                            (FunctionApplications.drafts functionApplicationState)
                            |> Seq.tryFind (fun application -> application.FunctionId = target)
                        with
                        | Some application when method'.GenericParameters.Length = methodArguments.Length ->
                            let bindings =
                                List.zip method'.GenericParameters methodArguments
                                |> List.fold
                                    (fun state (parameter, argument) -> Map.add parameter.TypeId argument state)
                                    bindings

                            Some(application.Template, application.Arguments |> List.map (substituteType bindings))
                        | Some _ -> None
                        | None ->
                            Seq.append headers importedTemplateHeaders
                            |> Seq.tryFind (fun candidate ->
                                candidate.FunctionId = target && not candidate.GenericParameters.IsEmpty)
                            |> Option.bind (fun candidate ->
                                ConformanceBinding.defaultRecipeArguments
                                    semanticInterfacesById[interfaceId]
                                    conformance
                                    (fun typeId -> substituteType bindings typeId)
                                    (candidate.GenericParameters |> List.map _.TypeId)
                                    method'.GenericParameters.Length
                                    methodArguments
                                |> Option.map (fun arguments -> candidate, arguments))

                    match implementation with
                    | None ->
                        FunctionApplications.recordExecutionCall
                            functionApplicationState
                            (caller |> Option.defaultValue owner)
                            (ExecutionCall.Interface(subject, interfaceId, interfaceArguments, slot))
                            target
                    | Some(candidate, arguments) ->
                        let site: FunctionApplications.GrowthSite =
                            { Caller = owner
                              Target = slot
                              Subject = Some subject }

                        let origin = originAt subject slot |> Option.defaultValue ownerRange

                        match
                            requestBoundedApplication
                                state
                                requestFunctionApplication
                                caller
                                site
                                origin
                                candidate
                                arguments
                        with
                        | Ok(Some header) ->
                            FunctionApplications.recordExecutionCall
                                functionApplicationState
                                (caller |> Option.defaultValue owner)
                                (ExecutionCall.Interface(subject, interfaceId, interfaceArguments, slot))
                                header.FunctionId
                        | Ok None -> ()
                        | Error problem -> errors.Add problem)))

    let completeInterfaceCallDependencies
        state
        bindInitializer
        owner
        caller
        ownerRange
        substitution
        availableConstraints
        (statements: BoundStatement list)
        semanticInterfacesById
        semanticConformances
        =
        completeInterfaceDependencies
            state
            bindInitializer
            owner
            caller
            ownerRange
            substitution
            availableConstraints
            (statements |> List.collect BoundFlow.statementInterfaceCalls)
            (fun subject slot ->
                siteOrigin statements (fun value ->
                    match value.Kind with
                    | BoundInterfaceCall(candidateSubject, _, candidateSlot, _, _, _, _)
                    | BoundInterfaceMethodAddress(candidateSubject, _, candidateSlot, _) ->
                        candidateSubject = subject && candidateSlot = slot
                    | _ -> false))
            semanticInterfacesById
            semanticConformances


    // Complete the selected template's nested ordinary calls, then its interface
    // calls (completeInterfaceCallDependencies). Each snapshot is taken at its
    // original point. The outer Binding phase owns the growing queue and advances its index only
    // after this demand sequence finishes, including newly requested applications.
    let completeFunctionApplicationDependencies
        (state: State)
        bindInitializer
        (caller: FunctionApplicationDraft)
        (dependencies: ExecutionBodyDependencies)
        (sourceBody: BoundFunction option)
        (templateHeadersByFunctionId: Map<FunctionId, FunctionHeader>)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        (semanticConformances: seq<SemanticConformance>)
        =
        let functionApplicationState = state.FunctionApplications
        let errors = state.Errors
        let substituteType = substituteType state

        let substitution =
            List.zip caller.Template.GenericParameters caller.Arguments
            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
            |> Map.ofList

        // MIR specialization must not be the first phase to discover a concrete
        // body type. Keep open template types open, but demand the applied body's
        // types here so final semantic admission sees body-only applications.
        let origin =
            match state.FunctionApplicationOrigins.TryGetValue caller.FunctionId with
            | true, origin -> Some origin
            | false, _ when not (SyntheticOrigin.isSynthetic caller.Template.Syntax.Range) ->
                Some caller.Template.Syntax.Range
            | false, _ -> None

        // An instantiated body's types are not source requests (BA12, RS2): the template
        // rule already checked them in the template.
        atInferredSite state origin (fun () ->
            withApplicationDemand
                state
                { Parent = None
                  Member = None
                  RecordsRequests = false }
                (fun () ->
                    dependencies.Types
                    |> List.iter (fun typeId -> substituteType substitution typeId |> ignore)

                    // A pattern node below a View or MutView subject is projected as the lent
                    // view of its field type (BodyBinding.bindPattern, MirLowering
                    // patternProjectionType); demand it here even when no expression reads
                    // the binding (TV-19).
                    dependencies.PatternProjections
                    |> List.iter (fun (subjectType, steps) ->
                        let viewOf typeId =
                            match
                                (DeclarationIndex.applicationsById state.SourceApplications).TryGetValue typeId
                            with
                            | true,
                              { Template = BuiltinTemplate(BuiltinView | BuiltinMutView as template)
                                Arguments = [ payload ] } -> Some(template, payload)
                            | _ -> None

                        // The binder's definition query (BodyBinding.tryDefinition) for case
                        // and field types.
                        let fieldType owner step =
                            findDefinition state bindInitializer owner
                            |> Result.toOption
                            |> Option.flatten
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

                        // The walk stays on template types; a lent level is the pair (view
                        // template, payload) so no template view application is requested.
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

                        match walk None subjectType steps with
                        | Some(Some template, payload) ->
                            requestApplicationCore
                                state
                                (BuiltinTemplate template)
                                [ substituteType substitution payload ]
                            |> ignore
                        | Some(None, typeId) -> substituteType substitution typeId |> ignore
                        | None -> ())))

        // Two explicit type-ascribed arms that this instantiation normalizes to one
        // member make the later one a now-duplicate (ERROR-COMPOSE-001). Generated
        // forwarding arms select nothing and may become unreachable silently.
        sourceBody
        |> Option.iter (fun template ->
            let describe = typeDisplay state

            let rendered () =
                caller.Arguments |> List.map describe |> String.concat ", "

            let rec expression (value: BoundExpression) =
                match value.Kind with
                | BoundMatch(_, _, arms, _) ->
                    arms
                    |> List.fold
                        (fun (selected: Set<TypeId>) arm ->
                            match arm.Selection with
                            | Some written ->
                                let member' =
                                    atInferredSite state (Some arm.Origin) (fun () ->
                                        substituteType substitution written)

                                if selected.Contains member' then
                                    let problem =
                                        diagnostic
                                            "SEM415"
                                            state.Tree
                                            arm.Origin
                                            $"type-ascribed arm selects '{describe member'}', which an earlier arm already selects when '{caller.Template.Name}' is instantiated with [{rendered ()}]"

                                    if not (errors.Exists(fun existing -> existing = problem)) then
                                        errors.Add problem

                                if arm.Condition.IsNone then
                                    selected.Add member'
                                else
                                    selected
                            | None -> selected)
                        Set.empty
                    |> ignore
                | _ -> ()

                BoundFlow.expressionChildren value |> List.iter expression

            template.Body.Statements
            |> List.collect BoundFlow.statementExpressions
            |> List.iter expression)

        let availableConstraints =
            caller.Template.Constraints
            |> List.map (fun constraint' ->
                { constraint' with
                    Subject = substituteType substitution constraint'.Subject
                    Arguments = constraint'.Arguments |> List.map (substituteType substitution) })

        let requestFunctionApplication =
            requestFunctionApplicationWithConstraints state bindInitializer availableConstraints

        let applicationsByFunctionId =
            (FunctionApplications.drafts functionApplicationState)
            |> Seq.map (fun application -> application.FunctionId, application)
            |> Map.ofSeq

        let callOrigin target =
            sourceBody
            |> Option.bind (fun template ->
                siteOrigin template.Body.Statements (fun value ->
                    match value.Kind with
                    | BoundCall(candidate, _, _, _)
                    | BoundClosedThunk(candidate, _, _, _) -> candidate = target
                    | _ -> false))
            |> Option.defaultValue caller.Template.Syntax.Range

        let requestAt target header arguments =
            let site: FunctionApplications.GrowthSite =
                { Caller = caller.Template.FunctionId
                  Target = target
                  Subject = None }

            let origin = callOrigin target

            match
                requestBoundedApplication
                    state
                    requestFunctionApplication
                    (Some caller.FunctionId)
                    site
                    origin
                    header
                    arguments
            with
            | Ok(Some header) ->
                FunctionApplications.recordExecutionCall
                    functionApplicationState
                    caller.FunctionId
                    (ExecutionCall.Ordinary target)
                    header.FunctionId
            | Ok None -> ()
            | Error problem -> errors.Add problem

        dependencies.Demands
        |> List.choose (function
            | ExecutionCall.Ordinary target -> Some target
            | _ -> None)
        |> List.iter (fun target ->
            match Map.tryFind target applicationsByFunctionId, Map.tryFind target templateHeadersByFunctionId with
            | Some nested, _ ->
                let arguments =
                    atConstantUseSite state (callOrigin target) (fun () ->
                        nested.Arguments |> List.map (substituteType substitution))

                requestAt target nested.Template arguments
            | None, Some nestedTemplate when not nestedTemplate.GenericParameters.IsEmpty ->
                let arguments =
                    nestedTemplate.GenericParameters
                    |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                requestAt target nestedTemplate arguments
            | _ -> ())

        completeInterfaceDependencies
            state
            bindInitializer
            caller.Template.FunctionId
            (Some caller.FunctionId)
            caller.Template.Syntax.Range
            substitution
            availableConstraints
            (dependencies.Demands
             |> List.choose (function
                 | ExecutionCall.Interface(subject, interfaceId, arguments, slot) ->
                     Some(subject, interfaceId, arguments, slot)
                 | _ -> None))
            (fun subject slot ->
                sourceBody
                |> Option.bind (fun template ->
                    siteOrigin template.Body.Statements (fun value ->
                        match value.Kind with
                        | BoundInterfaceCall(candidateSubject, _, candidateSlot, _, _, _, _)
                        | BoundInterfaceMethodAddress(candidateSubject, _, candidateSlot, _) ->
                            candidateSubject = subject && candidateSlot = slot
                        | _ -> false)))
            semanticInterfacesById
            semanticConformances

    // Resolve associated types in interface order, extending both substitutions
    // only after the selected type has no unresolved projection. The worklist
    // checks slots before visited IDs and follows application arguments, arrays,
    // then obligation definitions in the original LIFO order. Selection and
    // source-fix facts remain with ConformanceBinding; these are live demands.
    let resolveAssociatedTypes
        (state: State)
        bindInitializer
        (canonicalFixCandidates: LayerList<CanonicalFixCandidate>)
        (conformance: ConformanceDraft)
        iteratorRoles
        inferredIteratorItem
        inferredIteratorError
        =
        let interfaceCompletions = state.InterfaceCompletions
        let applicationsById = DeclarationIndex.applicationsById state.SourceApplications
        let fixedArrays = SemanticTypeCatalog.fixedArrays state.TypeCatalog
        let tree = state.Tree
        let errors = state.Errors
        // The compiler-known Never, by its authenticated identity (never a name in a module view).
        let neverType = Map.tryFind NeverType state.Names.AuthenticatedTypes
        let withAssociatedTypes = withAssociatedTypes state bindInitializer
        let resolveType = resolveType state bindInitializer
        let substituteType = substituteType state
        let tryObligationDefinition = tryObligationDefinition state bindInitializer

        let interface' =
            (InterfaceBinding.definitions interfaceCompletions).[conformance.Interface.InterfaceId]

        let mutable substitution =
            List.zip interface'.Parameters conformance.InterfaceArguments
            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
            |> Map.ofList
            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

        let mutable nameSubstitution =
            conformance.Parameters
            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
            |> Map.ofList
            |> Map.add "Self" conformance.TargetTypeId
            |> fun names -> withAssociatedTypes names conformance.Constraints

        let suppliedTypes =
            conformance.Syntax.AssociatedTypes
            |> List.filter (_.ConstructorArity >> (=) 0)
            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

        let associatedTypes = ResizeArray<string * TypeId>()

        let unresolvedSlots =
            interface'.AssociatedTypes |> List.map (fun (_, slot, _) -> slot) |> Set.ofList

        let containsUnresolvedAssociated root =
            let pending = Stack<TypeId>([ root ])
            let seen = HashSet<TypeId>()
            let mutable found = false

            while pending.Count > 0 && not found do
                let current = pending.Pop()

                if unresolvedSlots.Contains current then
                    found <- true
                elif seen.Add current then
                    let children =
                        match applicationsById.TryGetValue current with
                        | true, application -> application.Arguments
                        | _ ->
                            match fixedArrays |> Seq.tryFind (fun array -> array.TypeId = current) with
                            | Some array -> [ array.ElementTypeId ]
                            | None -> tryObligationDefinition current |> ConformanceBinding.unresolvedChildren

                    children |> List.iter pending.Push

            found

        for name, associatedTypeId, defaultType in interface'.AssociatedTypes do
            let inference = iteratorRoles, inferredIteratorItem, inferredIteratorError

            let selected =
                match
                    ConformanceBinding.selectAssociatedType
                        tree
                        conformance.Syntax.Range
                        name
                        suppliedTypes
                        inference
                        defaultType
                        neverType
                with
                | Error problem ->
                    errors.Add problem
                    None
                | Ok(ConformanceBinding.SuppliedType item) ->
                    match resolveType Map.empty nameSubstitution item.Value with
                    | Ok typeId ->
                        ConformanceBinding.associatedTypeFix name item.Range inference typeId
                        |> Option.iter canonicalFixCandidates.Add

                        Some typeId
                    | Error problem ->
                        errors.Add problem
                        None
                | Ok(ConformanceBinding.DefaultType typeId) -> Some(substituteType substitution typeId)
                | Ok(ConformanceBinding.SelectedType typeId) -> typeId

            selected
            |> Option.iter (fun typeId ->
                if containsUnresolvedAssociated typeId then
                    errors.Add(
                        diagnostic
                            "SEM103"
                            tree
                            conformance.Syntax.Range
                            $"associated type '{interface'.Name}.{name}' contains a recursive or unresolved projection"
                    )
                else
                    associatedTypes.Add(name, typeId)
                    substitution <- Map.add associatedTypeId typeId substitution
                    nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution)

        associatedTypes |> Seq.toList

    // Fulfill completed conformance drafts in order, then check parent contracts
    // and interface prerequisites against the completed set. ConformanceBinding
    // owns selection/shape facts; this driver sequences type/constant/application
    // demands, preserving per-candidate normalization and diagnostic precedence.
    // Early associated-type results are reused; Iterator inference still supplies
    // the late associated-type path. No body or alternate initializer is created.
    // Complete scalar values after interface defaults, before bodies can demand
    // concrete return shapes. Fulfillment later consumes these same values.
    let private completeConformanceConstantsFor
        (state: State)
        bindInitializer
        (resolvedTypes: IReadOnlyDictionary<ConformanceId, (string * TypeId) list>)
        (interfaces: Map<InterfaceId, SemanticInterface>)
        (conformance: ConformanceDraft)
        =
        match ConstantBinding.tryConformanceCompletion state.ConstantState conformance.ConformanceId with
        | Some result -> result
        | None ->
            let typeCatalog = state.TypeCatalog
            let tree = state.Tree
            let errors = state.Errors
            let resolveType = resolveType state bindInitializer
            let substituteType = substituteType state
            let bindConstantInitializer = bindConstantInitializer state bindInitializer

            let firstProblem = errors.Count
            let interface' = interfaces[conformance.Interface.InterfaceId]

            let substitution =
                List.zip interface'.Parameters conformance.InterfaceArguments
                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                |> Map.ofList
                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

            let nameSubstitution =
                conformance.Parameters
                |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                |> Map.ofList
                |> Map.add "Self" conformance.TargetTypeId

            let initialSubstitution, initialNameSubstitution =
                match resolvedTypes.TryGetValue conformance.ConformanceId with
                | true, values ->
                    values
                    |> List.fold
                        (fun (types, names) (name, identity) ->
                            let types =
                                match interface'.AssociatedTypes |> List.tryFind (fun (slot, _, _) -> slot = name) with
                                | Some(_, parameter, _) -> Map.add parameter identity types
                                | None -> types

                            types, Map.add $"Self.{name}" identity names)
                        (substitution, nameSubstitution)
                | _ -> substitution, nameSubstitution

            let supplied = ConformanceBinding.suppliedMembers tree conformance.Syntax errors
            let mutable substitution = initialSubstitution
            let mutable nameSubstitution = initialNameSubstitution
            let associatedConstructors = ResizeArray<string * TypeId>()

            for name, parameter, defaultConstructor in interface'.AssociatedConstructors do
                let expectedArity = ConformanceBinding.constructorArity parameter

                let selected =
                    match ConformanceBinding.selectConstructor tree name expectedArity supplied defaultConstructor with
                    | Error problem ->
                        errors.Add problem
                        None
                    | Ok(ConformanceBinding.SuppliedConstructor syntax) ->
                        match resolveType Map.empty nameSubstitution syntax with
                        | Ok constructorId -> Some constructorId
                        | Error problem ->
                            errors.Add problem
                            None
                    | Ok(ConformanceBinding.DefaultConstructor value) ->
                        value |> Option.map (substituteType substitution)

                match
                    ConformanceBinding.completeConstructor
                        tree
                        conformance.Syntax.Range
                        name
                        expectedArity
                        typeCatalog
                        selected
                with
                | Error problem -> errors.Add problem
                | Ok constructorId ->
                    associatedConstructors.Add(name, constructorId)
                    substitution <- Map.add parameter.TypeId constructorId substitution
                    nameSubstitution <- Map.add $"Self.{name}" constructorId nameSubstitution

            let associatedConsts = ResizeArray<string * BoundExpression>()

            for name, typeId, defaultValue in interface'.AssociatedConsts do
                let typeId = substituteType substitution typeId

                let normalizedDefault =
                    match defaultValue with
                    | None -> Ok None
                    | Some value -> substituteConstantRecipe state substitution value |> Result.map Some

                match
                    normalizedDefault
                    |> Result.bind (
                        ConformanceBinding.selectConstant tree conformance.Syntax.Range name typeId supplied
                    )
                with
                | Error problem -> errors.Add problem
                | Ok(ConformanceBinding.DefaultConstant value) -> associatedConsts.Add(name, value)
                | Ok(ConformanceBinding.SuppliedConstant(item, value)) ->
                    let bound =
                        resolveType Map.empty nameSubstitution (Some item.Type)
                        |> Result.bind (ConformanceBinding.constantAnnotation tree item.Range name typeId)
                        |> Result.bind (fun () ->
                            (if conformance.Parameters.IsEmpty then
                                 bindConstantInitializer
                             else
                                 bindConstantRecipeWithConstraints state bindInitializer conformance.Constraints None) (
                                Map.empty,
                                conformance.Parameters,
                                nameSubstitution,
                                item.Name,
                                (Some typeId),
                                value,
                                item.Range
                            ))

                    match bound with
                    | Ok value -> associatedConsts.Add(name, value)
                    | Error problem -> errors.Add problem

            let terms =
                associatedConsts
                |> Seq.choose (fun (name, value) ->
                    match ConstantBinding.normalizeRecipe state.ConstantState state.Builtins tree Map.empty value with
                    | Ok term -> Some(name, term)
                    | Error problem ->
                        errors.Add problem
                        None)
                |> Seq.toList

            let result =
                if errors.Count = firstProblem then
                    TypeNormalization.completeAssociatedConstants state.Normalization conformance.ConformanceId terms
                    Ok(Seq.toList associatedConsts, Seq.toList associatedConstructors)
                else
                    Error(errors |> Seq.skip firstProblem |> Seq.toList)

            ConstantBinding.finishConformanceCompletion state.ConstantState conformance.ConformanceId result

    let completeConformanceConstants state bindInitializer resolvedTypes interfaces =
        for conformance in ConformanceDeclarations.drafts state.ConformanceDeclarations do
            // Failed completion already entered the owning state's error sink.
            match completeConformanceConstantsFor state bindInitializer resolvedTypes interfaces conformance with
            | Ok _ -> ()
            | Error _ -> ()

    // Fulfill each eligible declared conformance exactly once. Binding calls this
    // before body binding (failure conversion reads nominal choices) and again
    // after it registers default witnesses; the second call completes only
    // conformances not yet fulfilled (chiefly those waiting for default
    // witnesses), so no member diagnostic repeats.
    let fulfillConformances
        (state: State)
        bindInitializer
        authenticatedProtocols
        (canonicalFixCandidates: LayerList<CanonicalFixCandidate>)
        (resolvedAssociatedTypes: IReadOnlyDictionary<ConformanceId, (string * TypeId) list>)
        (semanticInterfacesById: Map<InterfaceId, SemanticInterface>)
        =
        let conformanceDeclarations = state.ConformanceDeclarations
        let headers = state.Headers

        let methodCandidates =
            ConformanceBinding.methodCandidates
                headers
                (Seq.append state.ImportedHeaders state.ImportedTemplateHeaders
                 |> Seq.filter _.Exported)

        let applicationsById = DeclarationIndex.applicationsById state.SourceApplications
        let authenticatedTypes = state.Names.AuthenticatedTypes
        let tree = state.Tree
        let errors = state.Errors

        let resolveAssociatedTypes =
            resolveAssociatedTypes state bindInitializer canonicalFixCandidates

        let substituteType = substituteType state
        let expandInterfaceConstraints = expandInterfaceConstraints state
        let inferOwnerArguments = inferOwnerArguments state
        let hasNominalConformance = hasNominalConformance state bindInitializer

        let requestFunctionApplicationWithConstraints =
            requestFunctionApplicationWithConstraints state bindInitializer

        for conformance in
            ConformanceDeclarations.drafts conformanceDeclarations
            |> Seq.filter (fun conformance ->
                not (ConformanceDeclarations.isFulfilled conformanceDeclarations conformance.ConformanceId)
                && (not (
                        ConformanceDeclarations.defaults conformanceDeclarations
                        |> Seq.exists (fun entry -> entry.Key = conformance.ConformanceId)
                    )
                    || (ConformanceDeclarations.tryDefaultBinding conformanceDeclarations conformance.ConformanceId
                        |> fst))) do
            match
                completeConformanceConstantsFor
                    state
                    bindInitializer
                    resolvedAssociatedTypes
                    semanticInterfacesById
                    conformance
            with
            | Error _ -> () // Completion retains its original diagnostics; no partial metadata is emitted.
            | Ok(completedValues, completedConstructors) ->
                let interface' = semanticInterfacesById[conformance.Interface.InterfaceId]

                let mutable substitution =
                    List.zip interface'.Parameters conformance.InterfaceArguments
                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                    |> Map.ofList
                    |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                let mutable nameSubstitution =
                    conformance.Parameters
                    |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                    |> Map.ofList
                    |> Map.add "Self" conformance.TargetTypeId

                let supplied = ConformanceBinding.suppliedMembers tree conformance.Syntax errors

                let associatedTypes = ResizeArray<string * TypeId>()
                let associatedConstructors = ResizeArray<string * TypeId>()
                let associatedConsts = ResizeArray<string * BoundExpression>()
                let associatedRelations = ResizeArray<string * AssociatedRelationValue>()

                let iterator =
                    ConformanceBinding.inferIterator
                        authenticatedProtocols
                        authenticatedTypes
                        interface'
                        conformance.TargetTypeId
                        headers
                        applicationsById

                let iteratorRoles = iterator.Roles
                let iteratorCandidates = iterator.Candidates
                let inferredIteratorItem = iterator.Item
                let inferredIteratorError = iterator.Error

                ConformanceBinding.completeRelations
                    tree
                    interface'
                    supplied
                    iterator
                    associatedRelations
                    canonicalFixCandidates
                    errors

                let resolvedTypes =
                    match resolvedAssociatedTypes.TryGetValue conformance.ConformanceId with
                    | true, types -> types
                    | _ -> resolveAssociatedTypes conformance iteratorRoles inferredIteratorItem inferredIteratorError

                for name, typeId in resolvedTypes do
                    let _, associatedTypeId, _ =
                        interface'.AssociatedTypes
                        |> List.find (fun (candidate, _, _) -> candidate = name)

                    associatedTypes.Add(name, typeId)
                    substitution <- Map.add associatedTypeId typeId substitution
                    // Interface signatures name Self.Item as the associated
                    // application, not the bare slot. Map that interned
                    // projection onto the selected associated type so Next's
                    // Option[Self.Item] / fails Self.Error compare equal to
                    // the explicit conformance members.
                    let selfProjection =
                        (requestApplicationCore state)
                            (AssociatedTemplate associatedTypeId)
                            (interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId))

                    substitution <- Map.add selfProjection typeId substitution
                    nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution

                TypeNormalization.completeAssociatedTypes
                    state.Normalization
                    conformance.ConformanceId
                    (associatedTypes |> Seq.toList)

                for name, constructorId in completedConstructors do
                    let _, parameter, _ =
                        interface'.AssociatedConstructors |> List.find (fun (slot, _, _) -> slot = name)

                    associatedConstructors.Add(name, constructorId)
                    substitution <- Map.add parameter.TypeId constructorId substitution
                    nameSubstitution <- Map.add $"Self.{name}" constructorId nameSubstitution

                associatedConsts.AddRange(completedValues)

                ConformanceBinding.validateSuppliedMembers tree interface' supplied errors

                let bindings = ResizeArray<ConformanceMemberBinding<FunctionId>>()

                for method in interface'.Methods do
                    let candidates =
                        methodCandidates conformance.ConformanceId method.Name
                        |> List.choose (fun candidate ->
                            inferOwnerArguments candidate conformance.TargetTypeId
                            |> Option.map (fun (_, arguments) -> candidate, arguments))

                    let declaredConstraints =
                        let methodConstraints =
                            method.Constraints
                            |> List.map (fun constraint' ->
                                { constraint' with
                                    Subject = substituteType substitution constraint'.Subject
                                    Arguments = constraint'.Arguments |> List.map (substituteType substitution) })

                        expandInterfaceConstraints (conformance.Constraints @ methodConstraints)

                    let exact =
                        candidates
                        |> List.choose (fun (candidate, ownerArguments) ->
                            ConformanceBinding.methodArguments conformance candidate method ownerArguments
                            |> Option.bind (fun arguments ->
                                let normalize = substituteType arguments
                                let expected = substituteType substitution
                                let expectedFailure = method.FailureType |> Option.map expected

                                let infallibleIterator =
                                    candidate.FailureType.IsNone
                                    && expectedFailure = Map.tryFind NeverType state.Names.AuthenticatedTypes
                                    && iteratorCandidates
                                       |> List.exists (fun inferred -> inferred.FunctionId = candidate.FunctionId)

                                let constraintsSatisfied =
                                    candidate.Constraints
                                    |> List.forall (fun constraint' ->
                                        let subject = normalize constraint'.Subject

                                        let arguments = constraint'.Arguments |> List.map normalize

                                        declaredConstraints
                                        |> List.exists (fun available ->
                                            available.Subject = subject
                                            && available.InterfaceId = constraint'.InterfaceId
                                            && available.Arguments = arguments)
                                        || hasNominalConformance
                                            declaredConstraints
                                            subject
                                            constraint'.InterfaceId
                                            arguments)

                                if
                                    constraintsSatisfied
                                    // An ordinary first owner parameter fulfills a receiver slot;
                                    // HIR/MIR normalize its receiver relations to parameter zero.
                                    && (not candidate.HasReceiver || method.HasReceiver)
                                    && candidate.ParameterRoles = method.ParameterRoles
                                    && candidate.ParameterModes = method.ParameterModes
                                    && (candidate.ParameterTypes |> List.map normalize) = (method.ParameterTypes
                                                                                           |> List.map expected)
                                    && normalize candidate.ResultType = expected method.ResultType
                                    && ((candidate.FailureType |> Option.map normalize) = expectedFailure
                                        || infallibleIterator)
                                then
                                    Some(
                                        candidate,
                                        candidate.GenericParameters
                                        |> List.map (fun parameter -> arguments[parameter.TypeId])
                                    )
                                else
                                    None))

                    let defaultBinding =
                        ConformanceDeclarations.tryDefaultBinding
                            state.ConformanceDeclarations
                            conformance.ConformanceId

                    match
                        ConformanceBinding.selectMethod
                            tree
                            conformance.Syntax.Range
                            method
                            defaultBinding
                            (not candidates.IsEmpty)
                            exact
                    with
                    | Error problem -> errors.Add problem
                    | Ok(ConformanceBinding.SelectedMethod(functionId, kind)) ->
                        bindings.Add
                            { Slot = method.FunctionId
                              Target = functionId
                              Kind = kind }
                    | Ok(ConformanceBinding.ApplyMethod(candidate, arguments)) ->
                        match requestFunctionApplicationWithConstraints declaredConstraints candidate arguments with
                        | Ok application ->
                            bindings.Add
                                { Slot = method.FunctionId
                                  Target = application.FunctionId
                                  Kind = InherentFulfillment }
                        | Error problem -> errors.Add problem
                    | Ok(ConformanceBinding.ApplyDefault templateId) ->
                        match
                            Seq.append headers state.ImportedTemplateHeaders
                            |> Seq.tryFind (fun header -> header.FunctionId = templateId)
                        with
                        | None ->
                            errors.Add(
                                diagnostic
                                    "SEM100"
                                    tree
                                    conformance.Syntax.Range
                                    $"default body for '{method.Name}' is unavailable"
                            )
                        | Some template ->
                            let arguments =
                                template.GenericParameters
                                |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                            // Map[Item, CallbackError, Error] still has those
                            // method slots after Self/associated substitution.
                            // Instantiating here proves Error: From[I.Error]
                            // against the unsubstituted Error parameter (SEM095).
                            // Leave the template; the call site instantiates it.
                            let remainingMethodGenerics =
                                List.zip template.GenericParameters arguments
                                |> List.exists (fun (parameter, argument) -> parameter.TypeId = argument)

                            if remainingMethodGenerics then
                                bindings.Add
                                    { Slot = method.FunctionId
                                      Target = templateId
                                      Kind = DefaultFulfillment }
                            else
                                match
                                    requestFunctionApplicationWithConstraints declaredConstraints template arguments
                                with
                                | Ok application ->
                                    bindings.Add
                                        { Slot = method.FunctionId
                                          Target = application.FunctionId
                                          Kind = DefaultFulfillment }
                                | Error problem -> errors.Add problem

                ConformanceBinding.validateMethods tree interface' conformance.Syntax errors

                let completed =
                    ConformanceBinding.finish
                        conformanceDeclarations
                        conformance
                        interface'
                        associatedTypes
                        associatedConstructors
                        associatedConsts
                        associatedRelations
                        bindings

                ConformanceDeclarations.publishFulfilled conformanceDeclarations completed

    // Check whole-set contracts once, after the final fulfillment pass: a
    // specialization against its parent (SEM296) and interface prerequisites
    // (SEM187). Returns imported conformances, then fulfilled declarations in
    // declaration order.
    let checkConformanceContracts (state: State) (semanticInterfacesById: Map<InterfaceId, SemanticInterface>) =
        let conformanceDeclarations = state.ConformanceDeclarations
        let typeCatalog = state.TypeCatalog
        let tree = state.Tree
        let errors = state.Errors
        let substituteType = substituteType state
        let drafts = ConformanceDeclarations.drafts conformanceDeclarations

        let conformanceConstraints =
            drafts
            |> Seq.map (fun draft -> draft.ConformanceId, draft.Constraints)
            |> Map.ofSeq

        let semanticConformances =
            ResizeArray<SemanticConformance>(
                Seq.append
                    state.Imports.Conformances
                    (drafts
                     |> Seq.filter (fun draft ->
                         ConformanceDeclarations.isFulfilled conformanceDeclarations draft.ConformanceId)
                     |> Seq.choose (fun draft ->
                         ConformanceDeclarations.tryCompleted conformanceDeclarations draft.ConformanceId))
            )

        let semanticConformancesById =
            semanticConformances
            |> Seq.map (fun conformance -> conformance.ConformanceId, conformance)
            |> Map.ofSeq

        for child in semanticConformances do
            match
                child.ParentConformanceId
                |> Option.bind (fun parent -> Map.tryFind parent semanticConformancesById)
            with
            | None -> ()
            | Some parent ->
                let bindings = ConformanceBinding.matchParent typeCatalog parent child

                let substitute bindings typeId = substituteType bindings typeId

                let sameTypes bindings left right =
                    let normalize values =
                        values
                        |> List.map (fun (name, typeId) -> name, substitute bindings typeId)
                        |> Map.ofList

                    normalize left = (right |> Map.ofList)

                let sameContract =
                    match bindings with
                    | None -> false
                    | Some bindings ->
                        sameTypes bindings parent.AssociatedTypes child.AssociatedTypes
                        && sameTypes bindings parent.AssociatedConstructors child.AssociatedConstructors
                        && ConformanceBinding.sameParentFacts parent child

                if not sameContract then
                    let origin = ConformanceBinding.origin conformanceDeclarations child.ConformanceId

                    errors.Add(
                        diagnosticAt "SEM296" tree origin "specialization must preserve its parent's public contract"
                    )

        for conformance in semanticConformances do
            let interface': SemanticInterface = semanticInterfacesById[conformance.InterfaceId]

            let origin =
                ConformanceBinding.origin conformanceDeclarations conformance.ConformanceId

            match ConformanceBinding.prerequisiteSubstitution interface' conformance with
            | None -> ()
            | Some substitution ->
                let declared =
                    conformanceConstraints
                    |> Map.tryFind conformance.ConformanceId
                    |> Option.defaultValue conformance.Constraints

                for prerequisite in interface'.Constraints do
                    let subject = substituteType substitution prerequisite.Subject

                    let arguments = prerequisite.Arguments |> List.map (substituteType substitution)

                    let satisfied =
                        TypeNormalization.provesPrerequisites
                            state.Normalization
                            state.Context
                            declared
                            Map.empty
                            [ { Subject = subject
                                InterfaceId = prerequisite.InterfaceId
                                Arguments = arguments } ]
                        |> finishNormalization state

                    if not satisfied then
                        errors.Add(
                            diagnosticAt "SEM187" tree origin "conformance does not satisfy an interface prerequisite"
                        )

        semanticConformances

    // Validate and publish exact cleanup targets at the existing declaration
    // phase. Declared specialization observes the live application collection;
    // imported specialization deliberately snapshots it after imported admission.
    // Collection cleanup targets retain final overwrite priority. The published
    // index is the same shared data owner consumed by prepared ordinary bodies.
    let publishCleanupTargets (state: State) bindInitializer completedCleanupHeaders =
        let errors = state.Errors
        let builtins = state.Builtins
        let headers = state.Headers
        let importedHeaders = state.ImportedHeaders
        let importedTemplateHeaders = state.ImportedTemplateHeaders
        let collectionCleanupHeaders = state.CollectionCleanupHeaders
        let applications = DeclarationIndex.applications state.SourceApplications
        let applicationsById = DeclarationIndex.applicationsById state.SourceApplications
        let validateCleanupGroup = validateCleanupGroup state bindInitializer

        // The constraints declared on each generic parameter of this package's functions
        // (a method's include its owner's and its own), by parameter.
        let parameterConstraints =
            headers
            |> Seq.collect (fun header ->
                header.GenericParameters
                |> Seq.map (fun parameter -> parameter.TypeId, header.Constraints))
            |> Seq.groupBy fst
            |> Seq.map (fun (parameter, rows) -> parameter, rows |> Seq.collect snd |> Seq.distinct |> Seq.toList)
            |> Map.ofSeq

        // An application's open arguments are the generic parameters of the declarations that
        // wrote it, so its exact cleanup is checked under the constraints declared on them
        // (BORROW-CLOSEOUT-002 C6 D): a free function's `Cell[T]` admits the cleanup its own
        // `requires` satisfy, exactly as the receiver form does. A concrete application has no
        // open argument and is checked with none; each instantiation is checked again.
        let openArgumentConstraints (application: TypeApplicationDraft) =
            let rec parameters visiting typeId =
                match Map.tryFind typeId parameterConstraints with
                | Some _ -> Set.singleton typeId
                | None when Set.contains typeId visiting -> Set.empty
                | None ->
                    match applicationsById.TryGetValue typeId with
                    | true, nested ->
                        nested.Arguments
                        |> List.map (parameters (Set.add typeId visiting))
                        |> Set.unionMany
                    | _ -> Set.empty

            application.Arguments
            |> List.map (parameters Set.empty)
            |> Set.unionMany
            |> Seq.collect (fun parameter -> parameterConstraints[parameter])
            |> Seq.distinct
            |> Seq.toList

        let requestCleanupApplication (application: TypeApplicationDraft) cleanup =
            let origin =
                match state.TypeApplicationOrigins.TryGetValue application.TypeId with
                | true, origin -> Some origin
                | _ -> None

            (requestFunctionApplicationAt state bindInitializer)
                origin
                (openArgumentConstraints application)
                cleanup
                application.Arguments

        let cleanupGroups =
            headers |> Seq.filter _.IsCleanup |> Seq.groupBy _.OwnerTypeId |> Seq.toList

        for owner, values in cleanupGroups do
            match validateCleanupGroup owner (values |> Seq.toList) with
            | Ok() -> ()
            | Error problems -> errors.AddRange problems

        let declaredCleanupByType =
            DeclarationContracts.declaredCleanups builtins.Unit cleanupGroups

        let declaredCleanupByTemplate =
            DeclarationContracts.declaredCleanupTemplates applicationsById declaredCleanupByType

        let cleanupByType =
            applications
            |> Seq.choose (fun application ->
                match
                    DeclarationContracts.tryDeclaredCleanupApplication
                        declaredCleanupByType
                        declaredCleanupByTemplate
                        application
                with
                | None -> None
                | Some cleanup ->
                    match requestCleanupApplication application cleanup with
                    | Ok target -> Some(application.TypeId, target)
                    | Error problem ->
                        errors.Add problem
                        None)
            |> Map.ofSeq
            |> Map.fold (fun state typeId cleanup -> Map.add typeId cleanup state) declaredCleanupByType

        let importedCleanupGroups, importedCleanupProblems =
            DeclarationContracts.importedCleanupGroups importedHeaders importedTemplateHeaders

        errors.AddRange importedCleanupProblems

        let cleanupByType =
            DeclarationContracts.mergeImportedCleanups importedCleanupGroups cleanupByType

        let importedCleanupByTemplate =
            DeclarationContracts.importedCleanupTemplates applicationsById importedCleanupGroups

        let cleanupByType =
            applications
            |> Seq.toList
            |> Seq.choose (fun application ->
                DeclarationContracts.tryImportedCleanupApplication importedCleanupByTemplate application
                |> Option.bind (fun cleanup ->
                    match requestCleanupApplication application cleanup with
                    | Ok target -> Some(application.TypeId, target)
                    | Error problem ->
                        errors.Add problem
                        None))
            |> Seq.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

        let cleanupByType =
            collectionCleanupHeaders
            |> Seq.fold (fun state cleanup -> Map.add cleanup.OwnerTypeId.Value cleanup state) cleanupByType

        DeclarationContracts.publishCleanups completedCleanupHeaders cleanupByType

    // Recheck materialized interface results against this phase's completed type
    // snapshot. Substitution can demand declarations; preserve application order
    // and the exact-arity guard before each demand.
    let validateInterfaceApplicationResults (state: State) definitionsById =
        let interfaceCompletions = state.InterfaceCompletions
        let functionApplicationState = state.FunctionApplications
        let substituteType = substituteType state
        let errors = state.Errors

        let interfaceMethodsById =
            (InterfaceBinding.definitions interfaceCompletions)
            |> Map.values
            |> Seq.collect _.Methods
            |> Seq.map (fun method' -> method'.FunctionId, method')
            |> Map.ofSeq

        (FunctionApplications.interfaces functionApplicationState)
        |> Seq.choose (fun application ->
            Map.tryFind application.TemplateFunctionId interfaceMethodsById
            |> Option.bind (fun method' ->
                if method'.GenericParameters.Length = application.Arguments.Length then
                    let substitution =
                        List.zip method'.GenericParameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    Some(substituteType substitution method'.ResultType)
                else
                    None))
        |> Seq.filter (TypeDefinitions.containsScopedCallable definitionsById)
        |> Seq.iter (fun _ ->
            errors.Add(packageDiagnostic "SEM299" "scoped callable cannot escape through a function result"))
