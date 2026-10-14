// What this file is:
// SourceFreeCompilation: consumer import preparation and the source-free compile entries.
// What it does:
// Prepares a consumer's dependency imports (target overlays, wire closure, type catalog, declarations
// and generic inventory) and compiles sources against published bundles through the one
// CompilationDriver.
// Why and how:
// Combines dependency facts before the driver binds; target claims are checked before semantic
// compilation. Each dependency's per-bundle target overlay is a BundleImportFacts value that
// LibraryCompilationMemo's role import-facts shares across the compiles of a process (keyed by admission
// identity, compiler, triple and cohort). Its separate whole-closure layer role shares immutable
// semantic preparation and frozen type-store backing by admitted selection, compiler and current
// root authority. Current overlay/wire loads precede that lookup; consumer capsule handles,
// declaration budgets and mutable completion state stay with the request. The driver's own spans time
// each phase (sf-parse, sf-bind, sf-hir-*, sf-mir-*, sf-projection, ABI planning and LLVM emission);
// sf-import-prepare times the preparation. With measurement off they only call the phase.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax


module internal SourceFreeCompilationHost =
    open CompilationHost
    open SourceFreeDependencies

    let canonicalDisjointFunctionKey =
        StableKey.create "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
        |> Result.toOption

    let canonicalDisjointFunctionDeclaration dependency =
        let canonicalErrorKey =
            AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType
            |> StableKey.create
            |> Result.toOption

        match canonicalDisjointFunctionKey, canonicalErrorKey with
        | Some functionKey, Some errorKey ->
            Projection.declarations dependency.Bundle
            |> List.exists (fun declaration ->
                declaration.DeclarationKey = functionKey
                && declaration.GenericCapsule.IsSome
                && (match declaration.Shape with
                    | FunctionDeclaration function' -> function'.FailureType = Some errorKey
                    | _ -> false))
        | _ -> false

    let canonicalDisjointFunctionEvidence dependency =
        canonicalDisjointFunctionKey
        |> Option.exists (fun key ->
            dependency.AuthenticatedTypeKeys.Contains key
            && canonicalDisjointFunctionDeclaration dependency)

    /// The per-bundle import facts of one admission for one target triple and expected cohort:
    /// the verified target overlay (the triple's target section, decoded and checked against
    /// fixed-array realization, the public ABI type keys, the pointer width and the async ABI set of
    /// every projected and capsule-private suspending function) and the bundle sections that
    /// computation observed, bound to the admission identity. A function of the admitted bytes, the
    /// triple and the cohort only: it holds no consumer handle, demand or request state.
    type BundleImportFacts =
        { Overlay: TargetOverlay
          Observed: SectionObservation }

    /// Whole-closure semantic imports after current wire loads and authority checks. Capsule
    /// handles stay in the request's SourceFreeCompilation; this product holds only immutable
    /// declarations, HIR recipes and frozen type-store backing.
    type ConsumerImportLayer =
        {
            Prepared: PreparedImportedDeclarations
            Types: Map<StableKey, TypeId>
            Builtins: BuiltinTypes
            /// An embedding caller may supply shifted declaration catalogs. Dense identities
            /// never enter the key: incompatible frontiers refuse this backing and recompute.
            Origins: ImportedDeclarationCatalog list
        }

    /// Process reuse that one consumer's import preparation may use, owned by LibraryCompilationMemo:
    /// the demand-keyed wire closure and the per-bundle import facts and selection indexes (role
    /// `import-facts`).
    [<NoEquality; NoComparison>]
    type ImportReuse =
        { Wires: WireMemo option
          Facts: SingleFlightLru.Table<BundleImportFacts> option
          Indexes: SingleFlightLru.Table<BundleSelectionIndex> option
          Layers: SingleFlightLru.Table<ConsumerImportLayer> option }

    /// Import preparation that reuses nothing across compiles.
    let noImportReuse =
        { Wires = None
          Facts = None
          Indexes = None
          Layers = None }

    /// Content key of one bundle's import facts: the admission identity (image bytes, trust,
    /// package and admitted cohort), the compiler build, and the computation's two other inputs,
    /// the consumer's target triple and expected cohort. Length-prefixed fields keep it unambiguous.
    let importFactsKey (compiler: string) admission (triple: string) (cohort: string) =
        let text = StringBuilder()

        for field in [ "buk.import-facts.v1"; compiler; ContentHash.value admission; triple; cohort ] do
            text.Append(field.Length).Append(':').Append(field).Append('\n') |> ignore

        ContentHash.ofString (text.ToString())

    // One bundle's target overlay for triple, read through handle. Every target section is loaded
    // (a malformed section of another triple still fails), exactly one must match and loadTarget
    // checks its layout coverage against the public ABI type keys; the pointer width and the async
    // ABI coverage of the projected declarations and every generic capsule's private declarations
    // are checked here.
    let private bundleOverlay (triple: string) cohort handle =
        Projection.targetHashes handle
        |> List.map (fun hash -> Projection.loadTarget hash triple handle)
        |> List.fold
            (fun state candidate ->
                match state, candidate with
                | Error problem, _ -> Error problem
                | Ok values, Ok value -> Ok(value :: values)
                | Ok values, Error(WrongTarget _) -> Ok values
                | Ok _, Error problem -> Error problem)
            (Ok [])
        |> Result.bind (function
            | [ value ] -> Ok value
            | [] -> Error(WrongTarget $"BKI501 no overlay for target '{triple}'")
            | _ -> Error(VerificationFailed "BKI207 duplicate target triple"))
        |> Result.bind (fun value ->
            let projectedDeclarations = Projection.declarations handle

            let projectedGenerics =
                projectedDeclarations
                |> List.choose _.GenericCapsule
                |> List.distinct
                |> List.map (fun hash ->
                    Projection.loadGeneric hash cohort handle |> Result.map Projection.capsuleFacts)
                |> List.fold
                    (fun state candidate ->
                        match state, candidate with
                        | Ok values, Ok value -> Ok(value :: values)
                        | Error problem, _
                        | _, Error problem -> Error problem)
                    (Ok [])

            projectedGenerics
            |> Result.bind (fun generics ->

                let requiredAsyncAbis =
                    Seq.append projectedDeclarations (generics |> Seq.collect _.PrivateDeclarations)
                    |> Seq.choose (fun declaration ->
                        match declaration.Shape, declaration.CodeSymbol with
                        | FunctionDeclaration function', Some symbol when
                            function'.ActualExecution = SuspendingContract
                            ->
                            Some symbol
                        | _ -> None)
                    |> Set.ofSeq

                let asyncSymbols = value.AsyncAbis |> List.map fst

                let asyncAnchors =
                    value.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_async_abi_", StringComparison.Ordinal))

                let nativeThreadAnchors =
                    value.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                let invalidAsyncCoverage =
                    Set.ofList asyncSymbols <> requiredAsyncAbis
                    || (List.distinct asyncSymbols |> List.length) <> asyncSymbols.Length
                    || asyncAnchors.Length <> 1
                    || nativeThreadAnchors.Length > 1
                    || asyncAnchors.Length + nativeThreadAnchors.Length <> value.AsyncAbiAnchors.Length

                if value.PointerBits <> 64 then
                    Error(VerificationFailed "BKI219 target pointer width disagrees with the admitted ABI")
                elif invalidAsyncCoverage then
                    Error(
                        VerificationFailed
                            "BKI220 target async ABI coverage differs from projected suspending functions"
                    )
                else
                    Ok value))

    // Computes the facts on a fresh handle of the shared admission, so Observed is exactly what
    // this computation read; a failure carries its observations too.
    let private bundleFacts triple cohort admitted =
        let handle = Projection.consume admitted

        match bundleOverlay triple cohort handle with
        | Ok overlay ->
            Ok
                { Overlay = overlay
                  Observed = Projection.observation handle }
        | Error problem -> Error(problem, Projection.observation handle)

    /// One dependency's verified target overlay for this consumer. The target admission check runs
    /// per compile; the per-bundle facts come from the import-facts role when the dependency is an
    /// admission made by admit, and the consumer's handle replays the sections their computation
    /// observed. Otherwise they are computed on the consumer's own handle. Only a success is retained.
    let dependencyOverlay
        (workers: WorkerBudget)
        (facts: SingleFlightLru.Table<BundleImportFacts> option)
        cancellation
        (queries: QueryExecutor)
        target
        (_, dependency: SourceFreeDependency)
        =
        if not (Target.isAdmitted target) then
            Error(WrongTarget $"BKI502 target '{target.Triple}' is not admitted")
        else
            let admitted = Projection.admission dependency.Bundle

            match facts, Projection.admittedIdentity admitted with
            | Some table, Some identity ->
                let compute () =
                    bundleFacts target.Triple dependency.Cohort admitted

                match
                    SingleFlightLru.obtain
                        table
                        cancellation
                        (fun wait -> queries.Measure("import-facts-wait", fun () -> workers.Await(cancellation, wait)))
                        (importFactsKey CompilerBuildIdentity.value.Value identity target.Triple dependency.Cohort)
                        (fun facts -> queries.Measure("import-facts-hit", fun () -> Ok facts))
                        (fun () -> queries.Measure("import-facts-miss", compute))
                with
                | Ok facts ->
                    Projection.replay facts.Observed dependency.Bundle
                    Ok facts.Overlay
                | Error(problem, observed) ->
                    Projection.replay observed dependency.Bundle
                    Error problem
            | _ -> bundleOverlay target.Triple dependency.Cohort dependency.Bundle

    let combinedOverlay workers facts cancellation queries target dependencies =
        dependencies
        |> List.map (dependencyOverlay workers facts cancellation queries target)
        |> List.fold
            (fun state value ->
                state
                |> Result.bind (fun accumulated -> value |> Result.map (fun overlay -> overlay :: accumulated)))
            (Ok [])
        |> Result.bind (fun overlays ->
            let layouts =
                overlays
                |> List.collect _.Layouts
                |> List.groupBy fst
                |> List.map (fun (key, values) ->
                    let values = values |> List.map snd |> List.distinct

                    let concrete =
                        values |> List.filter (fun layout -> layout.Size <> 0 || layout.Alignment <> 1)

                    key, if concrete.IsEmpty then values else concrete)

            match layouts |> List.tryFind (snd >> List.length >> (<>) 1) with
            | Some(key, _) -> Error(VerificationFailed $"BKI503 target layouts disagree for '{StableKey.value key}'")
            | None ->
                let asyncAbis = overlays |> List.collect _.AsyncAbis |> List.groupBy fst

                match
                    asyncAbis
                    |> List.tryFind (snd >> List.map snd >> List.distinct >> List.length >> (<>) 1)
                with
                | Some(symbol, _) -> Error(VerificationFailed $"BKI503 async ABI digests disagree for '{symbol}'")
                | None ->
                    let asyncAbiAnchors = overlays |> List.collect _.AsyncAbiAnchors |> List.distinct

                    let nativeThreadAnchors =
                        asyncAbiAnchors
                        |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                    if nativeThreadAnchors.Length > 1 then
                        Error(VerificationFailed "BKI503 native Thread ABI digests disagree")
                    else
                        Ok(
                            Projection.targetOverlayWithAsyncContracts
                                target.Triple
                                64
                                (layouts |> List.map (fun (key, values) -> key, values.Head))
                                (asyncAbis |> List.map (fun (symbol, values) -> symbol, values.Head |> snd))
                                asyncAbiAnchors
                        ))

    // The identity of a consumer's import selection (FRONT2, T4.7 d): each dependency's admission
    // identity and cohort with the keys required from it, the names, packages and member demand its
    // imports resolved, and the target. Preparation is deterministic, so equal identities prepare
    // equal binding imports at an equal frontier. An unadmitted bundle has no identity: its
    // selection never equals another.
    let private selectionIdentity
        triple
        (dependencies: (StableKey list * SourceFreeDependency) list)
        (names: ImportedNameSelection)
        =
        let text = StringBuilder()

        let field (value: string) =
            text.Append(value.Length).Append(':').Append(value) |> ignore

        field "buk.import-selection.v2"
        field triple

        for required, dependency in dependencies do
            match Projection.admittedIdentity (Projection.admission dependency.Bundle) with
            | Some identity -> field (ContentHash.value identity)
            | None -> field (Guid.NewGuid().ToString "N")

            field dependency.Cohort
            field (string required.Length)

            for key in required do
                field (StableKey.value key)

            field "authenticated-types"

            for key in dependency.AuthenticatedTypeKeys do
                field (StableKey.value key)

        for KeyValue(module', entries) in names.Modules do
            field module'
            field (string entries.Length)

            for name, key in entries do
                field name
                field (StableKey.value key)

        for package in names.DirectPackages do
            field package

        field "importable"

        for key in names.Importable do
            field (StableKey.value key)

        field "members"

        for name in names.MemberDemand.Names do
            field name

        for identity, name in names.MemberDemand.BuiltinStatic do
            field (string identity)
            field name

        ContentHash.value (ContentHash.ofString (text.ToString()))

    /// The semantic layer has no dense-ID, request, handle or job-order input beyond its
    /// already canonical selection. Compiler and current root scopes remain explicit.
    let importLayerKey compiler (raw, trusted, canonical) selection =
        DriverKey.hash
            [ "buk.consumer-import-layer.v1"
              compiler
              selection
              DriverImportIdentity.ofAuthorities "consumer" raw trusted canonical ]
        |> ContentHash.ofString

    /// The dependency facts a consumer package binds against: every loaded bundle's selected
    /// closure, verified, combined and prepared into binding imports once. Builds and the semantic
    /// services (`bukc facts`) share this preparation and ConsumerBinding, so both resolve a
    /// package's names through one route.
    let prepareConsumerImports
        (workers: WorkerBudget)
        (reuse: ImportReuse)
        cancellation
        (queries: QueryExecutor)
        target
        (raw, trusted, canonical)
        (dependencies, names)
        =
        let projectedApplications =
            dependencies |> List.collect (snd >> _.Bundle >> Projection.typeApplications)

        queries.Measure(
            "import-overlay",
            fun () -> combinedOverlay workers reuse.Facts cancellation queries target dependencies
        )
        |> Result.mapError DependencyFailure
        |> Result.bind (fun targetOverlay ->
            let requiredForDependency required dependency =
                let canonicalDisjointSource =
                    if canonicalDisjointFunctionDeclaration dependency then
                        canonicalDisjointFunctionKey
                        |> Option.bind (fun key -> Projection.findDeclaration key dependency.Bundle)
                    else
                        None

                required
                @ (canonicalDisjointSource |> Option.map _.DeclarationKey |> Option.toList)

            dependencies
            |> List.map (fun (required, dependency) -> requiredForDependency required dependency, dependency)
            |> fun selected ->
                prepareWireCompilation
                    reuse.Wires
                    { Table = reuse.Indexes |> Option.map (fun table -> table, workers)
                      Cancellation = cancellation }
                    queries
                    (names: ImportedNameSelection).MemberDemand
                    selected
            |> Result.mapError DependencyFailure
            |> Result.bind (fun compilation ->
                let contracts: ImportedContractSet =
                    { Contracts = compilation.Contracts
                      TypeApplications = compilation.TypeApplications
                      FixedArrays = compilation.FixedArrays
                      Conformances = compilation.Conformances
                      Relations = compilation.Relations
                      Generics = compilation.Generics
                      GenericAuthorities = compilation.GenericAuthorities
                      CanonicalDisjointFunctionKeys =
                        canonicalDisjointFunctionKey
                        |> Option.filter (fun key ->
                            dependencies
                            |> List.exists (fun (_, dependency) ->
                                dependency.AuthenticatedTypeKeys.Contains key
                                && canonicalDisjointFunctionDeclaration dependency))
                        |> Option.map Set.singleton
                        |> Option.defaultValue Set.empty
                      Names = names }

                let catalogs = dependencies |> List.map (snd >> _.Catalog)

                let authenticatedTypeKeys =
                    dependencies
                    |> List.collect (snd >> _.AuthenticatedTypeKeys >> Set.toList)
                    |> Set.ofList

                let selection = selectionIdentity target.Triple dependencies names

                let prepare () =
                    cancellation.ThrowIfCancellationRequested()

                    let catalog =
                        queries.Measure(
                            "import-type-catalog",
                            fun () -> ImportedTypeCatalog.prepare catalogs contracts authenticatedTypeKeys
                        )

                    let builtins = SemanticContext.builtins (ImportedTypeCatalog.currentContext catalog)

                    queries.Measure(
                        "import-declarations",
                        fun () -> ImportedDeclarations.prepare catalog contracts targetOverlay.AsyncAbis
                    )
                    |> Result.map (fun prepared ->
                        let prepared =
                            queries.Measure(
                                "import-generic-inventory",
                                fun () -> ImportedGenericHir.prepare prepared
                            )

                        cancellation.ThrowIfCancellationRequested()

                        { Prepared = prepared
                          Types = ImportedTypeCatalog.typeIndex catalog
                          Builtins = builtins
                          Origins = catalogs })
                    |> Result.mapError ConsumerVerification

                let layer =
                    match reuse.Layers with
                    | Some table when
                        dependencies
                        |> List.forall (
                            snd
                            >> _.Bundle
                            >> Projection.admission
                            >> Projection.admittedIdentity
                            >> Option.isSome
                        )
                        ->
                        let key =
                            importLayerKey CompilerBuildIdentity.value.Value (raw, trusted, canonical) selection

                        SingleFlightLru.obtain
                            table
                            cancellation
                            (fun wait ->
                                queries.Measure("import-layer-wait", fun () -> workers.Await(cancellation, wait)))
                            key
                            (fun layer ->
                                if layer.Origins = catalogs then
                                    queries.Measure("import-layer-hit", fun () -> Ok layer)
                                else
                                    queries.Measure("import-layer-refusal", prepare))
                            (fun () -> queries.Measure("import-layer-miss", prepare))
                    | _ -> prepare ()

                layer
                |> Result.map (fun layer ->
                    { TargetOverlay = targetOverlay
                      Compilation = compilation
                      ProjectionTypeApplications = projectedApplications
                      Prepared = layer.Prepared
                      Types = layer.Types
                      Builtins = layer.Builtins
                      Selection = selection })))

    // Single-source entry points compile one admitted file as a one-module package.
    let private singleSource fileId source =
        Text.admit fileId source
        |> Result.mapError ConsumerVerification
        |> Result.map (PackageSources.single "" "")

    // A source-free consumer's own imports select each loaded bundle's declarations through the
    // one import owner (DependencyImports), exactly as a build does; `direct` bundles are the
    // consumer's declared dependencies, the others are loaded only for the capsules they own and
    // serve no import path (decision CP4).
    let private selectPublished (sources: PackageSources) tree (loaded: (SourceFreeDependency * bool) list) =
        let fileId = Some(Text.fileId (PackageSources.text sources))

        let direct =
            loaded
            |> List.filter snd
            |> List.map (fun (dependency, _) ->
                let package = StableKey.value (Projection.package dependency.Bundle)
                let contracts = Projection.declarations dependency.Bundle

                ({ Package = package
                   Contracts = contracts
                   Modules = DependencyImports.projectedModules package (Projection.modules dependency.Bundle)
                   CompilerKnown =
                     DependencyImports.compilerKnownKeys
                         (fun identity ->
                             contracts
                             |> List.tryFind (fun contract ->
                                 contract.Name = BuiltinProtocolIdentity.name identity
                                 && dependency.AuthenticatedTypeKeys.Contains contract.DeclarationKey)
                             |> Option.map _.DeclarationKey)
                         dependency.AuthenticatedTypeKeys
                         contracts
                         tree
                   Unexported =
                     fun path member' -> $"module {path} of package '{package}' does not export '{member'.Text}'" }
                : DependencyImports.Dependency))

        DependencyImports.select fileId tree "" direct
        |> Result.mapError ConsumerDiagnostics
        |> Result.map (fun selection ->
            loaded
            |> List.map (fun (dependency, _) ->
                let keys =
                    Map.tryFind (StableKey.value (Projection.package dependency.Bundle)) selection.Required
                    |> Option.defaultValue []

                ((keys
                  @ DependencyImports.startupKeys
                      tree
                      dependency.AuthenticatedTypeKeys
                      (Projection.declarations dependency.Bundle)
                  |> List.distinct),
                 dependency)),
            selection.Names)

    // Creates the work of a source-free request from the process request: an invalid BUK_VERIFY is
    // the request's error (ConsumerRequest, the session route's text).
    let private withRequestWork request compile =
        compilationWork request QueryLimits.defaults
        |> Result.mapError consumerRequestFailure
        |> Result.bind compile

    let private withProcessWork compile =
        withRequestWork (BuildRequest.ofProcess ()) compile

    /// The one driver of a source-free consumer of `sources` (package "", no raw-FFI authority) whose
    /// Imports demand runs `imports`; `identity` covers every input besides the sources and the request.
    let consumerDriver
        (work: CompilationWork)
        loaderProfile
        toolchain
        target
        (sources: PackageSources)
        identity
        imports
        =
        CompilationDriver(
            work.Queries,
            work.Cancellation,
            ({ Package = ""
               Sources = sources
               Identity = identity
               Context = []
               Policy = string work.Verification
               Imports = imports
               ImportScope = lazy []
               Verification = DriverInputs.verification work sources
               Work = DriverWork.ofCompilation work (target: TargetIdentity).Triple
               Instrumentation = BuildRequest.runtimeInstrumentation work.Request
               Workers = work.Workers
               Jobs = work.Jobs
               Partitions = work.Partitions.Value
               LoaderProfile = loaderProfile
               Target = target
               ToolchainIdentity = toolchain }
            : DriverInputs),
            DriverRoute.consumer
        )

    // Compiles sources against loaded published bundles through the one driver: the driver parses,
    // the consumer's imports select and prepare (no process reuse), and the driver emits. The
    // content identity covers every loaded bundle's admitted image; a failure is presented as the
    // consumer routes present it (DriverFailure.consumer).
    let private compileAgainstPublished
        (work: CompilationWork)
        loaderProfile
        toolchain
        target
        (sources: PackageSources)
        (loaded: (SourceFreeDependency * bool) list)
        library
        =
        let prepared = ref None

        let identity =
            loaded
            |> List.map (fun (dependency, direct) ->
                [ ContentHash.value (StructuralFingerprint.ofValue (Projection.interfaceVector dependency.Bundle))
                  dependency.Cohort
                  string direct
                  dependency.AuthenticatedTypeKeys
                  |> Set.toList
                  |> List.map StableKey.value
                  |> String.concat "," ]
                |> String.concat "|")
            |> fun fields -> ContentHash.ofString (DriverKey.hash ("source-free" :: fields))

        let driver =
            consumerDriver work loaderProfile toolchain target sources identity (fun _ ->
                prepared.Value
                |> Option.defaultValue (Error(CompilerInvariantFailure "source-free imports were not prepared")))

        driver.Parse()
        |> Result.mapError consumerFailure
        |> Result.bind (fun tree -> selectPublished sources tree loaded)
        |> Result.bind (fun imports ->
            work.Queries.Measure(
                "sf-import-prepare",
                fun () ->
                    prepareConsumerImports
                        work.Workers
                        noImportReuse
                        work.Cancellation
                        work.Queries
                        target
                        (None, None, None)
                        imports
            ))
        |> Result.bind (fun consumer ->
            prepared.Value <- Some(Ok(DriverImportProduct.consumer None None None consumer))

            driver.Emitted(
                (match library with
                 | None -> ExecutableShape
                 | Some _ -> LibraryShape),
                library,
                false
            )
            |> Result.mapError (DriverFailure.consumer driver.Verification))

    let private compileSourceFreeConsumerIn (work: CompilationWork) target fileId source dependency =
        match findLinker work.Request, singleSource fileId source with
        | None, _ -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | _, Error problem -> Error problem
        | Some linker, Ok sources ->
            compileAgainstPublished work "release" (toolchainIdentity linker) target sources [ dependency, true ] None

    let compileSourceFreeConsumer target fileId source dependency =
        withProcessWork (fun work -> compileSourceFreeConsumerIn work target fileId source dependency)

    // Compiles a consumer package (one or more member files) against published bundles only. Each
    // package is (identity, bundle path, direct): a direct bundle is a declared dependency whose
    // exported modules the consumer's imports may name.
    let private compilePublishedPackageSourceFreeIn
        (work: CompilationWork)
        profile
        target
        (sources: PackageSources)
        packages
        =
        match Abi.loaderProfile profile, findLinker work.Request with
        | Error message, _ -> Error(ConsumerVerification message)
        | _, None -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | Ok selected, Some linker ->
            let rec load context dependencies remaining =
                match remaining with
                | [] -> Ok(List.rev dependencies)
                | (package, path, direct) :: rest ->

                    loadLibraryDependency work (projectionTrust ()) package projectionCohort path context
                    |> Result.mapError consumerFailure
                    |> Result.bind (fun dependency ->
                        let authenticatedKeys =
                            let declarations = Projection.declarations dependency.Bundle
                            let declarationKeys = declarations |> List.map _.DeclarationKey |> Set.ofList

                            let canonicalErrorKey =
                                AuthenticatedTypeIdentity.stableKey DisjointIndexErrorType
                                |> StableKey.create
                                |> Result.toOption

                            let canonicalFunctionKey =
                                StableKey.create "Buk.Std.Kernel/Std.Kernel/function/GetDisjointMut"
                                |> Result.toOption

                            let canonicalEvidence =
                                match canonicalErrorKey, canonicalFunctionKey with
                                | Some errorKey, Some functionKey when
                                    StableKey.value package = "Buk.Std.Kernel"
                                    && declarationKeys.Contains errorKey
                                    && declarations
                                       |> List.exists (fun declaration ->
                                           declaration.DeclarationKey = functionKey
                                           && match declaration.Shape with
                                              | FunctionDeclaration function' -> function'.FailureType = Some errorKey
                                              | _ -> false)
                                    ->
                                    true
                                | _ -> false

                            let existingAuthenticatedKeys =
                                [ yield! AuthenticatedTypeIdentity.all |> List.map AuthenticatedTypeIdentity.stableKey
                                  yield!
                                      AuthenticatedProtocolIdentity.all
                                      |> List.map AuthenticatedProtocolIdentity.stableKey ]
                                |> List.choose (StableKey.create >> Result.toOption)
                                |> List.filter declarationKeys.Contains
                                |> Set.ofList

                            if canonicalEvidence then
                                canonicalFunctionKey
                                |> Option.map (fun functionKey -> Set.add functionKey existingAuthenticatedKeys)
                                |> Option.defaultValue existingAuthenticatedKeys
                            else
                                existingAuthenticatedKeys

                        let dependency =
                            { dependency with
                                AuthenticatedTypeKeys = authenticatedKeys }

                        load
                            (ImportedTypeCatalog.context dependency.Catalog)
                            ((dependency, direct) :: dependencies)
                            rest)

            load (SemanticContext.create ()) [] packages
            |> Result.bind (fun loaded ->
                compileAgainstPublished work selected (toolchainIdentity linker) target sources loaded None)
            // Consumer diagnostics leave in the member files' coordinates.
            |> Result.mapError (function
                | ConsumerDiagnostics diagnostics ->
                    ConsumerDiagnostics(diagnostics |> List.map (Diagnostics.localize sources))
                | failure -> failure)

    let compilePublishedPackageSourceFreeWithOptimizationFor request profile target sources packages =
        withRequestWork request (fun work -> compilePublishedPackageSourceFreeIn work profile target sources packages)

    let compilePublishedPackageSourceFreeWithOptimization profile target sources packages =
        compilePublishedPackageSourceFreeWithOptimizationFor (BuildRequest.ofProcess ()) profile target sources packages

    let compilePublishedSourceFreeWithOptimization profile target fileId source packages =
        singleSource fileId source
        |> Result.bind (fun sources ->
            compilePublishedPackageSourceFreeWithOptimization profile target sources packages)

    let compilePublishedPackageSourceFree target sources packages =
        compilePublishedPackageSourceFreeWithOptimization "baseline" target sources packages

    let compilePublishedSourceFree target fileId source packages =
        compilePublishedSourceFreeWithOptimization "baseline" target fileId source packages
