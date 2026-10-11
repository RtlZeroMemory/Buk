// What this file is:
// SourceFreeCompilation.
// What it does:
// Source-free overlay, source binding and emission orchestration
// Why and how:
// Combines dependency facts before the ordinary binding/HIR/MIR/ABI/backend pipeline; target claims are checked before semantic compilation.
// Each dependency's per-bundle target overlay is a BundleImportFacts value that LibraryCompilationMemo's role import-facts
// shares across the compiles of a process (keyed by admission identity, compiler, triple and cohort); everything per root stays here.
// Opt-in spans on this existing owner time each phase (sf-import-prepare, sf-parse, sf-bind, sf-hir-*, sf-mir-*,
// sf-projection), ABI planning and LLVM emission for `bukc measure`; with measurement off they only call the phase. The planned CodegenUnit is part of the consumer compilation so dependent package emission can reuse it.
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

    /// Process reuse that one consumer's import preparation may use, owned by LibraryCompilationMemo:
    /// the demand-keyed wire closure and the per-bundle import facts and selection indexes (role
    /// `import-facts`).
    [<NoEquality; NoComparison>]
    type ImportReuse =
        { Wires: WireMemo option
          Facts: SingleFlightLru.Table<BundleImportFacts> option
          Indexes: SingleFlightLru.Table<BundleSelectionIndex> option }

    /// Import preparation that reuses nothing across compiles.
    let noImportReuse =
        { Wires = None
          Facts = None
          Indexes = None }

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
                        (fun wait -> queries.Measure("import-facts-wait", wait))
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

    let combinedOverlay facts cancellation queries target dependencies =
        dependencies
        |> List.map (dependencyOverlay facts cancellation queries target)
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

    /// The dependency facts a consumer package binds against: every loaded bundle's selected
    /// closure, verified, combined and prepared into binding imports once. Builds and the semantic
    /// services (`bukc facts`) share this preparation and ConsumerBinding, so both resolve a
    /// package's names through one route.
    let prepareConsumerImports (reuse: ImportReuse) cancellation (queries: QueryExecutor) target (dependencies, names) =
        let projectedApplications =
            dependencies |> List.collect (snd >> _.Bundle >> Projection.typeApplications)

        queries.Measure(
            "import-overlay",
            fun () -> combinedOverlay reuse.Facts cancellation queries target dependencies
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
                    { Table = reuse.Indexes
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
                    { TargetOverlay = targetOverlay
                      Compilation = compilation
                      ProjectionTypeApplications = projectedApplications
                      Prepared =
                        queries.Measure("import-generic-inventory", fun () -> ImportedGenericHir.prepare prepared)
                      Types = ImportedTypeCatalog.typeIndex catalog
                      Builtins = builtins })
                |> Result.mapError ConsumerVerification))

    let compilePreparedSourceFreeModules
        work
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        loaderProfile
        toolchainObservation
        requireExecutable
        inspect
        package
        target
        (sources: PackageSources)
        (consumer: SourceFreeConsumerImports)
        =
        let targetOverlay = consumer.TargetOverlay
        let compilation = consumer.Compilation
        let builtins = consumer.Builtins
        let prepared = consumer.Prepared
        let types = consumer.Types

        let text = PackageSources.text sources

        let parsed =
            work.Queries.Measure("sf-parse", fun () -> Parser.parsePackageWithCancellation work.Cancellation sources)

        work.Queries.Measure(
            "sf-bind",
            fun () ->
                parsed
                |> ConsumerBinding.bind
                    (checkInferenceWork work)
                    prepared
                    rawFfiPackage
                    rawFfiAuthority
                    trustedAuthority
                    canonicalStdAuthority
        )
        |> Result.mapError ConsumerDiagnostics
        |> Result.map (fun bound -> text, bound)
        |> Result.bind (fun (text, bound) ->
            (if requireExecutable then
                 EntryPoint.validateExecutable builtins bound
             else
                 match package with
                 | None -> Error []
                 | Some _ -> Ok { Module = bound; Main = None })
            |> Result.mapError ConsumerDiagnostics
            |> Result.bind (fun program ->
                work.Queries.Measure("sf-hir-lower", fun () -> ConsumerBinding.lowerHir prepared program)
                |> Result.mapError (function
                    | ImportedCompletionDiagnostics diagnostics -> ConsumerDiagnostics diagnostics
                    | ImportedCompletionInvalid problem -> ConsumerVerification problem))
            |> Result.bind (fun hir ->
                VerificationShadow.create
                    work.Verification
                    work.ShadowFindings
                    work.Request
                    (Path.GetDirectoryName(PackageSources.manifest sources))
                    sources
                |> Result.mapError ConsumerRequest
                |> Result.bind (fun verification ->
                    work.Queries.Measure(
                        "sf-hir-verify",
                        fun () ->
                            (if requireExecutable then
                                 HirVerification.verify
                             else
                                 HirVerification.verifyLibrary)
                                (VerificationShadow.hirContractCheck verification.Policy)
                                builtins
                                hir
                            |> VerificationShadow.reportHir verification
                    )
                    |> Result.mapError ConsumerInvariant
                    |> Result.bind (Result.mapError ConsumerVerification)
                    |> Result.map (fun hir -> hir, verification)))
            |> Result.map (fun (hir, verification) ->
                text, bound, ImportedGenericHir.imports prepared, types, hir, verification))
        |> Result.bind (fun (text, bound, imports, types, hir, verification) ->
            let driver =
                CompilationDriver(
                    PhysicalPhases(work.Queries, "sf-"),
                    builtins,
                    MirWork.ofExecutor work.Queries work.Cancellation (checkMirWork work) (checkVerifyWork work),
                    verification,
                    MirSourceDiagnostics.failure text,
                    fun () -> Ok hir
                )

            let generic =
                driver.Generic()
                |> Result.defaultWith (fun _ -> invalidOp "verified HIR lowering failed")

            // Imported templates join by identity; projection pairs each with the key its
            // import resolved, so a local type of the same name never displaces one.
            let projectionBound = ConsumerBinding.projectionBound imports bound

            driver.Mir()
            |> Result.mapError consumerFailure
            |> Result.bind (fun mir ->
                work.Queries.Measure(
                    "source-free-abi-plan",
                    fun () -> Abi.planVerifiedForLoaderProfile loaderProfile target toolchainObservation mir
                )
                |> Result.mapError (function
                    | CodegenRejected message -> ConsumerVerification message
                    | CodegenInvariant message -> ConsumerInvariant message)
                |> Result.bind (fun verified ->
                    (let unit = Abi.value verified

                     let planned =
                         unit.Layout.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

                     let mismatch =
                         targetOverlay.Layouts
                         |> List.tryPick (fun (key, contract) ->
                             if contract.Size = 0 && contract.Alignment = 1 then
                                 None
                             else
                                 match Map.tryFind key types with
                                 | None -> None
                                 | Some typeId ->
                                     match Map.tryFind typeId planned with
                                     | Some layout when
                                         layout.Size = contract.Size && layout.Alignment = contract.Alignment
                                         ->
                                         None
                                     | Some _ -> Some(StableKey.value key)
                                     | None -> None)

                     match mismatch with
                     | Some key -> Error $"BKI503 target layout mismatch for '{key}'"
                     | None when requireExecutable ->
                         // An inspected build renders both texts in this one emission.
                         let emit =
                             (if inspect then
                                  Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors
                              else
                                  Backend.emitVerifiedObjectWithAsyncAbiAnchors) (
                                 VerificationPolicy.verifiesEachLlvmPass work.Verification
                             )

                         work.Queries.Measure("llvm-emit", fun () -> emit targetOverlay.AsyncAbiAnchors verified)
                         |> Result.map (fun artifact ->
                             work.Queries.Count("llvm-text-renders", int64 artifact.LlvmTextRenderCount)
                             artifact, Map.empty, unit)
                     | None ->
                         let provided =
                             package
                             |> Option.map (fun package ->
                                 Projection.asyncAbiAnchor package unit.Runtime.AsyncAbiDigest)
                             |> Option.defaultValue unit.Runtime.AsyncAbiSymbol

                         match package with
                         | None -> Error "library emission requires a package identity"
                         | Some package ->
                             work.Queries.Measure(
                                 "sf-projection",
                                 fun () ->
                                     Projection.projectModuleWithClosureAndSymbols
                                         compilation.Contracts
                                         compilation.Generics
                                         compilation.Relations
                                         (compilation.TypeApplications @ consumer.ProjectionTypeApplications
                                          |> List.distinctBy _.TypeKey)
                                         package
                                         projectionCohort
                                         builtins
                                         projectionBound
                                         hir
                                         (Pipeline.contracts generic)
                                         []
                                         None
                                         None
                             )
                             |> Result.mapError (sprintf "%A")
                             |> Result.bind (fun (_, symbols) ->
                                 let emit =
                                     (if inspect then
                                          Backend.emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors
                                      else
                                          Backend.emitVerifiedLibraryObjectWithAsyncAbiAnchors) (
                                         VerificationPolicy.verifiesEachLlvmPass work.Verification
                                     )

                                 work.Queries.Measure(
                                     "llvm-emit",
                                     fun () -> emit symbols provided targetOverlay.AsyncAbiAnchors verified
                                 )
                                 |> Result.map (fun artifact ->
                                     work.Queries.Count("llvm-text-renders", int64 artifact.LlvmTextRenderCount)
                                     artifact, symbols, unit)))
                    |> Result.mapError ConsumerVerification)
                |> Result.map (fun (artifact, symbols, codegenUnit) ->
                    { Bound = bound
                      FunctionSymbols = symbols
                      ProjectionBound = projectionBound
                      ProjectionDeclarations = compilation.Contracts
                      ProjectionGenerics = compilation.Generics
                      ProjectionRelations = compilation.Relations
                      ProjectionTypeApplications =
                        compilation.TypeApplications @ consumer.ProjectionTypeApplications
                        |> List.distinctBy _.TypeKey
                      Hir = hir
                      Contracts = Pipeline.contracts generic
                      Mir = mir
                      Abi = codegenUnit
                      Artifact = artifact })))

    // All source-free compilation demands enter one preparation owner. A native physical
    // receipt can defer this demand only under exact admitted dependency-content identity.
    let compileSourceFreeModules
        reuse
        work
        rawFfiPackage
        rawFfiAuthority
        trustedAuthority
        canonicalStdAuthority
        loaderProfile
        toolchainObservation
        requireExecutable
        package
        target
        sources
        imports
        =
        work.Queries.Measure(
            "sf-import-prepare",
            fun () -> prepareConsumerImports reuse work.Cancellation work.Queries target imports
        )
        |> Result.bind (
            compilePreparedSourceFreeModules
                work
                rawFfiPackage
                rawFfiAuthority
                trustedAuthority
                canonicalStdAuthority
                loaderProfile
                toolchainObservation
                requireExecutable
                false
                package
                target
                sources
        )

    let querySourceFree work compute =
        work.Queries.Evaluate(
            QueryKey.create "SourceFreeCompilation",
            work.Cancellation,
            compute,
            fun (compilation: SourceFreeConsumerCompilation) -> ContentHash.ofBytes compilation.Artifact.ObjectBytes
        )
        |> function
            | Ok value -> Ok value
            | Error(QueryError.Failed failure) -> Error failure
            | Error QueryError.Cancelled -> Error ConsumerCancelled
            | Error(QueryError.Capacity capacity) -> Error(ConsumerCapacity capacity)
            | Error(QueryError.Cycle keys) ->
                Error(ConsumerVerification("QRY002 query cycle: " + String.concat " -> " keys))

    // Single-source entry points compile one admitted file as a one-module package.
    let private singleSource fileId source =
        Text.admit fileId source
        |> Result.mapError ConsumerVerification
        |> Result.map (PackageSources.single "" "")

    // A source-free consumer's own imports select each loaded bundle's declarations through the
    // one import owner (DependencyImports), exactly as a build does; `direct` bundles are the
    // consumer's declared dependencies, the others are loaded only for the capsules they own and
    // serve no import path (decision CP4).
    let private selectPublished (sources: PackageSources) (loaded: (SourceFreeDependency * bool) list) =
        let tree = Parser.parsePackage sources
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
    let private withProcessWork compile =
        compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults
        |> Result.mapError consumerRequestFailure
        |> Result.bind compile

    let private compileSourceFreeModuleIn
        (work: CompilationWork)
        requireExecutable
        package
        target
        fileId
        source
        dependency
        =
        match findLinker work.Request, singleSource fileId source with
        | None, _ -> Error(ConsumerVerification "TOOL001 native linker was not found")
        | _, Error problem -> Error problem
        | Some linker, Ok sources ->
            querySourceFree work (fun () ->
                selectPublished sources [ dependency, true ]
                |> Result.bind (
                    compileSourceFreeModules
                        noImportReuse
                        work
                        ""
                        None
                        None
                        None
                        "release"
                        (toolchainObservation linker)
                        requireExecutable
                        package
                        target
                        sources
                ))

    let compileSourceFreeModule requireExecutable package target fileId source dependency =
        withProcessWork (fun work ->
            compileSourceFreeModuleIn work requireExecutable package target fileId source dependency)

    let compileSourceFreeConsumer target fileId source dependency =
        compileSourceFreeModule true None target fileId source dependency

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
            let observation = toolchainObservation linker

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

            querySourceFree work (fun () ->
                load (SemanticContext.create ()) [] packages
                |> Result.bind (selectPublished sources)
                |> Result.bind (
                    compileSourceFreeModules
                        noImportReuse
                        work
                        ""
                        None
                        None
                        None
                        selected
                        observation
                        true
                        None
                        target
                        sources
                ))
            // Consumer diagnostics leave in the member files' coordinates.
            |> Result.mapError (function
                | ConsumerDiagnostics diagnostics ->
                    ConsumerDiagnostics(diagnostics |> List.map (Diagnostics.localize sources))
                | failure -> failure)

    let compilePublishedPackageSourceFreeWithOptimization profile target sources packages =
        withProcessWork (fun work -> compilePublishedPackageSourceFreeIn work profile target sources packages)

    let compilePublishedSourceFreeWithOptimization profile target fileId source packages =
        singleSource fileId source
        |> Result.bind (fun sources ->
            compilePublishedPackageSourceFreeWithOptimization profile target sources packages)

    let compilePublishedPackageSourceFree target sources packages =
        compilePublishedPackageSourceFreeWithOptimization "baseline" target sources packages

    let compilePublishedSourceFree target fileId source packages =
        compilePublishedSourceFreeWithOptimization "baseline" target fileId source packages
