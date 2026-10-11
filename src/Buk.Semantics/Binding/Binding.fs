// What this file is:
// Binding orchestrates source registration, declaration/body closure and publication.
// What it does:
// Turns parsed modules and imported semantic facts into bound declarations, bodies
// and summaries, preserving lexical visibility and declaration-demand diagnostics.
// Why and how:
// Module completion and nested bodies share SemanticContext through explicit
// fork/merge boundaries. Structural shapes are interned by SemanticTypeCatalog;
// DeclarationCompletion resolves demand, BodyBinding prepares ordinary runners,
// and summary owners consume the drained function closure in phase order.
// Prepared initializer construction returns before execution so recursive constant
// demand does not retain the large body-construction frame at every depth.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module Binding =
    open BindingModel

    open SignatureBinding

    /// Syntax-owned rejection fixes survive even when a declaration cannot bind.
    let derivationFixCandidates tree = (CompilerDerivation.expand tree).Fixes

    // Each IT4 inference round adds at least one member to some inferred set;
    // a group that still grows after this many rounds is rejected (SEM413).
    [<Literal>]
    let private InferredFailureRoundLimit = 64

    let private runPreparedDefinition prepare header =
        let run = prepare header
        run ()

    let private bindModuleCore
        (checkInferenceWork: unit -> unit)
        (imports: BindingImports)
        (rawFfiPackage: string)
        (rawFfiAuthority: RawFfiAuthority option)
        (trustedAuthority: TrustedAuthority option)
        (canonicalStdAuthority: CanonicalStdAuthority option)
        (context: SemanticContext)
        (tree: SyntaxTree)
        =
        let derivation = CompilerDerivation.expand tree
        let tree = derivation.Tree
        let importedTypes = imports.Types
        let importedTypeTemplates = imports.TypeTemplates
        let importedTypeApplications = imports.TypeApplications
        let importedTypeConstructors = imports.TypeConstructors
        let importedTypeAliases = imports.TypeAliases
        let importedConstants = imports.Constants
        let importedFixedArrays = imports.FixedArrays
        let importedFunctions = imports.Functions
        let importedTemplates = imports.FunctionTemplates
        let importedApplications = imports.FunctionApplications
        let importedInterfaces = imports.Interfaces
        let importedConformances = imports.Conformances
        let importedAuthenticatedProtocols = imports.AuthenticatedProtocols
        let importedClosureEnvironmentTemplates = imports.ClosureEnvironmentTemplates

        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ packageDiagnostic "SEM007" "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."
                // Standalone compilation has no publishable package. Its source
                // declarations still need allocation-independent local identities.
                let identityPackage =
                    if String.IsNullOrWhiteSpace rawFfiPackage then
                        "buk.source"
                    else
                        rawFfiPackage

                // RawFfi authority is module-exact: the module that declares an extern or imports
                // a raw FFI function needs it.
                let moduleAuthorized module' =
                    rawFfiAuthority |> Option.exists (Ffi.authorizeModule rawFfiPackage module')

                let rawFfiAuthorized = moduleAuthorized moduleName

                let canonicalStdAuthorizes semantic =
                    canonicalStdAuthority
                    |> Option.exists (Ffi.authorizeCanonicalStd rawFfiPackage semantic)


                let moduleId, mutableContext = DeclarationIndex.reserveModule imports context

                let mutable currentContext = mutableContext
                let builtins = SemanticContext.builtins currentContext
                let headers = ResizeArray<FunctionHeader>()
                let errors = ResizeArray<Diagnostic>()
                let canonicalFixCandidates = ResizeArray<CanonicalFixCandidate>()
                let patternCallChecks = ResizeArray<FunctionId * Diagnostic>()
                let closureAuthorityFacts = ResizeArray<ClosureAuthorityFact>()
                let generatedFunctions = ResizeArray<FunctionId * GeneratedOrigin>()
                let generatedEnvironments = ResizeArray<TypeId * GeneratedOrigin>()
                let generativeSites = ResizeArray<TypeId * FunctionId * TextRange>()
                let expressionInferenceFacts = ResizeArray<ExpressionInferenceFact>()
                let unsafeOperations = ResizeArray<UnsafeOperation>()
                let suspensionHolds = ResizeArray<TypeId * string * TextRange>()
                let cancellationEdges = ResizeArray<Diagnostic>()
                errors.AddRange derivation.Problems
                canonicalFixCandidates.AddRange derivation.Fixes

                // The module path claims its first segment as a namespace; `C` is the
                // compiler's C ABI namespace.
                for module' in tree.Modules do
                    match module'.Path with
                    | first :: _ when reservedQualifierName first.Text ->
                        errors.Add(reservedQualifierDiagnostic tree first "module")
                    | _ -> ()

                let scope, scopeProblems = ModuleScope.create tree imports.Names
                errors.AddRange scopeProblems
                canonicalFixCandidates.AddRange(ModuleScope.redundantPreludeImports scope)
                // The one module-of-a-declaration owner: the member extent containing its syntax.
                let moduleAt = PackageModules.nameAt tree

                // Visibility problems are recorded by the scope during resolution and join every
                // rejection; the final admission also fails on them alone.
                let collected () =
                    let current = errors |> Seq.toList

                    current
                    @ (ModuleScope.reported scope
                       |> List.filter (fun problem -> not (List.contains problem current)))

                let constantDeclarations = DeclarationIndex.createConstantSources ()

                let constantState, importConstantProblems =
                    ConstantBinding.create tree importedConstants

                errors.AddRange importConstantProblems

                errors.AddRange(DeclarationIndex.admitModuleConstants scope constantDeclarations tree)

                let typeHeaders, typeContext, typeProblems =
                    DeclarationIndex.declareTypes builtins tree currentContext

                currentContext <- typeContext
                errors.AddRange typeProblems

                errors.AddRange(DeclarationIndex.admitOwnedConstants constantDeclarations tree typeHeaders)

                let aliasHeaders, aliasContext, aliasProblems =
                    DeclarationIndex.declareAliases builtins tree currentContext

                currentContext <- aliasContext
                errors.AddRange aliasProblems

                let interfaceHeaders, interfaceContext, interfaceProblems =
                    DeclarationIndex.declareInterfaces builtins tree currentContext

                currentContext <- interfaceContext
                errors.AddRange interfaceProblems

                let names, nameProblems =
                    DeclarationIndex.indexNames
                        scope
                        imports
                        rawFfiPackage
                        moduleAt
                        canonicalStdAuthority
                        typeHeaders
                        aliasHeaders
                        interfaceHeaders

                errors.AddRange nameProblems
                let uniqueHeaders = names.UniqueHeaders
                let uniqueAliasHeaders = names.UniqueAliasHeaders
                let uniqueInterfaceHeaders = names.UniqueInterfaceHeaders
                let importedTypeHeaders = names.ImportedTypeHeaders
                let authenticatedTypes = names.AuthenticatedTypes
                let sourceApplications = DeclarationIndex.createApplications ()
                let applications = DeclarationIndex.applications sourceApplications
                let applicationsById = DeclarationIndex.applicationsById sourceApplications

                let typeCatalog =
                    SemanticTypeCatalog.create importedTypes importedFixedArrays importedTypeConstructors

                let normalization = TypeNormalization.create typeCatalog

                Map.tryFind NeverType authenticatedTypes
                |> Option.iter (TypeNormalization.registerNeverType normalization)

                imports.ConstantArguments
                |> List.iter (SemanticTypeCatalog.registerConstantArgument typeCatalog)

                importedInterfaces
                |> List.iter (TypeNormalization.registerInterface normalization)

                let registerConstantDefaults (interface': SemanticInterface<BoundExpression>) =
                    let values =
                        interface'.AssociatedConsts
                        |> List.choose (fun (name, _, value) ->
                            value
                            |> Option.bind (fun value ->
                                match ConstantBinding.normalizeRecipe constantState builtins tree Map.empty value with
                                | Ok term -> Some(name, term)
                                | Error problem ->
                                    errors.Add problem
                                    None))

                    TypeNormalization.registerAssociatedConstantDefaults normalization interface'.InterfaceId values

                importedInterfaces |> List.iter registerConstantDefaults

                for conformance in importedConformances do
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

                    let values =
                        conformance.AssociatedConsts
                        |> List.choose (fun (name, value) ->
                            match ConstantBinding.normalizeRecipe constantState builtins tree Map.empty value with
                            | Ok term -> Some(name, term)
                            | Error problem ->
                                errors.Add problem
                                None)

                    TypeNormalization.completeAssociatedConstants normalization conformance.ConformanceId values

                let constructors = SemanticTypeCatalog.constructors typeCatalog
                let fixedArrays = SemanticTypeCatalog.fixedArrays typeCatalog
                let foreignFunctionTypes = SemanticTypeCatalog.foreignDefinitions typeCatalog
                let callableTypes = SemanticTypeCatalog.callableDefinitions typeCatalog
                let structuralAggregates = SemanticTypeCatalog.aggregateDefinitions typeCatalog

                DeclarationIndex.registerParameters typeCatalog imports names

                for identity, _ in BuiltinTypeIdentity.all do
                    SemanticTypeCatalog.registerStableTypeKey
                        typeCatalog
                        (BuiltinTypes.id builtins identity)
                        (StableKey.create (BuiltinTypeIdentity.stableKey identity)
                         |> Result.defaultWith invalidOp)

                for KeyValue(identity, key) in imports.DeclarationKeys.Types do
                    SemanticTypeCatalog.registerStableTypeKey
                        typeCatalog
                        identity
                        (StableKey.create key |> Result.defaultWith invalidOp)

                for KeyValue(identity, key) in imports.DeclarationKeys.Interfaces do
                    SemanticTypeCatalog.registerStableInterfaceKey
                        typeCatalog
                        identity
                        (StableKey.create key |> Result.defaultWith invalidOp)

                let registerParameters owner (parameters: SemanticGenericParameter list) =
                    parameters
                    |> List.iter (fun parameter ->
                        SemanticTypeCatalog.registerStableTypeKey
                            typeCatalog
                            parameter.TypeId
                            (StableIdentity.nestedKey owner "parameter" parameter.Name))

                for header in uniqueHeaders do
                    let key =
                        StableIdentity.declarationKey identityPackage (moduleAt header.Syntax.Range) "type" header.Name

                    SemanticTypeCatalog.registerStableTypeKey typeCatalog header.TypeId key
                    registerParameters key header.Parameters

                for header in uniqueAliasHeaders do
                    registerParameters
                        (StableIdentity.declarationKey
                            identityPackage
                            (moduleAt header.Syntax.Range)
                            "alias"
                            header.Name)
                        header.Parameters

                for header in uniqueInterfaceHeaders do
                    let key =
                        StableIdentity.declarationKey
                            identityPackage
                            (moduleAt header.Syntax.Range)
                            "interface"
                            header.Name

                    SemanticTypeCatalog.registerStableInterfaceKey typeCatalog header.InterfaceId key

                    SemanticTypeCatalog.registerStableTypeKey
                        typeCatalog
                        header.SelfTypeId
                        (StableKey.create $"{StableKey.value key}/Self" |> Result.defaultWith invalidOp)

                    registerParameters key header.Parameters

                for definition in importedTypes do
                    TypeDefinitions.importedBuiltinApplication importedTypeApplications definition
                    |> Option.iter (DeclarationIndex.registerBuiltinApplication sourceApplications typeCatalog builtins)

                let sourceTemplates =
                    DeclarationIndex.createTemplates uniqueHeaders importedTypeHeaders

                DeclarationIndex.registerTemplateIds sourceTemplates typeCatalog

                for imported in importedTypeApplications do
                    DeclarationIndex.registerImportedApplication
                        sourceApplications
                        sourceTemplates
                        typeCatalog
                        builtins
                        importedInterfaces
                        imported

                let typeSyntax = TypeSyntaxBinding.create ()


                let functionApplicationState = FunctionApplications.create ()

                let applicationDefinitions = TypeDefinitions.createApplications ()

                let importedDefinitionsById =
                    importedTypes
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let typeDefinitions = TypeDefinitions.create importedTypeTemplates

                let functionSignatures = FunctionSignatures.create ()
                let externCompletions = FunctionSignatures.createExtern ()

                let completedCleanupHeaders = DeclarationContracts.createCleanupIndex ()

                let typeContainment = TypeDefinitions.createContainment ()

                let collectionCleanupHeaders = ResizeArray<FunctionHeader>()

                let collectionCleanupFunctions = ResizeArray<BoundFunction>()

                let finiteScalarFunctions = ResizeArray<BoundFunction>()

                let functions = ResizeArray<BoundFunction>()

                let functionTemplates = ResizeArray<SemanticFunctionTemplate>()

                let entryFailureReports = Dictionary<FunctionId, EntryFailureReport>()
                let syntheticHeaders = ResizeArray<FunctionHeader>()

                let syntheticTypes = ResizeArray<SemanticTypeDefinition>()

                let syntheticTypeTemplates = ResizeArray<SemanticTypeTemplate>()

                let interfaceCompletions =
                    InterfaceBinding.create importedInterfaces uniqueInterfaceHeaders

                // Only local interfaces can own a local canonical identity; imported ones arrive
                // already authenticated with their imports.
                let authenticatedProtocols =
                    uniqueInterfaceHeaders
                    |> Seq.map (fun header -> header.Name, header.InterfaceId, header.Syntax.Range)
                    |> Seq.choose (fun (name, interfaceId, range) ->
                        AuthenticatedProtocolIdentity.tryLocal rawFfiPackage (moduleAt range) name
                        |> Option.filter (AuthenticatedProtocolIdentity.stableKey >> canonicalStdAuthorizes)
                        |> Option.map (fun identity -> identity, interfaceId))
                    |> Map.ofSeq
                    |> Map.fold
                        (fun identities identity interfaceId -> Map.add identity interfaceId identities)
                        importedAuthenticatedProtocols

                let crossingState = Concurrency.createCrossingState ()

                // Module attributes apply to their own module: `@link(name)` associates that
                // module's extern declarations with the manifest's native key.
                let moduleLinks =
                    tree.Modules
                    |> List.map (fun module' ->
                        PackageModules.name module', DeclarationContracts.attributeArgument "link" module'.Attributes)
                    |> Map.ofList

                let boundaryContracts = DeclarationContracts.createBoundaries ()

                let constantKeys =
                    Seq.append (DeclarationIndex.constantKeys constantDeclarations) (ConstantBinding.keys constantState)
                    |> Set.ofSeq

                let moduleConstants = DeclarationIndex.moduleConstants scope constantDeclarations

                let ownedConstantNames =
                    HashSet(
                        constantKeys
                        |> Seq.choose (function
                            | ConstantOwner.Type owner, name -> Some(owner, name)
                            | _ -> None)
                    )


                let functionDeclarations, functionDeclarationsByName, functionContext =
                    DeclarationIndex.declareFunctions scope builtins tree uniqueHeaders typeCatalog currentContext

                currentContext <- functionContext

                for declaration in functionDeclarations do
                    match declaration.Syntax.Name with
                    | Some name ->
                        let owner =
                            match declaration.Owner with
                            | Some owner ->
                                StableIdentity.nestedKey
                                    (SemanticTypeCatalog.stableTypeKey typeCatalog owner.TypeId)
                                    "member"
                                    name.Text
                            | None ->
                                StableIdentity.declarationKey
                                    identityPackage
                                    (moduleAt declaration.Syntax.Range)
                                    "function"
                                    name.Text

                        let ownerParameters =
                            declaration.Owner
                            |> Option.map (_.Parameters >> List.map _.TypeId >> Set.ofList)
                            |> Option.defaultValue Set.empty

                        registerParameters
                            owner
                            (declaration.ExplicitParameters
                             |> List.filter (fun parameter -> not (ownerParameters.Contains parameter.TypeId)))
                    | None -> ()

                let importedHeaders =
                    FunctionSignatures.importedHeaders importedFunctions importedTemplates

                let importedTemplateHeaders =
                    FunctionSignatures.importedTemplateHeaders importedTemplates

                // A module names the dependency functions its imports resolved.
                let importedFunctionHeadersByName =
                    DeclarationIndex.importedFunctionHeadersByName scope importedHeaders importedTemplateHeaders

                let conformanceDeclarations = ConformanceDeclarations.create ()








                // Registration has finished. Transfer its context into the one declaration
                // owner; later body demands and outer phases use that same advancing cursor.
                let declarationState: DeclarationCompletion.State =
                    { Context = currentContext
                      ResolvingTypeDepth = 0
                      NormalizationSites = Stack<DeclarationCompletion.NormalizationSite>()
                      TypeApplicationOrigins = Dictionary<TypeId, TextRange>()
                      FunctionApplicationOrigins = Dictionary<FunctionId, TextRange>()
                      ApplicationDemand =
                        { Parent = None
                          Member = None
                          RecordsRequests = true }
                      TypeGrowth = InstantiationGrowth.create ()
                      GrowingApplications = HashSet<TypeId>()
                      DefaultNoopEvidence = None
                      CallableIdentitiesSealed = false
                      CheckInferenceWork = checkInferenceWork
                      Tree = tree
                      Builtins = builtins
                      RawFfiPackage = rawFfiPackage
                      Scope = scope
                      ModuleAt = moduleAt
                      RawFfiAuthorizedAt = fun range -> moduleAuthorized (moduleAt range)
                      CanonicalStdAuthority = canonicalStdAuthority
                      TrustedAuthority = trustedAuthority
                      Names = names
                      Imports = imports
                      Errors = errors
                      Headers = headers
                      ConstantDeclarations = constantDeclarations
                      ModuleConstants = moduleConstants
                      ConstantState = constantState
                      ConstantScheduling = false
                      ConstantPending = Stack()
                      ConstantQueued = HashSet()
                      ConstantWaiting = Dictionary()
                      SourceApplications = sourceApplications
                      SourceTemplates = sourceTemplates
                      TypeCatalog = typeCatalog
                      Normalization = normalization
                      TypeSyntax = typeSyntax
                      DerivedTypeReferences = derivation.TypeReferences
                      DerivedRequirements = derivation.Requirements
                      FunctionApplications = functionApplicationState
                      ApplicationDefinitions = applicationDefinitions
                      ImportedDefinitionsById = importedDefinitionsById
                      TypeDefinitions = typeDefinitions
                      FunctionSignatures = functionSignatures
                      ExternCompletions = externCompletions
                      TypeContainment = typeContainment
                      CollectionCleanupHeaders = collectionCleanupHeaders
                      CollectionCleanupFunctions = collectionCleanupFunctions
                      OwnedConstantNames = ownedConstantNames
                      AuthenticatedProtocols = authenticatedProtocols
                      FiniteScalarFunctions = finiteScalarFunctions
                      SyntheticTypes = syntheticTypes
                      InterfaceCompletions = interfaceCompletions
                      ModuleLinkAt = fun range -> moduleLinks[moduleAt range]
                      BoundaryContracts = boundaryContracts
                      FunctionDeclarations = functionDeclarations
                      FunctionDeclarationsByName = functionDeclarationsByName
                      ImportedHeaders = importedHeaders
                      ImportedTemplateHeaders = importedTemplateHeaders
                      ImportedFunctionHeadersByName = importedFunctionHeadersByName
                      ConformanceDeclarations = conformanceDeclarations
                      CrossingState = crossingState }

                let bodyModule: BodyBinding.ModuleState =
                    { Declaration = declarationState
                      CompletedCleanupHeaders = completedCleanupHeaders
                      AuthenticatedProtocols = authenticatedProtocols
                      OwnedConstantNames = ownedConstantNames
                      CanonicalFixCandidates = canonicalFixCandidates
                      ClosureAuthorityFacts = closureAuthorityFacts
                      ExpressionInferenceFacts = expressionInferenceFacts
                      UnsafeOperations = unsafeOperations
                      PatternCallChecks = patternCallChecks
                      SyntheticTypeTemplates = syntheticTypeTemplates
                      SuspensionHolds = suspensionHolds
                      CancellationEdges = cancellationEdges
                      GeneratedFunctions = generatedFunctions
                      GeneratedEnvironments = generatedEnvironments
                      GenerativeSites = generativeSites }

                // Preparation returns before recursive constants execute. This is
                // the sole reverse edge from declaration completion into bodies;
                // no construction frame remains on the constant evaluation stack.
                let rec bindInitializer (request: InitializerRequest) : InitializerBindingResult =
                    let run = BodyBinding.prepareInitializer bodyModule bindInitializer request
                    run ()

                // Associated-type selection proves a conformance's Copy prerequisite by the
                // same structural check the bound checker uses.
                TypeNormalization.registerCopyProof
                    normalization
                    (DeclarationCompletion.isStructurallyCopy declarationState bindInitializer)

                let resolveLocalAlias =
                    DeclarationCompletion.resolveLocalAlias declarationState bindInitializer

                let requestApplication = DeclarationCompletion.requestApplication declarationState

                let requestApplicationCore =
                    DeclarationCompletion.requestApplicationCore declarationState

                let completeNominal =
                    DeclarationCompletion.completeNominal declarationState bindInitializer

                let completeInterface =
                    DeclarationCompletion.completeInterface declarationState bindInitializer

                let completeSignature =
                    DeclarationCompletion.completeSignature declarationState bindInitializer

                let materializeApplication =
                    DeclarationCompletion.materializeApplication declarationState

                let isMustDrop = DeclarationCompletion.isMustDrop declarationState bindInitializer

                let requireFfiValue =
                    DeclarationCompletion.requireFfiValue declarationState bindInitializer

                let completeExtern =
                    DeclarationCompletion.completeExtern declarationState bindInitializer

                let completeCollectionCleanup =
                    DeclarationCompletion.completeCollectionCleanup declarationState bindInitializer

                let appliedHeader = DeclarationCompletion.appliedHeader declarationState

                let completeConformance =
                    DeclarationCompletion.completeConformance declarationState bindInitializer

                let resolveConstant =
                    DeclarationCompletion.resolveConstant declarationState bindInitializer

                let applicationTemplateId =
                    DeclarationCompletion.applicationTemplateId declarationState

                let bindConstantRecipe =
                    DeclarationCompletion.bindConstantRecipeWithConstraints declarationState bindInitializer

                for alias in uniqueAliasHeaders do
                    match resolveLocalAlias alias with
                    | Ok _ -> ()
                    | Error problem -> errors.Add problem

                let allDefinitions =
                    uniqueHeaders
                    |> List.choose (fun header ->
                        match completeNominal header with
                        | Ok definition -> Some(header, definition)
                        | Error problems ->
                            errors.AddRange problems
                            None)

                // Every source nominal has its view now: settle the callable identities
                // interned by spelling before the nominal phase (aliases, for one).
                DeclarationCompletion.reconcileCallableIdentities declarationState
                declarationState.CallableIdentitiesSealed <- true

                let localAliases =
                    uniqueAliasHeaders
                    |> List.choose (fun alias -> resolveLocalAlias alias |> Result.toOption)

                let allDefinitions =
                    allDefinitions
                    |> List.map (fun (header, definition) ->
                        header,
                        DeclarationCompletion.completeNominal declarationState bindInitializer header
                        |> Result.defaultValue definition)

                let ordinaryTypes =
                    (importedTypes
                     |> List.filter (fun definition ->
                         importedTypeTemplates
                         |> List.exists (fun template -> template.Definition.TypeId = definition.TypeId)
                         |> not))
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then Some definition else None))

                let templates =
                    importedTypeTemplates
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then
                               None
                           else
                               Some
                                   { Definition = definition
                                     Parameters = header.Parameters
                                     Constraints =
                                       DeclarationCompletion.resolveConstraints
                                           declarationState
                                           bindInitializer
                                           (header.Parameters
                                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                                            |> Map.ofList)
                                           header.Syntax.Constraints
                                       |> Result.defaultValue [] }))

                for header in uniqueInterfaceHeaders do
                    match completeInterface header with
                    | Ok _ -> ()
                    | Error problems -> errors.AddRange problems

                if errors.Count > 0 then
                    Error(collected ())
                else
                    for declaration in functionDeclarations do
                        match completeSignature declaration with
                        | Ok header -> headers.Add header
                        | Error problems -> errors.AddRange problems

                    // Each module that imports a raw FFI function (from a dependency module, or an
                    // extern of another module of this package) needs its own RawFfi authority;
                    // each unauthorized importer is reported at its own import.
                    let importersOf (path: string) (name: string) =
                        tree.Modules
                        |> List.filter (fun module' ->
                            module'.Imports
                            |> List.exists (fun import' ->
                                (import'.Path |> List.map _.Text |> String.concat ".") = path
                                && import'.Members |> List.exists (fun member' -> member'.Text = name)))

                    let requireImporterAuthority (importers: ModuleSyntax list) (name: string) =
                        for importer in importers do
                            let importerName = PackageModules.name importer

                            if not (moduleAuthorized importerName) then
                                errors.Add(
                                    importStatementDiagnostic
                                        "SEM236"
                                        tree
                                        importer
                                        name
                                        $"module {importerName} imports raw FFI function '{name}' and requires authenticated RawFfi authority"
                                )

                    importedFunctions
                    |> List.filter _.Ffi.IsSome
                    |> List.iter (fun imported ->
                        // A dependency declaration key is `<package>/<module>/<kind>/<name>`; any other
                        // key is matched by name alone, so no importer escapes the check.
                        let importers =
                            match imported.DeclarationKey.Split('/') with
                            | [| _; path; _; _ |] -> importersOf path imported.Name
                            | _ ->
                                tree.Modules
                                |> List.filter (fun module' ->
                                    module'.Imports
                                    |> List.exists (fun import' ->
                                        import'.Members |> List.exists (fun member' -> member'.Text = imported.Name)))

                        let message =
                            $"import of raw FFI function '{imported.Name}' requires authenticated RawFfi authority"

                        match importers with
                        | [] when not rawFfiAuthorized -> errors.Add(packageDiagnostic "SEM236" message)
                        | _ -> requireImporterAuthority importers imported.Name)

                    for application in importedApplications do
                        match
                            importedTemplateHeaders
                            |> List.tryFind (fun template -> template.FunctionId = application.TemplateFunctionId)
                        with
                        | Some template ->
                            FunctionApplications.addDraft
                                functionApplicationState
                                { FunctionId = application.FunctionId
                                  BodyId = application.BodyId
                                  Template = template
                                  Arguments = application.Arguments
                                  GenerativeDomain = application.GenerativeDomain
                                  LocalIds = application.LocalIds }

                            FunctionApplications.addHeader
                                functionApplicationState
                                (template.FunctionId, application.Arguments)
                                (appliedHeader template application.Arguments application.FunctionId application.BodyId)
                        | None -> FunctionApplications.addInterface functionApplicationState application

                    // Ordinary heads are available before derive requirement inference.
                    // Generated heads remain finite equations until this fixed point
                    // finishes; they are then admitted by the same completion loop.
                    for syntax in tree.Conformances |> List.filter (derivation.Structural.ContainsKey >> not) do
                        match completeConformance syntax with
                        | Ok _ -> ()
                        | Error problems -> errors.AddRange problems

                    let deriveEquations =
                        derivation.Structural
                        |> Seq.choose (fun entry ->
                            let target, selector = entry.Value

                            let protocol =
                                match selector with
                                | "Eq" -> EqProtocol
                                | "Hash" -> HashProtocol
                                | _ -> OrdProtocol

                            let definition =
                                allDefinitions
                                |> List.tryFind (fun (header, _) -> obj.ReferenceEquals(header.Syntax, target))

                            match definition, Map.tryFind protocol authenticatedProtocols with
                            | Some(header, definition), Some interfaceId ->
                                let targetType =
                                    if header.Parameters.IsEmpty then
                                        header.TypeId
                                    else
                                        DeclarationCompletion.requestApplication
                                            declarationState
                                            header
                                            (header.Parameters |> List.map _.TypeId)

                                let fields =
                                    [ yield! definition.Fields |> List.map (fun field -> field.Name, field.Type)
                                      yield!
                                          definition.Cases
                                          |> List.collect (fun case ->
                                              case.Fields
                                              |> List.map (fun field -> case.Name + "." + field.Name, field.Type)) ]

                                let operations =
                                    fields
                                    |> List.map (fun (path, typeId) ->
                                        path,
                                        { Subject = typeId
                                          InterfaceId = interfaceId
                                          Arguments = [] })

                                let operations =
                                    if selector = "Eq" then
                                        operations
                                    else
                                        match Map.tryFind EqProtocol authenticatedProtocols with
                                        | Some eq ->
                                            ("Self",
                                             { Subject = targetType
                                               InterfaceId = eq
                                               Arguments = [] })
                                            :: operations
                                        | None -> operations

                                let equation: CompilerDerivation.RequirementEquation =
                                    { Syntax = entry.Key
                                      Target = targetType
                                      Parameters = header.Parameters
                                      Interface = interfaceId
                                      Operations = operations }

                                Some equation
                            | _ -> None)
                        |> Seq.toList

                    let deriveRules =
                        [ yield!
                              importedConformances
                              |> List.map (fun conformance ->
                                  let rule: TypeNormalization.ConformanceRule =
                                      { ConformanceId = conformance.ConformanceId
                                        Parent = conformance.ParentConformanceId
                                        Parameters = conformance.Parameters
                                        Target = conformance.TargetTypeId
                                        InterfaceId = conformance.InterfaceId
                                        Arguments = conformance.InterfaceArguments
                                        Prerequisites = conformance.Constraints
                                        AssociatedTypes = Some conformance.AssociatedTypes }

                                  rule)
                          yield!
                              ConformanceDeclarations.drafts conformanceDeclarations
                              |> Seq.map (fun draft ->
                                  let rule: TypeNormalization.ConformanceRule =
                                      { ConformanceId = draft.ConformanceId
                                        Parent = None
                                        Parameters = draft.Parameters
                                        Target = draft.TargetTypeId
                                        InterfaceId = draft.Interface.InterfaceId
                                        Arguments = draft.InterfaceArguments
                                        Prerequisites = draft.Constraints
                                        AssociatedTypes = None }

                                  rule) ]

                    CompilerDerivation.synthesizeRequirements
                        checkInferenceWork
                        typeCatalog
                        (fun bindings typeId -> DeclarationCompletion.substituteType declarationState bindings typeId)
                        deriveRules
                        deriveEquations
                        derivation
                    |> List.iter (fun (syntax, path, requirement) ->
                        let requiredInterface =
                            (InterfaceBinding.definitions interfaceCompletions).[requirement.InterfaceId].Name

                        errors.Add(
                            diagnostic
                                "SEM384"
                                tree
                                syntax.Range
                                $"derived '{syntax.Interface.Name.Value.Text}' field '{path}' lacks {requiredInterface} for {DeclarationCompletion.typeDisplay declarationState requirement.Subject}"
                        ))

                    for syntax in tree.Conformances |> List.filter derivation.Structural.ContainsKey do
                        match completeConformance syntax with
                        | Ok _ -> ()
                        | Error problems -> errors.AddRange problems

                    errors.AddRange(
                        ConformanceDeclarations.validateParents
                            conformanceDeclarations
                            normalization
                            typeCatalog
                            importedConformances
                            tree
                            derivation.FromCases
                    )

                    let resolveAssociatedTypes =
                        DeclarationCompletion.resolveAssociatedTypes
                            declarationState
                            bindInitializer
                            canonicalFixCandidates

                    let resolvedAssociatedTypes = Dictionary<ConformanceId, (string * TypeId) list>()

                    for conformance in (ConformanceDeclarations.drafts conformanceDeclarations) do
                        if
                            Map.tryFind IteratorProtocol authenticatedProtocols
                            <> Some conformance.Interface.InterfaceId
                        then
                            let types = resolveAssociatedTypes conformance None None None
                            resolvedAssociatedTypes[conformance.ConformanceId] <- types
                            TypeNormalization.completeAssociatedTypes normalization conformance.ConformanceId types

                    TypeNormalization.enableAssociatedSelection normalization

                    match
                        Map.tryFind RejectedType authenticatedTypes
                        |> Option.bind (fun typeId ->
                            uniqueHeaders @ importedTypeHeaders |> List.tryFind (_.TypeId >> (=) typeId))
                    with
                    | Some rejected when
                        rejected.Parameters.Length = 2
                        && (match TypeDefinitions.tryTemplate typeDefinitions rejected.TypeId with
                            | true, definition ->
                                definition.Kind = StructType
                                && definition.Fields.Length = 2
                                && definition.Fields[0].Name = "Value"
                                && definition.Fields[1].Name = "Error"
                            | _ -> false)
                        ->
                        applications
                        |> Seq.choose (fun application ->
                            match application.Template with
                            | BuiltinTemplate BuiltinList -> Some application.Arguments.Head
                            | _ -> None)
                        |> Seq.distinct
                        |> Seq.toList
                        |> List.iter (fun payload ->
                            requestApplication rejected [ payload; builtins.AllocError ] |> ignore)
                    | _ -> ()

                    match
                        (Map.tryFind RejectedType authenticatedTypes
                         |> Option.bind (fun typeId ->
                             uniqueHeaders @ importedTypeHeaders |> List.tryFind (_.TypeId >> (=) typeId))),
                        Map.tryFind CapacityErrorType authenticatedTypes
                    with
                    | Some rejected, Some capacityError when
                        rejected.Parameters.Length = 2
                        && (match TypeDefinitions.tryTemplate typeDefinitions rejected.TypeId with
                            | true, definition ->
                                definition.Kind = StructType
                                && definition.Fields.Length = 2
                                && definition.Fields[0].Name = "Value"
                                && definition.Fields[1].Name = "Error"
                            | _ -> false)
                        ->
                        applications
                        |> Seq.choose (fun application ->
                            match application.Template with
                            | BuiltinTemplate BuiltinSmallList -> Some application.Arguments.Head
                            | _ -> None)
                        |> Seq.distinct
                        |> Seq.toList
                        |> List.iter (fun payload -> requestApplication rejected [ payload; capacityError ] |> ignore)
                    | _ -> ()

                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinSmallList -> Some application.TypeId
                        | _ -> None)
                    |> Seq.toList
                    |> List.iter (fun smallList ->
                        requestApplicationCore (BuiltinTemplate BuiltinSmallListIterator) [ smallList ]
                        |> ignore)

                    applications
                    |> Seq.choose (fun application ->
                        match application.Template with
                        | BuiltinTemplate BuiltinShared -> Some application.Arguments.Head
                        | _ -> None)
                    |> Seq.toList
                    |> List.iter (fun payload ->
                        requestApplicationCore (BuiltinTemplate BuiltinWeak) [ payload ] |> ignore)


                    let mutable applicationIndex = 0

                    while applicationIndex < applications.Count do
                        materializeApplication applications[applicationIndex]
                        applicationIndex <- applicationIndex + 1

                    let erasedDefinitions =
                        (DeclarationContracts.erasedDrafts boundaryContracts)
                        |> Seq.map DeclarationContracts.definitionForErased
                        |> Seq.toList

                    let definitionsById =
                        Seq.concat
                            [ ordinaryTypes :> seq<_>
                              erasedDefinitions
                              TypeDefinitions.templates typeDefinitions
                              (TypeDefinitions.applications applicationDefinitions)
                              callableTypes
                              structuralAggregates ]
                        |> Seq.map (fun definition -> definition.TypeId, definition)
                        |> Map.ofSeq

                    let generativeFacts =
                        TypeDefinitions.generativeFacts
                            definitionsById
                            callableTypes
                            structuralAggregates
                            applicationsById
                            fixedArrays

                    for definition in (TypeDefinitions.applications applicationDefinitions) |> Seq.toList do
                        completeCollectionCleanup definition

                    for header in typeHeaders do
                        errors.AddRange(DeclarationContracts.typeAttributeProblems tree header)

                        if header.Syntax.Kind = ViewStructDeclaration && isMustDrop header.TypeId then
                            errors.Add(
                                diagnostic
                                    "SEM158"
                                    tree
                                    header.Syntax.Range
                                    "view types cannot carry MustDrop ownership"
                            )

                    for header in headers do
                        errors.AddRange(DeclarationContracts.functionAttributeProblems tree header)

                        errors.AddRange(
                            DeclarationContracts.generativeProblems
                                tree
                                generativeFacts
                                definitionsById
                                callableTypes
                                structuralAggregates
                                header
                        )

                        errors.AddRange(DeclarationContracts.executionProblems tree header)

                        match DeclarationContracts.trustedContract tree builtins definitionsById header with
                        | Error problem -> errors.Add problem
                        | Ok None -> ()
                        | Ok(Some reason) ->
                            let declaration =
                                match header.OwnerTypeId with
                                | Some owner ->
                                    typeHeaders
                                    |> Seq.tryFind (fun type' ->
                                        type'.TypeId = owner
                                        || (match applicationsById.TryGetValue owner with
                                            | true, { Template = DeclaredTemplate application } ->
                                                application = type'.TypeId
                                            | _ -> false))
                                    |> Option.map (fun owner ->
                                        Ffi.trustedMemberKey
                                            rawFfiPackage
                                            (moduleAt header.Syntax.Range)
                                            owner.Name
                                            header.Name)
                                    |> Option.defaultValue ""
                                | None ->
                                    Ffi.trustedFunctionKey rawFfiPackage (moduleAt header.Syntax.Range) header.Name

                            unsafeOperations.Add
                                { Category = TrustedIntrinsic
                                  Reason = reason
                                  EnclosingDeclaration = header.Name
                                  Authority =
                                    trustedAuthority |> Option.bind (Ffi.trustedEvidence rawFfiPackage declaration)
                                  Origin = header.Syntax.Range }

                    DeclarationCompletion.publishCleanupTargets declarationState bindInitializer completedCleanupHeaders

                    errors.AddRange(DeclarationIndex.duplicateFunctionProblems tree headers)

                    for definition in Seq.append ordinaryTypes (TypeDefinitions.applications applicationDefinitions) do
                        errors.AddRange(TypeDefinitions.storageProblems tree builtins definition)

                    for header in headers do
                        errors.AddRange(TypeDefinitions.headerStorageProblems tree builtins definitionsById header)

                    let genericParameterIds =
                        (uniqueHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (importedTypeTemplates |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (uniqueAliasHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (importedTypeAliases |> List.collect _.Parameters |> List.map _.TypeId)
                        @ (headers |> Seq.collect _.GenericParameters |> Seq.map _.TypeId |> Seq.toList)
                        @ (importedTemplates |> List.collect _.GenericParameters |> List.map _.TypeId)
                        @ ((ConformanceDeclarations.drafts conformanceDeclarations)
                           |> Seq.collect _.Parameters
                           |> Seq.map _.TypeId
                           |> Seq.toList)
                        @ (importedConformances |> List.collect _.Parameters |> List.map _.TypeId)
                        @ ((InterfaceBinding.drafts interfaceCompletions)
                           |> Seq.collect (fun interface' ->
                               interface'.SelfTypeId
                               :: ((interface'.Parameters |> List.map _.TypeId)
                                   @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                                   @ (interface'.AssociatedConstructors
                                      |> List.map (fun (_, parameter, _) -> parameter.TypeId))
                                   @ (interface'.Methods
                                      |> List.collect (fun method' -> method'.GenericParameters |> List.map _.TypeId))))
                           |> Seq.toList)
                        |> Set.ofList

                    // RS1-RS3 (RECURSIVE-STORAGE-001): recursive types at the declarations and
                    // request syntaxes of this package. Declarations are checked here; body
                    // requests and Box constructions are checked again after body binding.
                    let cleanupOwners =
                        Seq.concat [ headers :> seq<FunctionHeader>; importedHeaders; importedTemplateHeaders ]
                        |> Seq.filter _.IsCleanup
                        |> Seq.choose _.OwnerTypeId
                        |> Set.ofSeq

                    let ownerTemplate typeId =
                        match applicationsById.TryGetValue typeId with
                        | true, { Template = DeclaredTemplate template } -> Some template
                        | _ -> None

                    let recursiveTypeFacts
                        definitions
                        boxConstructions
                        suspensionHolds
                        : TypeDefinitions.RecursiveTypeFacts =
                        { Tree = tree
                          Builtins = builtins
                          Definitions = definitions
                          FixedArrays = fixedArrays |> Seq.map (fun array -> array.TypeId, array) |> Map.ofSeq
                          Applications = applicationsById
                          TemplateParameters =
                            templates
                            |> List.map (fun template ->
                                template.Definition.TypeId, template.Parameters |> List.map _.TypeId)
                            |> Map.ofList
                          ConstantParameter =
                            fun typeId ->
                                match SemanticTypeCatalog.tryConstantArgument typeCatalog typeId with
                                | Some { Term = { Expression = ScalarParameter parameter } } -> Some parameter
                                | _ -> None
                          Declarations =
                            allDefinitions
                            |> List.map (fun (header, definition) -> header.TypeId, header.Name, definition.Origin)
                          LocalTypes = names.LocalTypeIds
                          IsUnbounded =
                            fun typeId ->
                                genericParameterIds.Contains typeId
                                || declarationState.GrowingApplications.Contains typeId
                                || (match applicationsById.TryGetValue typeId with
                                    | true, { Template = ParameterTemplate _ | AssociatedTemplate _ } -> true
                                    | _ -> false)
                          HasCleanupTarget =
                            fun typeId ->
                                cleanupOwners.Contains typeId
                                || (ownerTemplate typeId |> Option.exists cleanupOwners.Contains)
                          RequestSyntaxes =
                            fun typeId ->
                                typeId :: InstantiationGrowth.ancestors declarationState.TypeGrowth typeId
                                |> List.collect (fun demander ->
                                    match applicationsById.TryGetValue demander with
                                    | true, application -> application.Requests
                                    | _ -> [])
                                |> List.distinct
                          MustDropScopes =
                            headers
                            |> Seq.choose (fun header ->
                                let permitted = GenericBounds.mustDropSubjects header.Constraints

                                if permitted.IsEmpty then
                                    None
                                else
                                    Some(header.Syntax.Range, permitted))
                            |> Seq.toList
                          BoxConstructions = boxConstructions
                          SuspensionHolds = suspensionHolds
                          Describe = DeclarationCompletion.typeDisplay declarationState }

                    errors.AddRange(TypeDefinitions.recursiveTypeProblems (recursiveTypeFacts definitionsById [] []))

                    let definitionsById =
                        (definitionsById |> Map.toList)
                        @ (foreignFunctionTypes
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        @ (callableTypes
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        @ (structuralAggregates
                           |> Seq.map (fun definition -> definition.TypeId, definition)
                           |> Seq.toList)
                        |> Map.ofList

                    Seq.append headers (FunctionApplications.headers functionApplicationState)
                    |> Seq.choose (TypeDefinitions.scopedResultProblem tree definitionsById)
                    |> Seq.iter errors.Add

                    DeclarationCompletion.validateInterfaceApplicationResults declarationState definitionsById

                    for header in headers |> Seq.filter _.CExported do
                        errors.AddRange(DeclarationContracts.exportHeaderProblems tree header)

                        for index, parameterType in header.ParameterTypes |> List.indexed do
                            match
                                DeclarationContracts.exportParameterProblem
                                    tree
                                    header
                                    index
                                    (requireFfiValue parameterType)
                            with
                            | Some problem -> errors.Add problem
                            | None -> ()

                        match
                            DeclarationContracts.exportResultProblem tree header (requireFfiValue header.ResultType)
                        with
                        | Some problem -> errors.Add problem
                        | None -> ()

                    let localExternFunctions =
                        headers
                        |> Seq.filter (fun header ->
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "extern"))
                        |> Seq.choose (fun header ->
                            match completeExtern header with
                            | Ok bound -> Some bound
                            | Error problems ->
                                errors.AddRange problems
                                None)
                        |> Seq.toList

                    // C symbols share one namespace, whichever modules declare them. A symbol is
                    // defined by at most one C export (two in one module are one name declared twice,
                    // SEM370 from ModuleScope; in two modules, SEM372), and every extern or export naming it agrees on
                    // its signature, calling convention and (between externs) native key.
                    let externHeaders =
                        headers
                        |> Seq.filter (fun header ->
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "extern"))
                        |> Seq.map (fun header -> header.FunctionId, header)
                        |> Map.ofSeq

                    let symbols =
                        [ for extern' in localExternFunctions do
                              match Map.tryFind extern'.FunctionId externHeaders, extern'.Ffi with
                              | Some header, Some ffi ->
                                  yield
                                      extern'.LinkName,
                                      header.Syntax.Range,
                                      false,
                                      (extern'.ParameterModes,
                                       extern'.ParameterTypes,
                                       extern'.ResultType,
                                       ffi.Convention),
                                      Some ffi.NativeDependency
                              | _ -> ()
                          for header in headers |> Seq.filter _.CExported do
                              yield
                                  header.Name,
                                  header.Syntax.Range,
                                  true,
                                  (header.ParameterModes, header.ParameterTypes, header.ResultType, C),
                                  None ]

                    for symbol, declarations in symbols |> List.groupBy (fun (symbol, _, _, _, _) -> symbol) do
                        match declarations |> List.sortBy (fun (_, range: TextRange, _, _, _) -> range.Start) with
                        | (_,
                           firstRange,
                           firstExport,
                           (firstModes, firstTypes, firstResult, firstConvention),
                           firstDependency) :: rest ->
                            // Two C exports of one symbol in one module are one name declared twice
                            // (SEM370); in two modules they are two definitions of one symbol.
                            let firstDefinition =
                                declarations
                                |> List.sortBy (fun (_, range: TextRange, _, _, _) -> range.Start)
                                |> List.tryFind (fun (_, _, export, _, _) -> export)

                            for _, range, export, _, _ in rest do
                                match firstDefinition with
                                | Some(_, definition, _, _, _) when
                                    export
                                    && definition <> range
                                    && not (ModuleScope.sameModule scope definition range)
                                    ->
                                    errors.Add(
                                        diagnostic
                                            "SEM372"
                                            tree
                                            range
                                            $"C symbol '{symbol}' is exported by {ModuleScope.describeAt scope range} and by {ModuleScope.describeAt scope definition}; a C symbol has one definition"
                                    )
                                | _ -> ()

                            for _, range, _, (modes, types, result, convention), dependency in
                                rest |> List.filter (fun (_, _, export, _, _) -> not (firstExport && export)) do
                                let differences =
                                    [ if modes <> firstModes || types <> firstTypes || result <> firstResult then
                                          "signature"
                                      if convention <> firstConvention then
                                          "calling convention"
                                      if
                                          firstDependency.IsSome && dependency.IsSome && dependency <> firstDependency
                                      then
                                          "native key" ]

                                if not differences.IsEmpty then
                                    let described = String.concat ", " differences

                                    errors.Add(
                                        diagnostic
                                            "SEM372"
                                            tree
                                            range
                                            $"C symbol '{symbol}' is declared by {ModuleScope.describeAt scope range} and by {ModuleScope.describeAt scope firstRange} with a different {described}; C symbols share one namespace"
                                    )
                        | [] -> ()

                    // A local extern imported by another module of the package.
                    for header in headers do
                        if
                            header.Syntax.Attributes
                            |> List.exists (fun attribute -> attribute.Text = "extern")
                        then
                            requireImporterAuthority
                                (importersOf (moduleAt header.Syntax.Range) header.Name)
                                header.Name

                    let allImportedFunctions = importedFunctions @ localExternFunctions

                    if errors.Count > 0 then
                        Error(collected ())
                    else

                        syntheticHeaders.AddRange importedTemplateHeaders

                        for KeyValue((owner, name), syntax) in DeclarationIndex.constantSources constantDeclarations do
                            match resolveConstant (ConstantOwner.typeId owner) name syntax.Range with
                            | Ok _ -> ()
                            | Error problem -> errors.Add problem

                        // Draft signatures can be used during initializer binding; only completed
                        // typed scalar recipes enter conformance specialization and projection.
                        let semanticInterfaces =
                            (InterfaceBinding.drafts interfaceCompletions)
                            |> Seq.choose (fun draft ->
                                let values =
                                    draft.AssociatedConsts
                                    |> List.map (fun (name, typeId, pending) ->
                                        match pending with
                                        | None -> Ok(name, typeId, None)
                                        | Some(NormalizedDefault value) -> Ok(name, typeId, Some value)
                                        | Some(DefaultInitializer syntax) ->
                                            bindConstantRecipe
                                                draft.Constraints
                                                None
                                                (Map.empty,
                                                 draft.Parameters,
                                                 (("Self", draft.SelfTypeId)
                                                  :: (draft.Parameters
                                                      |> List.map (fun parameter -> parameter.Name, parameter.TypeId))
                                                  |> Map.ofList),
                                                 None,
                                                 (Some typeId),
                                                 syntax,
                                                 (expressionRange syntax))
                                            |> Result.map (fun value -> name, typeId, Some value))

                                let problems =
                                    values
                                    |> List.choose (function
                                        | Error problem -> Some problem
                                        | Ok _ -> None)

                                errors.AddRange problems

                                if problems.IsEmpty then
                                    Some(
                                        InterfaceBinding.withInterfaceConstants
                                            (values |> List.choose Result.toOption)
                                            draft
                                    )
                                else
                                    None)
                            |> Seq.toList

                        semanticInterfaces |> List.iter registerConstantDefaults

                        if errors.Count = 0 then
                            DeclarationCompletion.completeConformanceConstants
                                declarationState
                                bindInitializer
                                resolvedAssociatedTypes
                                (semanticInterfaces
                                 |> List.map (fun value -> value.InterfaceId, value)
                                 |> Map.ofList)

                        if errors.Count > 0 then
                            Error(collected ())
                        else
                            // Nominal choices must be available to body failure conversion.
                            // Applications remain ordinary queued templates; body binding
                            // below supplies implementations before materialization.
                            let semanticInterfacesById =
                                semanticInterfaces
                                |> List.map (fun value -> value.InterfaceId, value)
                                |> Map.ofList

                            DeclarationCompletion.fulfillConformances
                                declarationState
                                bindInitializer
                                authenticatedProtocols
                                canonicalFixCandidates
                                resolvedAssociatedTypes
                                semanticInterfacesById

                            let synthesizedFunctionIds =
                                finiteScalarFunctions
                                |> Seq.map (fun function' -> function'.FunctionId)
                                |> Set.ofSeq

                            // IT4: private bare-`fails` bodies infer their normalized failure
                            // sets before any body binds against those contracts. Each round
                            // rebinds every inferred body under the current provisional
                            // contracts; members only accumulate, so the rounds reach a fixed
                            // point for recursive and mutually recursive groups.
                            let inferredFailures =
                                headers
                                |> Seq.filter (fun header -> header.Syntax.InferredFailure.IsSome)
                                |> Seq.map _.FunctionId
                                |> Seq.toList

                            if not inferredFailures.IsEmpty then
                                let catalog = declarationState.TypeCatalog
                                let rejected = HashSet<FunctionId>()
                                let mutable changed = true
                                let mutable rounds = 0

                                while changed && rounds < InferredFailureRoundLimit do
                                    changed <- false
                                    rounds <- rounds + 1

                                    for functionId in inferredFailures do
                                        if not (rejected.Contains functionId) then
                                            let index = headers.FindIndex(fun header -> header.FunctionId = functionId)
                                            let header = headers[index]

                                            match BodyBinding.inferFailureMembers bodyModule bindInitializer header with
                                            | Error _ -> rejected.Add functionId |> ignore
                                            | Ok(members, next) ->
                                                declarationState.Context <-
                                                    SemanticContext.merge declarationState.Context next

                                                let previous =
                                                    header.FailureType
                                                    |> Option.map (fun failure ->
                                                        SemanticTypeCatalog.tryFailureSet catalog failure
                                                        |> Option.defaultValue [ failure ])
                                                    |> Option.defaultValue []

                                                let failure =
                                                    match List.distinct (previous @ members) with
                                                    | [] -> None
                                                    | values ->
                                                        Some(
                                                            DeclarationCompletion.requestFailureSet
                                                                declarationState
                                                                values
                                                        )

                                                if failure <> header.FailureType then
                                                    changed <- true
                                                    let updated = { header with FailureType = failure }
                                                    headers[index] <- updated

                                                    FunctionSignatures.replaceInferredFailure
                                                        declarationState.FunctionSignatures
                                                        updated

                                if changed then
                                    for functionId in inferredFailures do
                                        let header = headers.Find(fun header -> header.FunctionId = functionId)

                                        header.Syntax.InferredFailure
                                        |> Option.iter (fun range ->
                                            errors.Add(
                                                diagnostic
                                                    "SEM413"
                                                    tree
                                                    range
                                                    $"bare 'fails' inference of '{header.Name}' does not reach a fixed point within {InferredFailureRoundLimit} rounds"
                                            ))

                            for header in
                                headers
                                |> Seq.filter (fun header ->
                                    not (synthesizedFunctionIds.Contains header.FunctionId)
                                    && (header.Syntax.Attributes
                                        |> List.exists (fun attribute -> attribute.Text = "extern")
                                        |> not)) do
                                let bound =
                                    (runPreparedDefinition (BodyBinding.prepareFunction bodyModule bindInitializer))
                                        header

                                match bound with
                                | Ok(FunctionBodyBinding function', thunks, next) ->
                                    if header.GenericParameters.IsEmpty then
                                        functions.Add function'
                                    else
                                        functionTemplates.Add
                                            { Function = function'
                                              Parameters = header.GenericParameters
                                              GenerativeParameter = header.GenerativeParameter
                                              Constraints = header.Constraints }

                                    for thunk, parameters, thunkHeader in thunks do
                                        syntheticHeaders.Add thunkHeader

                                        if parameters.IsEmpty then
                                            functions.Add thunk
                                        else
                                            functionTemplates.Add
                                                { Function = thunk
                                                  Parameters = parameters
                                                  GenerativeParameter = None
                                                  Constraints = thunkHeader.Constraints }

                                    declarationState.Context <- SemanticContext.merge declarationState.Context next
                                | Ok(ConstantInitializerBinding _, _, _) ->
                                    invalidOp "function binding returned a constant initializer"
                                | Error problems -> errors.AddRange problems

                            for KeyValue(conformanceId, (method', payload)) in
                                ConformanceDeclarations.defaults conformanceDeclarations do
                                // Body binding owns a forked semantic context. Allocate the generated
                                // implementation only after ordinary bodies have merged their IDs so the
                                // private witness cannot collide with a user local/function/body identity.
                                let functionId, next = SemanticContext.addFunction declarationState.Context
                                declarationState.Context <- next
                                let bodyId, next = SemanticContext.addBody declarationState.Context
                                declarationState.Context <- next
                                let parameterLocal, next = SemanticContext.addLocal declarationState.Context
                                declarationState.Context <- next
                                let resultLocal, next = SemanticContext.addLocal declarationState.Context
                                declarationState.Context <- next

                                // A `must_drop` callable payload is a MustDrop parameter: the
                                // witness disposes of it through its environment cleanup (CE5).
                                let callableDisposal =
                                    match SemanticTypeCatalog.tryCallable declarationState.TypeCatalog payload with
                                    | Some contract when contract.MustDrop ->
                                        let cleanupId, next = SemanticContext.addCleanup declarationState.Context
                                        declarationState.Context <- next
                                        let heldLocal, next = SemanticContext.addLocal declarationState.Context
                                        declarationState.Context <- next
                                        Some(cleanupId, heldLocal)
                                    | _ -> None

                                functions.Add(
                                    ConformanceBinding.defaultNoopImplementation
                                        builtins.Unit
                                        conformanceId
                                        method'
                                        payload
                                        functionId
                                        bodyId
                                        parameterLocal
                                        resultLocal
                                        callableDisposal
                                )

                                ConformanceDeclarations.registerDefaultBinding
                                    declarationState.ConformanceDeclarations
                                    conformanceId
                                    method'
                                    functionId

                            while applicationIndex < applications.Count do
                                materializeApplication applications[applicationIndex]
                                applicationIndex <- applicationIndex + 1

                            let templatesByFunctionId =
                                functionTemplates
                                |> Seq.map (fun template -> template.Function.FunctionId, template.Function)
                                |> Map.ofSeq

                            let dependencyBodies =
                                templatesByFunctionId
                                |> Map.fold
                                    (fun bodies identity body ->
                                        Map.add identity (BoundFlow.executionDependencies body) bodies)
                                    imports.ExecutionBodies

                            let templateHeadersByFunctionId =
                                Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      syntheticHeaders :> seq<FunctionHeader>
                                      importedTemplateHeaders ]
                                |> Seq.map (fun header -> header.FunctionId, header)
                                |> Map.ofSeq

                            let semanticInterfacesById =
                                semanticInterfaces
                                |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                                |> Map.ofSeq

                            // Default witnesses now exist; complete the conformances
                            // that waited for them, then check the whole set once.
                            DeclarationCompletion.fulfillConformances
                                declarationState
                                bindInitializer
                                authenticatedProtocols
                                canonicalFixCandidates
                                resolvedAssociatedTypes
                                semanticInterfacesById

                            let semanticConformances =
                                DeclarationCompletion.checkConformanceContracts declarationState semanticInterfacesById

                            // Startup selects the same nominal methods and cleanup roles as source calls.
                            for main in Seq.toList functions do
                                if
                                    main.Name = "Main"
                                    && main.OwnerTypeId.IsNone
                                    && main.FailureType.IsSome
                                    && declarationState.ModuleAt main.Origin = moduleName
                                then
                                    let header = headers |> Seq.find (fun header -> header.FunctionId = main.FunctionId)

                                    match
                                        EntryFailureBinding.prepare
                                            declarationState
                                            bindInitializer
                                            authenticatedTypes
                                            authenticatedProtocols
                                            completedCleanupHeaders
                                            header
                                            main
                                    with
                                    | Ok(generated, plan) ->
                                        entryFailureReports[main.FunctionId] <- plan

                                        for contract, body in generated do
                                            syntheticHeaders.Add contract
                                            functions.Add body
                                    | Error problem -> errors.Add problem

                            // A concrete body's interface call selects its
                            // implementation under the identity substitution; a
                            // generic conformance's implementation is an
                            // application only this demand requests.
                            for function' in Seq.toList functions do
                                DeclarationCompletion.completeInterfaceCallDependencies
                                    declarationState
                                    bindInitializer
                                    function'.FunctionId
                                    None
                                    function'.Origin
                                    Map.empty
                                    []
                                    function'.Body.Statements
                                    semanticInterfacesById
                                    semanticConformances

                            let mutable functionApplicationIndex = 0

                            while functionApplicationIndex < FunctionApplications.count functionApplicationState do
                                let caller =
                                    FunctionApplications.item functionApplicationState functionApplicationIndex

                                if caller.Arguments.Length = caller.Template.GenericParameters.Length then
                                    match Map.tryFind caller.Template.FunctionId dependencyBodies with
                                    | None -> ()
                                    | Some dependencies ->
                                        DeclarationCompletion.completeFunctionApplicationDependencies
                                            declarationState
                                            bindInitializer
                                            caller
                                            dependencies
                                            (Map.tryFind caller.Template.FunctionId templatesByFunctionId)
                                            templateHeadersByFunctionId
                                            semanticInterfacesById
                                            semanticConformances

                                functionApplicationIndex <- functionApplicationIndex + 1

                            while applicationIndex < applications.Count do
                                materializeApplication applications[applicationIndex]
                                applicationIndex <- applicationIndex + 1

                            for application in (FunctionApplications.drafts functionApplicationState) do
                                match Map.tryFind application.Template.FunctionId templatesByFunctionId with
                                | None -> ()
                                | Some template ->
                                    let locals = FunctionApplications.localIds template

                                    application.LocalIds <-
                                        locals
                                        |> List.map (fun local ->
                                            let replacement, next = SemanticContext.addLocal declarationState.Context
                                            declarationState.Context <- next
                                            local, replacement)

                            // Body binding can materialize types that no declaration signature requests.
                            let definitionsById =
                                Seq.concat
                                    [ definitionsById.Values :> seq<_>
                                      (TypeDefinitions.applications applicationDefinitions)
                                      foreignFunctionTypes
                                      callableTypes
                                      structuralAggregates
                                      syntheticTypes
                                      (DeclarationContracts.erasedDrafts boundaryContracts)
                                      |> Seq.map DeclarationContracts.definitionForErased ]
                                |> Seq.map (fun definition -> definition.TypeId, definition)
                                |> Map.ofSeq

                            // RS2 after body binding: applications that bodies requested, and the
                            // template rule's Box constructions and suspension holds in template
                            // bodies. One walk over each body finds the Box constructions and the
                            // arguments of each awaited call (amendment K42): the caller's frame
                            // holds them until the callee starts, so a cancellation at that
                            // suspension reclaims them; an `await for` step's call holds the loop's
                            // iterator. A place read lends its binding, whose availability the
                            // binder records. An owned operand evaluated before an await in an
                            // enclosing call or construction is already SEM173 (an owning transfer
                            // must follow every operation that can exit) or SEM166.
                            let boxConstructions = ResizeArray<TypeId * TextRange>()
                            let argumentHolds = ResizeArray<TypeId * string * TextRange>()

                            let rec placeRead (expression: BoundExpression) =
                                match expression.Kind with
                                | BoundLocal _ -> true
                                | BoundField(inner, _) -> placeRead inner
                                | BoundPass(_, mode, _, _, inner) when mode <> Take -> placeRead inner
                                | _ -> false

                            for function' in Seq.append functions (functionTemplates |> Seq.map _.Function) do
                                let pending =
                                    Stack<BoundExpression>(
                                        function'.Body.Statements |> List.collect BoundFlow.statementExpressions
                                    )

                                while pending.Count > 0 do
                                    let expression = pending.Pop()

                                    match expression.Kind with
                                    | BoundBoxCreate(payload, _, _) when
                                        not (SyntheticOrigin.isSynthetic expression.Origin)
                                        ->
                                        boxConstructions.Add((payload, expression.Origin))
                                    | BoundAwait(site, operand) ->
                                        for argument in BoundFlow.expressionChildren operand do
                                            match site with
                                            | AwaitForProtocol _ ->
                                                argumentHolds.Add(
                                                    (argument.Type, "the 'await for' iterator", expression.Origin)
                                                )
                                            | ExplicitAwait when not (placeRead argument) ->
                                                argumentHolds.Add(
                                                    (argument.Type, "an argument of the awaited call", expression.Origin)
                                                )
                                            | ExplicitAwait -> ()
                                    | _ -> ()

                                    for child in BoundFlow.expressionChildren expression do
                                        pending.Push child

                            let recursiveProblems =
                                TypeDefinitions.recursiveTypeProblems (
                                    recursiveTypeFacts
                                        definitionsById
                                        (List.ofSeq boxConstructions)
                                        (List.ofSeq suspensionHolds @ List.ofSeq argumentHolds)
                                )

                            errors.AddRange recursiveProblems

                            // One report per suspension point (decision EI-CANCEL-MUSTDROP): K42's
                            // SEM150 there takes precedence over the cancellation exit's SEM170,
                            // because `use` cannot register recursive storage without an exact
                            // cleanup.
                            let recursiveSites = recursiveProblems |> List.choose _.Range |> Set.ofList

                            cancellationEdges
                            |> Seq.filter (fun problem ->
                                problem.Range |> Option.forall (recursiveSites.Contains >> not))
                            |> errors.AddRange

                            let closureEnvironmentTemplates =
                                Seq.append
                                    importedClosureEnvironmentTemplates
                                    (syntheticTypeTemplates |> Seq.map (fun template -> template.Definition.TypeId))
                                |> Set.ofSeq

                            Seq.append
                                (allDefinitions |> Seq.map snd)
                                (TypeDefinitions.applications applicationDefinitions)
                            |> Seq.iter (fun definition ->
                                errors.AddRange(
                                    TypeDefinitions.scopedStorageProblems
                                        tree
                                        builtins
                                        applicationsById
                                        closureEnvironmentTemplates
                                        definitionsById
                                        definition
                                ))

                            functions.AddRange collectionCleanupFunctions
                            functions.AddRange finiteScalarFunctions

                            let allBoundFunctions =
                                Seq.append functions (functionTemplates |> Seq.map _.Function) |> Seq.toList

                            let functionsById =
                                allBoundFunctions
                                |> Seq.map (fun function' -> function'.FunctionId, function')
                                |> Map.ofSeq

                            let applicationTemplatesById =
                                (FunctionApplications.drafts functionApplicationState)
                                |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
                                |> Map.ofSeq


                            let summaryFunctionIds, summaryDependents =
                                FunctionSummaries.dependencies functionsById applicationTemplatesById


                            let cleanupSummary =
                                FunctionSummaries.createCleanup
                                    functionsById
                                    applicationTemplatesById
                                    ((FunctionApplications.interfaces functionApplicationState)
                                     |> Seq.map (fun application ->
                                         application.FunctionId, application.TemplateFunctionId)
                                     |> Map.ofSeq)
                                    semanticInterfaces
                                    allImportedFunctions
                                    importedTemplates

                            // EL1 seal (CALLABLE-IDENTITY-EL1-001, K4a): every callable identity
                            // is keyed by its completed reading; a provisional spelling key that
                            // survived reconciliation would split one type, so fail closed.
                            if not (SemanticTypeCatalog.unsettledCallables typeCatalog builtins).IsEmpty then
                                invalidOp "EL1 callable identity seal found a provisional callable identity"

                            let effectSummary = FunctionSummaries.createEffects cleanupSummary typeCatalog

                            FunctionSummaries.solveExits effectSummary summaryFunctionIds summaryDependents

                            FunctionSummaries.validatePatternCalls effectSummary errors patternCallChecks

                            FunctionSummaries.solveEffects effectSummary summaryFunctionIds summaryDependents

                            let exitCeilings =
                                FunctionSummaries.validateEffects
                                    effectSummary
                                    tree
                                    errors
                                    (Seq.concat
                                        [ headers :> seq<FunctionHeader>
                                          collectionCleanupHeaders :> seq<FunctionHeader>
                                          syntheticHeaders :> seq<FunctionHeader> ])
                                    allBoundFunctions
                                    semanticConformances
                                    semanticInterfacesById

                            FunctionSummaries.validateNoAllocCeilings
                                effectSummary
                                tree
                                errors
                                exitCeilings
                                allBoundFunctions
                                semanticConformances
                                semanticInterfacesById

                            let summaryCopyBound =
                                FunctionSummaries.summaryCopyBounds functionTemplates semanticConformances

                            let analyses, summaries =
                                FunctionSummaries.analyzeTake
                                    effectSummary
                                    declarationState
                                    definitionsById
                                    fixedArrays
                                    summaryCopyBound
                                    allBoundFunctions
                                    semanticConformances

                            let publication: FunctionSummaries.PublicationInputs =
                                { Effects = effectSummary
                                  Tree = tree
                                  Errors = errors
                                  Builtins = builtins
                                  Definitions = definitionsById
                                  Arrays = fixedArrays
                                  CopyBound = summaryCopyBound
                                  Ceilings = exitCeilings
                                  Analyses = analyses
                                  Summaries = summaries }

                            let finalizeFunction = FunctionSummaries.finalizeFunction publication

                            let effectFinalizedFunctions = functions |> Seq.map finalizeFunction |> Seq.toList

                            let effectFinalizedFunctionTemplates =
                                functionTemplates
                                |> Seq.map (fun template ->
                                    { template with
                                        Function = finalizeFunction template.Function })
                                |> Seq.toList

                            FunctionSummaries.validateGenerativeDispositions
                                tree
                                errors
                                generativeFacts
                                effectFinalizedFunctionTemplates

                            let finalizedFunctions, finalizedFunctionTemplates =
                                ExecutionBinding.finalize
                                    { Tree = tree
                                      Errors = errors
                                      Catalog = typeCatalog
                                      Headers =
                                        Seq.concat
                                            [ headers :> seq<FunctionHeader>
                                              collectionCleanupHeaders :> seq<FunctionHeader>
                                              syntheticHeaders :> seq<FunctionHeader> ]
                                      Applications = FunctionApplications.drafts functionApplicationState
                                      SelectedCalls = FunctionApplications.executionCalls functionApplicationState
                                      SubstituteType =
                                        fun substitution typeId ->
                                            DeclarationCompletion.substituteType declarationState substitution typeId
                                      CanonicalFixCandidates = canonicalFixCandidates
                                      FunctionsById = functionsById
                                      Imports = allImportedFunctions
                                      ImportedTemplates = importedTemplates
                                      ImportedBodies = imports.ExecutionBodies
                                      Interfaces = semanticInterfaces
                                      InterfacesById = semanticInterfacesById
                                      Conformances = semanticConformances }
                                    effectFinalizedFunctions
                                    effectFinalizedFunctionTemplates

                            let finalizedInterfaces =
                                FunctionSummaries.finalizeInterfaces publication semanticInterfaces semanticConformances

                            let canonicalDisjointFunctionId =
                                let authorized =
                                    canonicalStdAuthority
                                    |> Option.exists (
                                        Ffi.authorizeCanonicalStd
                                            rawFfiPackage
                                            (AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType)
                                    )

                                // The canonical function is keyed by its own declaring module (MD1),
                                // never by the package's primary module.
                                if authorized then
                                    let canonicalKey =
                                        Ffi.trustedFunctionKey rawFfiPackage "Std.Kernel" "GetDisjointMut"

                                    let canonicalSourceIds =
                                        functionDeclarations
                                        |> List.choose (fun declaration ->
                                            if declaration.Owner.IsNone then
                                                declaration.Syntax.Name
                                                |> Option.map (fun name ->
                                                    Ffi.trustedFunctionKey
                                                        rawFfiPackage
                                                        (moduleAt declaration.Syntax.Range)
                                                        name.Text,
                                                    declaration.FunctionId)
                                            else
                                                None)
                                        |> List.choose (fun (key, functionId) ->
                                            if key = canonicalKey then Some functionId else None)
                                        |> Set.ofList

                                    let errorType = Map.tryFind DisjointIndexErrorType authenticatedTypes

                                    [ yield! finalizedFunctions
                                      yield! finalizedFunctionTemplates |> List.map _.Function ]
                                    |> List.tryFind (fun function' ->
                                        canonicalSourceIds.Contains function'.FunctionId
                                        && function'.FailureType = errorType)
                                    |> Option.map _.FunctionId
                                else
                                    None

                            for draft in (DeclarationContracts.opaqueDrafts boundaryContracts) do
                                if draft.ImplementerTypeId.IsNone then
                                    errors.Add(
                                        diagnostic
                                            "SEM186"
                                            tree
                                            draft.Interface.Origin
                                            "opaque return has no verified concrete implementer"
                                    )

                            // Every published closure environment was allocated by a closure the
                            // body walk named (ID1): an inference round's environments are rolled back.
                            // One environment per closure origin: HIR's per-module name check exempts
                            // environments (HirTypeModules), so their origins are their uniqueness.
                            let originated = generatedEnvironments |> Seq.map fst |> Set.ofSeq

                            generatedEnvironments
                            |> Seq.countBy snd
                            |> Seq.filter (fun (_, count) -> count > 1)
                            |> Seq.iter (fun (origin, _) ->
                                let range =
                                    headers
                                    |> Seq.tryFind (fun header -> header.FunctionId = origin.Declaration)
                                    |> Option.map _.Syntax.Range
                                    |> Option.defaultValue (TextRange.create 0 0)

                                errors.Add(
                                    diagnostic
                                        "SEM420"
                                        tree
                                        range
                                        "compiler invariant: two closure environments share one generated origin"
                                ))

                            Seq.append syntheticTypes (syntheticTypeTemplates |> Seq.map _.Definition)
                            |> Seq.filter (fun definition -> not (originated.Contains definition.TypeId))
                            |> Seq.iter (fun definition ->
                                errors.Add(
                                    diagnostic
                                        "SEM420"
                                        tree
                                        definition.Origin
                                        $"compiler invariant: closure environment '{definition.Name}' has no generated origin"
                                ))

                            if errors.Count > 0 || not (ModuleScope.reported scope).IsEmpty then
                                Error(collected ())
                            else
                                let bound =
                                    { ModuleId = moduleId
                                      Context = declarationState.Context
                                      Name = moduleName
                                      ModuleOrigin =
                                        TextRange.create
                                            modulePath.Head.Range.Start
                                            (TextRange.finish (List.last modulePath).Range - modulePath.Head.Range.Start)
                                      ImportedKeys = imports.DeclarationKeys
                                      StableTypeKeys =
                                        SemanticTypeCatalog.stableTypeKeys typeCatalog
                                        |> Map.map (fun _ key -> StableKey.value key)
                                      Modules =
                                        { Members = tree.Modules |> List.map PackageModules.name
                                          Functions = Map.empty
                                          Types = Map.empty
                                          Interfaces = Map.empty
                                          Conformances = Map.empty
                                          Aliases = Map.empty
                                          Constants = Map.empty
                                          GeneratedFunctions = Map.empty
                                          ClosureEnvironments = Map.empty
                                          GenerativeSites = Map.empty }
                                      AuthenticatedTypes = authenticatedTypes
                                      AuthenticatedProtocols = authenticatedProtocols
                                      FileId = tree.FileId
                                      CExports =
                                        finalizedFunctions
                                        |> List.choose (fun function' ->
                                            if function'.CExported then
                                                Some(function'.FunctionId, function'.Name)
                                            else
                                                None)
                                      NativeDependencies =
                                        tree.Modules
                                        |> List.choose (fun module' -> moduleLinks[PackageModules.name module'])
                                        |> List.distinct
                                      UnsafeOperations = unsafeOperations |> Seq.toList
                                      Types =
                                        (ordinaryTypes
                                         |> List.filter (fun definition ->
                                             not (applicationsById.ContainsKey definition.TypeId)))
                                        @ erasedDefinitions
                                        @ (syntheticTypes |> Seq.toList)
                                        @ (foreignFunctionTypes |> Seq.toList)
                                        @ (callableTypes |> Seq.toList)
                                        @ (structuralAggregates |> Seq.toList)
                                      TypeTemplates = templates @ (syntheticTypeTemplates |> Seq.toList)
                                      TypeApplications =
                                        applications
                                        |> Seq.map (fun application ->
                                            { TypeId = application.TypeId
                                              TemplateTypeId = applicationTemplateId application.Template
                                              Arguments = application.Arguments
                                              FieldIds = application.FieldIds
                                              CaseIds = application.CaseIds
                                              Concrete =
                                                match application.Template with
                                                | AssociatedTemplate _ -> false
                                                | _ ->
                                                    application.ImportedConcrete
                                                    |> Option.defaultWith (fun () ->
                                                        TypeDefinitions.isConcrete
                                                            builtins
                                                            typeCatalog
                                                            applicationsById
                                                            genericParameterIds
                                                            application.TypeId) })
                                        |> Seq.toList
                                      TypeConstructors = constructors |> Seq.toList
                                      TypeAliases = importedTypeAliases @ localAliases
                                      ConstantArguments =
                                        SemanticTypeCatalog.constantArguments typeCatalog |> Seq.toList
                                      FixedArrays = fixedArrays |> Seq.toList
                                      Functions = finalizedFunctions
                                      FunctionTemplates = finalizedFunctionTemplates
                                      FunctionApplications =
                                        ((FunctionApplications.drafts functionApplicationState)
                                         |> Seq.map (fun application ->
                                             { FunctionId = application.FunctionId
                                               BodyId = application.BodyId
                                               TemplateFunctionId = application.Template.FunctionId
                                               Arguments = application.Arguments
                                               GenerativeDomain = application.GenerativeDomain
                                               LocalIds = application.LocalIds
                                               Concrete =
                                                 application.Arguments
                                                 |> List.forall (
                                                     TypeDefinitions.isClosedGenericArgument
                                                         builtins
                                                         typeCatalog
                                                         applicationsById
                                                         genericParameterIds
                                                 ) })
                                         |> Seq.toList)
                                        @ ((FunctionApplications.interfaces functionApplicationState)
                                           |> Seq.map (fun application ->
                                               { application with
                                                   Concrete =
                                                       application.Arguments
                                                       |> List.forall (
                                                           TypeDefinitions.isClosedGenericArgument
                                                               builtins
                                                               typeCatalog
                                                               applicationsById
                                                               genericParameterIds
                                                       ) })
                                           |> Seq.toList)
                                      ImportedFunctions = allImportedFunctions
                                      Constants = ConstantBinding.values constantState |> Seq.toList
                                      ImportedFunctionTemplates = importedTemplates |> List.map _.Function
                                      Interfaces = finalizedInterfaces
                                      Conformances = semanticConformances |> Seq.toList
                                      OpaqueInterfaces =
                                        (DeclarationContracts.opaqueDrafts boundaryContracts)
                                        |> Seq.choose (fun draft ->
                                            match draft.FunctionId, draft.ImplementerTypeId with
                                            | Some functionId, Some implementer ->
                                                Some
                                                    { TypeId = draft.TypeId
                                                      FunctionId = functionId
                                                      InterfaceId = draft.Interface.InterfaceId
                                                      InterfaceArguments = draft.InterfaceArguments
                                                      ImplementerTypeId = implementer }
                                            | _ -> None)
                                        |> Seq.toList
                                      ErasedInterfaces =
                                        (DeclarationContracts.erasedDrafts boundaryContracts)
                                        |> Seq.map (fun draft ->
                                            { TypeId = draft.TypeId
                                              InterfaceId = draft.Interface.InterfaceId
                                              InterfaceArguments = draft.InterfaceArguments })
                                        |> Seq.toList
                                      ClosureAuthorityFacts = closureAuthorityFacts |> Seq.toList
                                      ExpressionInferenceFacts = expressionInferenceFacts |> Seq.distinct |> Seq.toList
                                      CanonicalFixCandidates = canonicalFixCandidates |> Seq.toList
                                      CanonicalDisjointFunctionId = canonicalDisjointFunctionId
                                      EntryFailureReports =
                                        entryFailureReports |> Seq.map (fun row -> row.Key, row.Value) |> Map.ofSeq }

                                // Record every declaration's module once, from its source extent.
                                // Compiler-synthesized declarations (default-noop conformances and
                                // their witnesses, builtin application, view and obligation
                                // definitions) have no source extent: like structural tuples they
                                // belong to the package's primary module (decision MD1).
                                let bound =
                                    let primaryModule = tree.Modules |> List.head |> PackageModules.name

                                    let synthesizedConformances =
                                        ConformanceDeclarations.defaults conformanceDeclarations
                                        |> Seq.map _.Key
                                        |> Set.ofSeq

                                    // Synthesized definitions carry the origin 0+0; no source
                                    // declaration starts there, since every member begins with
                                    // its module header.
                                    let declaredAt origin =
                                        if SyntheticOrigin.isSynthetic origin then
                                            primaryModule
                                        else
                                            moduleAt origin

                                    let conformances =
                                        ConformanceDeclarations.drafts conformanceDeclarations
                                        |> Seq.map (fun draft ->
                                            draft.ConformanceId,
                                            if synthesizedConformances.Contains draft.ConformanceId then
                                                primaryModule
                                            else
                                                moduleAt draft.Syntax.Range)
                                        |> Map.ofSeq

                                    let structural =
                                        [ foreignFunctionTypes; callableTypes; structuralAggregates ]
                                        |> Seq.concat
                                        |> Seq.map _.TypeId
                                        |> Set.ofSeq

                                    let declaredTypes =
                                        (bound.Types
                                         |> List.filter (fun definition -> not (structural.Contains definition.TypeId)))
                                        @ (bound.TypeTemplates |> List.map _.Definition)
                                        |> List.map (fun definition -> definition.TypeId, declaredAt definition.Origin)
                                        |> Map.ofList

                                    let types =
                                        bound.TypeApplications
                                        |> List.choose (fun application ->
                                            Map.tryFind application.TemplateTypeId declaredTypes
                                            |> Option.map (fun module' -> application.TypeId, module'))
                                        |> List.fold
                                            (fun table (typeId, module') -> Map.add typeId module' table)
                                            declaredTypes

                                    let functionModule (function': BoundFunction) =
                                        match function'.ConformanceId, function'.OwnerTypeId with
                                        | Some conformance, _ when conformances.ContainsKey conformance ->
                                            conformances[conformance]
                                        | _, Some owner when types.ContainsKey owner -> types[owner]
                                        | _ -> declaredAt function'.Origin

                                    // Extern declarations belong to the module that declares them.
                                    let externModules =
                                        headers
                                        |> Seq.filter (fun header ->
                                            header.Syntax.Attributes
                                            |> List.exists (fun attribute -> attribute.Text = "extern"))
                                        |> Seq.map (fun header -> header.FunctionId, moduleAt header.Syntax.Range)
                                        |> Seq.toList

                                    { bound with
                                        Modules =
                                            { Functions =
                                                (bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
                                                 |> List.map (fun function' ->
                                                     function'.FunctionId, functionModule function'))
                                                @ externModules
                                                |> Map.ofList
                                              Types = types
                                              Interfaces =
                                                uniqueInterfaceHeaders
                                                |> List.map (fun header ->
                                                    header.InterfaceId, moduleAt header.Syntax.Range)
                                                |> Map.ofList
                                              Conformances = conformances
                                              Aliases =
                                                aliasHeaders
                                                |> List.map (fun header ->
                                                    header.Syntax.Range, moduleAt header.Syntax.Range)
                                                |> Map.ofList
                                              Constants =
                                                DeclarationIndex.constantSources constantDeclarations
                                                |> Seq.choose (fun (KeyValue((owner, _), syntax)) ->
                                                    match owner with
                                                    | ConstantOwner.Module _ ->
                                                        Some(syntax.Range, moduleAt syntax.Range)
                                                    | ConstantOwner.Imported _
                                                    | ConstantOwner.Type _ -> None)
                                                |> Map.ofSeq
                                              GeneratedFunctions =
                                                let published =
                                                    bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
                                                    |> List.map _.FunctionId
                                                    |> Set.ofList

                                                generatedFunctions
                                                |> Seq.filter (fst >> published.Contains)
                                                |> Map.ofSeq
                                              ClosureEnvironments =
                                                let published =
                                                    bound.Types @ (bound.TypeTemplates |> List.map _.Definition)
                                                    |> List.map _.TypeId
                                                    |> Set.ofList

                                                generatedEnvironments
                                                |> Seq.filter (fst >> published.Contains)
                                                |> Map.ofSeq
                                              GenerativeSites =
                                                generativeSites
                                                |> Seq.map (fun (domain, declaration, site) ->
                                                    domain, (declaration, site))
                                                |> Map.ofSeq
                                              Members = tree.Modules |> List.map PackageModules.name } }

                                let recursionDiagnostics =
                                    (Concurrency.analyze bound).Findings
                                    |> List.choose (fun finding ->
                                        if finding.Classification = DefiniteRecursion then
                                            Some(
                                                diagnostic
                                                    "SEM305"
                                                    tree
                                                    finding.Origin
                                                    "definite recursive acquisition of the same non-reentrant lock"
                                            )
                                        else
                                            None)
                                    |> List.distinct

                                if recursionDiagnostics.IsEmpty then
                                    Ok bound
                                else
                                    Error recursionDiagnostics

    let bindModule context tree =
        bindModuleCore ignore BindingImports.empty "" None None None context tree

    let bindFfiModule package authority context tree =
        bindModuleCore ignore BindingImports.empty package (Some authority) None None context tree

    let bindPackageModule rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority context tree =
        bindModuleCore
            ignore
            BindingImports.empty
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            canonicalStdAuthority
            context
            tree

    let bindModuleWithImports
        imports
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        context
        tree
        =
        bindModuleCore ignore imports rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority context tree

    // Host requests share one work counter across modules and nested expressions.
    // The callback throws only the existing typed query interruption; no partial
    // module escapes this boundary and interruption is never a source diagnostic.
    let bindPackageModuleWithWork
        checkWork
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        context
        tree
        =
        bindModuleCore
            checkWork
            BindingImports.empty
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            canonicalStdAuthority
            context
            tree

    let bindModuleWithImportsWithWork
        checkWork
        imports
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        context
        tree
        =
        bindModuleCore
            checkWork
            imports
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            canonicalStdAuthority
            context
            tree
