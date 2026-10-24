// What this file is:
// CompilationDriver is the compiler's one package driver (PERF-IDENTITY-001 T4.7 item 6).
// What it does:
// Demands a package's parse, imports, binding, executable check, HIR, the five admitted MIR
// transitions, ABI plan and emission as typed queries on the executor its caller supplies. Root,
// library, source-free and semantic-session compiles are demands on it; ConsumerBinding is the
// one binding route against prepared dependency imports.
// Why and how:
// Each phase product is a retained `QueryExecutor.Evaluate` value keyed `<Phase>:<package>@<16 hex>`
// (decision DK1, ruling R66): the hex is a SHA-256 over the driver's stable inputs (the package's
// content identity, the route, the verification policy and, from Imports on, the imports' identity),
// never a path, request object or dense ID, so a host can keep one executor per workspace (T4.9).
// Deterministic source rejections are fingerprinted inner products; cancellation, capacity and
// compiler failures stay outer and never acquire cache entries. A product is a function of its key,
// so its fingerprint is that key's identity (structural fingerprints of large products are not
// recomputed). Request inputs (cancellation, work checks, verification sinks) are supplied per
// request and never captured in a retained key.
// Stage-work capacity is owned by these phase queries, independent of Body/MIR family
// granularity; the executor records that ownership for compute and replay (DK1/R123).
// Route differences that exist at the base (R21, R51) are explicit DriverRoute inputs, one
// per difference: the session alone checks package-wide syntax
// capacity and authenticates FFI treaties; a leaf library binds without import selection;
// spans keep each route's names (R22). Each MIR transition runs under the
// request's verification policy (decision VC1); the rejections a Shadow transition records are
// rendered through the route's failure presentation and reported by VerificationShadow.
namespace Buk.Compiler

open System.Text
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

/// The one route that binds a package against its prepared dependency imports. Builds and the
/// semantic services (a CompilerSession given the same prepared imports) both bind here, so
/// `bukc facts` and `bukc build` resolve every name alike.
module internal ConsumerBinding =
    /// Binds the package tree against the prepared imports.
    let bind reuse execution prepared rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority tree =
        Binding.bindModuleWithImportsWithWork
            reuse
            execution
            (ImportedGenericHir.imports prepared)
            rawFfiPackage
            rawFfiAuthority
            trustedAuthority
            canonicalStdAuthority
            (ImportedGenericHir.context prepared)
            tree

    /// Lowers a bound program to HIR, completed with the imported generic templates it uses.
    let lowerHir prepared (program: ExecutableProgram) =
        ImportedGenericHir.complete prepared program (Hir.lower program)
        |> Result.map _.Hir

    let lowerHirWithReuse inputs builtins prepared (program: ExecutableProgram) =
        ImportedGenericHir.complete prepared program (Hir.lowerWithReuse inputs builtins program)
        |> Result.map _.Hir

    /// Pairs imported templates with their resolved keys when publishing a consumer.
    let projectionBound (imports: BindingImports) (bound: BoundModule) =
        { bound with
            TypeTemplates =
                ((imports.TypeTemplates
                  |> List.map (fun template ->
                      { template with
                          Definition =
                              { template.Definition with
                                  Exported = false } }))
                 @ bound.TypeTemplates)
                |> List.distinctBy _.Definition.TypeId
            TypeApplications =
                ((imports.TypeApplications |> List.filter _.Concrete) @ bound.TypeApplications)
                |> List.distinctBy _.TypeId
            FixedArrays = (imports.FixedArrays @ bound.FixedArrays) |> List.distinctBy _.TypeId
            ImportedFunctions = bound.ImportedFunctions |> List.distinctBy _.FunctionId
            ImportedFunctionTemplates = imports.FunctionTemplates |> List.map _.Function |> List.distinctBy _.FunctionId }

/// The program shape a HIR chain is admitted as: an executable (validated `Main`, `verify`) or a
/// library (`verifyLibrary`).
type internal DriverShape =
    | ExecutableShape
    | LibraryShape

/// What a package binds against.
type internal DriverImports =
    /// Prepared consumer imports: every consumer, root, dependent library and session.
    | ConsumerImports of SourceFreeConsumerImports
    /// A leaf library binds in a fresh context without import selection (base route difference,
    /// R21: no DependencyImports.select runs for it).
    | LeafImports

/// A counterfactual binding of a failed package under the given authorities (DriverImportProduct.PresentBind).
type internal DriverRebind =
    RawFfiAuthority option * TrustedAuthority option * CanonicalStdAuthority option -> Diagnostic list

/// The Imports product: what the package binds against, under which captured authority.
type internal DriverImportProduct =
    {
        Imports: DriverImports
        RawFfi: RawFfiAuthority option
        Trusted: TrustedAuthority option
        Canonical: CanonicalStdAuthority option
        /// How the route presents a binding rejection: the session and the library routes explain it
        /// by missing captured authority (a leaf library orders it first), the source-free consumer
        /// route keeps it as bound. Its first argument binds the same tree once more under other
        /// authorities and returns that binding's diagnostics, [] when it binds (a counterfactual for
        /// the explanation only: no body reuse, no product, no store write).
        PresentBind: DriverRebind -> Diagnostic list -> Diagnostic list
        /// The stable identity of these imports and authorities; every later phase key binds it.
        Identity: string
    }

/// The measurement span of each phase on one route (R22); None runs the phase unmeasured.
type internal DriverSpans =
    { Parse: string option
      Bind: string option
      HirLower: string option
      HirVerify: string option
      Mir: string option
      AbiPlan: string option }

[<RequireQualifiedAccess>]
module internal DriverSpans =
    /// Root, dependent-library and source-free consumers.
    let consumer =
        { Parse = Some "sf-parse"
          Bind = Some "sf-bind"
          HirLower = Some "sf-hir-lower"
          HirVerify = Some "sf-hir-verify"
          Mir = Some "sf-"
          AbiPlan = Some "source-free-abi-plan" }

    /// Leaf libraries (R22 split the former leaf-parse-bind and leaf-hir-lower-verify).
    let leaf =
        { Parse = Some "leaf-parse"
          Bind = Some "leaf-bind"
          HirLower = Some "leaf-hir-lower"
          HirVerify = Some "leaf-hir-verify"
          Mir = Some "leaf-"
          AbiPlan = Some "leaf-abi-plan" }

    /// Semantic sessions: only source binding is measured.
    let session =
        { Parse = None
          Bind = Some "source-binding"
          HirLower = None
          HirVerify = None
          Mir = None
          AbiPlan = None }

/// Route inputs that differ at the base (R21, R51); each is one input so its follow-up is one line.
type internal DriverRoute =
    {
        /// Session only; the build route has no package-wide syntax capacity
        /// (BUILD-SYNTAX-CAPACITY-001).
        SyntaxCapacity: bool
        /// Session only; the build route authenticates no FFI treaty (BUILD-FFI-TREATY-001).
        Treaties: WorkspaceSnapshot option
        /// Whether failures leave in member-file coordinates (session, leaf library) or in the
        /// package space the consumer routes localize at their own boundary.
        Localized: bool
        Spans: DriverSpans
    }

/// The work of one request (R52 builds it in one place): the binder's inference-work check and the
/// MIR work capability (mir-work, verify-work, trace capture and replay through the executor).
type internal DriverWork =
    { Execution: BodyExecutionInputs
      Mir: MirWork
      NativeImages: NativeImageScope option ref }

/// Everything a driver reads besides its executor and the request's cancellation.
type internal DriverInputs =
    {
        /// The package name in keys and the raw-FFI package the binder authorizes ("" for a
        /// source-free consumer).
        Package: string
        Sources: PackageSources
        /// The content identity of every input the driver reads besides the request and the
        /// Imports product (sources, manifest, dependency graph, target, profile, toolchain).
        Identity: ContentHash
        /// The compile's other key inputs: on the physical routes the compiling root and the
        /// captured authority scopes, so two compiles the base kept apart (one per root and
        /// authority scope) never share a product within a request and a product never outlives
        /// the authority it was bound under.
        Context: string list
        /// The request's verification policy name (a key input).
        Policy: string
        /// Prepares the imports of the parsed package (import selection reads the tree).
        Imports: SyntaxTree -> Result<DriverImportProduct, CompilerFailure>
        /// The Imports key's further inputs, read after the parse and before the imports are
        /// prepared: on the session route the authority the session captured (a host may keep
        /// the session's executor across requests, T4.9); empty where Context binds it.
        ImportScope: Lazy<string list>
        Verification: Lazy<Result<DriverVerification, CompilerFailure>>
        Work: DriverWork
        Instrumentation: string
        Workers: WorkerBudget
        Jobs: int
        Partitions: NativePartitionCache option
        LoaderProfile: string
        Target: TargetIdentity
        ToolchainIdentity: string
    }

/// A library emission: the package key and the native companion its projection publishes, a
/// function of the projection-bound module and the imports' declaration contracts (so it is covered
/// by the Emit key).
type internal DriverLibrary =
    { Key: StableKey
      Native: BoundModule -> DeclarationContract list -> NativeCompanion option }

[<RequireQualifiedAccess>]
module internal DriverKey =
    /// SHA-256 over length-prefixed fields.
    let hash (fields: string list) =
        let text = StringBuilder()

        for field in "buk.driver.v1" :: fields do
            text.Append(field.Length).Append(':').Append(field).Append('\n') |> ignore

        ContentHash.value (ContentHash.ofString (text.ToString()))

    /// The key of one phase (decision DK1): `<Phase>:<package>@<identity>`, the full SHA-256 hex
    /// digest; a capacity crossing shows its first 16 digits (Query.fs).
    let name phase (package: string) (identity: string) =
        let package = if package = "" then "consumer" else package
        $"{phase}:{package}@{identity}"

[<RequireQualifiedAccess>]
module internal DriverRoute =
    /// Root, dependent-library and source-free consumers: package-space failure presentation.
    let consumer =
        { SyntaxCapacity = false
          Treaties = None
          Localized = false
          Spans = DriverSpans.consumer }

    /// Leaf libraries: member-file failures (the library attributes them to its own sources).
    let leaf =
        { SyntaxCapacity = false
          Treaties = None
          Localized = true
          Spans = DriverSpans.leaf }

[<RequireQualifiedAccess>]
module internal DriverBindFailure =
    /// The outcome of a failed binding on every route: a binder invariant (category `Invariant`,
    /// PERF-IDENTITY-001 R86) is a compiler invariant failure whatever else was reported;
    /// otherwise the user's diagnostics, presented.
    let classify (present: Diagnostic list -> Diagnostic list) (diagnostics: Diagnostic list) =
        match diagnostics |> List.tryFind (fun diagnostic -> diagnostic.Category = Invariant) with
        | Some invariant -> CompilerInvariantFailure(Diagnostics.render invariant)
        | None -> UserDiagnostics(present diagnostics)

[<RequireQualifiedAccess>]
module internal DriverWork =
    /// The work checks of a physical compile (R52's one construction site on this base).
    let ofCompilation (work: CompilationHost.CompilationWork) (target: string) =
        { Execution = CompilationHost.bodyExecution work
          NativeImages = work.NativeImages
          Mir =
            { MirWork.ofExecutor
                  work.Queries
                  work.Cancellation
                  target
                  // checkMirWork/checkVerifyWork charge only in an aggregate session; workers
                  // record exactly what the serial checks charge (INT-1).
                  work.BoundAggregateWork
                  (CompilationHost.checkMirWork work)
                  (CompilationHost.checkVerifyWork work) with
                Workers = work.Workers
                Jobs = work.Jobs } }

[<RequireQualifiedAccess>]
module internal DriverInputs =
    /// The verification of a physical compile of sources, created when HIR first verifies; a
    /// `shadow` request without its directory is the request's error.
    let verification (work: CompilationHost.CompilationWork) (sources: PackageSources) =
        lazy
            (VerificationShadow.create
                work.Verification
                work.ShadowFindings
                work.Request
                (System.IO.Path.GetDirectoryName(PackageSources.manifest sources))
                sources
             |> Result.mapError InfrastructureFailure)

    /// The inputs of a physical compile of a loaded package.
    let ofSnapshot
        (work: CompilationHost.CompilationWork)
        (snapshot: WorkspaceSnapshot)
        loaderProfile
        toolchainIdentity
        context
        imports
        =
        ({ Package = snapshot.Manifest.Name
           Sources = snapshot.Sources
           Identity = snapshot.Identity
           Context = string work.BoundAggregateWork :: context
           Policy = string work.Verification
           Imports = imports
           ImportScope = lazy []
           Verification = verification work snapshot.Sources
           Work = DriverWork.ofCompilation work snapshot.Target.Triple
           Instrumentation = BuildRequest.runtimeInstrumentation work.Request
           Workers = work.Workers
           Jobs = work.Jobs
           Partitions = work.Partitions.Value
           LoaderProfile = loaderProfile
           Target = snapshot.Target
           ToolchainIdentity = toolchainIdentity }
        : DriverInputs)

/// The identity of a package's imports: given the driver's content identity, which covers the
/// whole dependency graph, prepared imports are a function of the compiler and the authority scopes
/// the package binds under.
[<RequireQualifiedAccess>]
module internal DriverImportIdentity =
    let ofAuthorities kind raw trusted canonical =
        DriverKey.hash
            [ kind
              raw |> Option.map Ffi.rawFfiScope |> Option.defaultValue "none"
              trusted |> Option.map Ffi.trustedScope |> Option.defaultValue "none"
              canonical |> Option.map Ffi.canonicalStdScope |> Option.defaultValue "none" ]

[<RequireQualifiedAccess>]
module internal DriverImportProduct =
    /// Prepared consumer imports under the captured authorities; the consumer routes keep a
    /// binding rejection as bound.
    let consumer raw trusted canonical consumer =
        ({ Imports = ConsumerImports consumer
           RawFfi = raw
           Trusted = trusted
           Canonical = canonical
           PresentBind = fun _ diagnostics -> diagnostics
           Identity = DriverImportIdentity.ofAuthorities "consumer" raw trusted canonical }
        : DriverImportProduct)

/// How the consumer routes presented a failure at the base (as SourceFreeConsumerFailure): the
/// request's own verification error is ConsumerRequest, every other failure as consumerFailure.
/// The request error is recognized by identity: it is the very failure value the verification
/// produced, which every phase propagates unchanged (no failure is rebuilt from its text).
[<RequireQualifiedAccess>]
module internal DriverFailure =
    let consumer (verification: Lazy<Result<DriverVerification, CompilerFailure>>) failure =
        match failure, verification with
        | InfrastructureFailure message, verification when
            verification.IsValueCreated
            && (match verification.Value with
                | Error refused -> obj.ReferenceEquals(refused, failure)
                | Ok _ -> false)
            ->
            ConsumerRequest message
        | failure, _ -> CompilationHost.consumerFailure failure

/// The parse of a package. Each member file's parse product is file-relative, keyed by (relative
/// path, content hash, parser identity) and counted under `files-parsed` when computed, so an edit
/// that shifts or renumbers a member leaves every other member's product reusable; `Parser.rebase`
/// places each product at its member's base and file id on retrieval, and the package tree merges
/// them in member order. Every product is a pure function of its inputs, so the hash of those
/// inputs is its exact fingerprint (`Parser.dump` names only declarations and could cut off a
/// changed tree). SYNTAX owns this body (moved from CompilerSession.Parse, ruling R25). With `syntaxCapacity` (the session
/// route) the files parse inside one package query that first checks the package-wide syntax
/// capacity; without it the file queries are demanded directly, so a build's parse adds no
/// enclosing query before its import preparation.
module internal DriverParse =
    let parsePackage
        (queries: QueryExecutor)
        (cancellation: CancellationToken)
        (workers: WorkerBudget)
        (key: string)
        (syntaxCapacity: bool)
        (sources: PackageSources)
        =
        let query key compute fingerprint =
            queries.Evaluate(
                QueryKey.create key,
                cancellation,
                (fun () -> workers.Run(cancellation, compute)),
                fingerprint,
                QueryAccounting.Internal,
                ownsWork = true
            )
            |> CompilerFailure.ofQueryResult

        // The product is file-relative and takes its member's file id and base only in
        // `Parser.rebase`, so two packages of one executor that share a member's path and content
        // share the product and each keeps its own file identity (ruling R75).
        let members () =
            PackageSources.members sources
            |> List.map (fun member' ->
                let fileKey =
                    $"ParseFile:{member'.RelativePath.Length}:{member'.RelativePath}:{ContentHash.value (Text.hash member'.Source)}:{Parser.identity}"

                query
                    fileKey
                    (fun () ->
                        queries.Count "files-parsed"
                        Ok(Parser.parseFile cancellation member'.Source))
                    (fun _ -> ContentHash.ofString fileKey)
                |> Result.map (Parser.rebase member'))
            |> List.fold
                (fun state tree ->
                    state
                    |> Result.bind (fun trees -> tree |> Result.map (fun tree -> tree :: trees)))
                (Ok [])
            |> Result.map (List.rev >> Parser.mergeMembers sources)

        if syntaxCapacity then
            query
                key
                (fun () ->
                    queries.CheckCapacity(
                        "syntax-characters",
                        queries.Limits.MaxSyntaxCharacters,
                        int64 (Text.content (PackageSources.text sources)).Length
                    )
                    |> CompilerFailure.ofQueryResult
                    |> Result.bind members)
                (fun _ -> Parser.packageFingerprint sources)
        else
            members ()

type internal CompilationDriver
    (queries: QueryExecutor, cancellation: CancellationToken, inputs: DriverInputs, route: DriverRoute) =

    let measure (span: string option) compute =
        match span with
        | Some name -> queries.Measure(name, compute)
        | None -> compute ()

    let baseIdentity =
        DriverKey.hash (
            [ ContentHash.value inputs.Identity
              ContentHash.value (PackageSources.identity inputs.Sources)
              string (SourceFileId.value (Text.fileId (PackageSources.text inputs.Sources)))
              inputs.Package
              inputs.Policy
              inputs.Instrumentation
              inputs.LoaderProfile
              inputs.Target.Triple
              inputs.ToolchainIdentity
              string route.SyntaxCapacity
              string route.Treaties.IsSome
              string route.Localized ]
            @ inputs.Context
        )

    let identityOf (product: DriverImportProduct) phase (detail: string list) =
        DriverKey.hash (baseIdentity :: product.Identity :: phase :: detail)

    // One envelope for every phase: a source rejection is an inner, fingerprinted product;
    // cancellation, capacity and compiler failures are outer and never cached. `transience` is
    // `Scope` only for the phase that owns the shared verification catalogs (ruling R95).
    let evaluateWith transience (physicalCurrent: ((unit -> bool) * (unit -> bool)) option) name compute =
        queries.Evaluate(
            QueryKey.create name,
            cancellation,
            (fun () ->
                match inputs.Workers.Run(cancellation, compute) with
                | Ok value -> Ok(Ok value)
                | Error(CompilerFailure.OwnDiagnostics inputs.Sources diagnostics) -> Ok(Error diagnostics)
                | Error failure -> Error failure),
            (function
            | Ok _ -> ContentHash.ofString ("ok|" + name)
            | Error diagnostics ->
                diagnostics
                |> Diagnostics.order
                |> List.map Diagnostics.render
                |> String.concat "\n"
                |> fun text -> ContentHash.ofString ("error|" + text)),
            QueryAccounting.Internal,
            transience,
            ?current = (physicalCurrent |> Option.map (fun (check, _) -> fun _ -> check ())),
            ?publish = (physicalCurrent |> Option.map snd),
            ownsWork = true
        )
        |> CompilerFailure.ofQueryResult
        |> Result.bind (Result.mapError UserDiagnostics)

    // Every phase demands the parse so that its query records the dependency; the route's parse
    // span times only this driver's first demand (later demands are retained hits), one span per
    // compile as at the base.
    let mutable parseMeasured = false

    let parse () =
        let span = if parseMeasured then None else route.Spans.Parse
        parseMeasured <- true

        measure span (fun () ->
            DriverParse.parsePackage
                queries
                cancellation
                inputs.Workers
                (DriverKey.name "ParsePackage" inputs.Package baseIdentity)
                route.SyntaxCapacity
                inputs.Sources)

    let importsName () =
        DriverKey.name "Imports" inputs.Package (DriverKey.hash (baseIdentity :: inputs.ImportScope.Value))

    let imports () =
        parse ()
        |> Result.bind (fun tree ->
            let name = importsName ()

            queries.Evaluate(
                QueryKey.create name,
                cancellation,
                (fun () ->
                    match inputs.Workers.Run(cancellation, fun () -> inputs.Imports tree) with
                    | Ok product -> Ok(Ok product)
                    | Error(CompilerFailure.OwnDiagnostics inputs.Sources diagnostics) -> Ok(Error diagnostics)
                    | Error failure -> Error failure),
                (function
                | Ok product -> ContentHash.ofString ("ok|" + name + "|" + product.Identity)
                | Error diagnostics ->
                    diagnostics
                    |> Diagnostics.order
                    |> List.map Diagnostics.render
                    |> String.concat "\n"
                    |> fun text -> ContentHash.ofString ("error|" + text)),
                QueryAccounting.Internal,
                ownsWork = true
            )
            |> CompilerFailure.ofQueryResult)

    // A phase after Imports: its key binds the imports' identity. Import resolution problems
    // (SEM211, SEM212, ...) are this package's source diagnostics: no binding ran.
    let phaseWithReuse
        transience
        (physicalCurrent: ((unit -> bool) * (unit -> bool)) option)
        phase
        (detail: string list)
        compute
        =
        imports ()
        |> Result.bind (function
            | Error diagnostics -> Error(UserDiagnostics diagnostics)
            | Ok product ->
                if physicalCurrent |> Option.forall (fun (check, _) -> check ()) then
                    evaluateWith
                        transience
                        physicalCurrent
                        (DriverKey.name phase inputs.Package (identityOf product phase detail))
                        (fun () -> compute product)
                else
                    compute product)

    let phaseWith transience phase detail compute =
        phaseWithReuse transience None phase detail compute

    let phase phase detail compute =
        phaseWith QueryTransience.Refuse phase detail compute

    let text = PackageSources.text inputs.Sources

    let localize failure =
        if route.Localized then
            CompilerFailure.localize inputs.Sources failure
        else
            failure

    let mirFailure generic =
        MirSourceDiagnostics.failure text generic >> localize

    let builtinsOf (product: DriverImportProduct) =
        match product.Imports with
        | ConsumerImports consumer -> consumer.Builtins
        | LeafImports -> SemanticContext.builtins (SemanticContext.create ())

    let shapeName =
        function
        | ExecutableShape -> "executable"
        | LibraryShape -> "library"

    // The `Body` family's inputs (FRONT2, T4.7 d): only an executor retained across a workspace's
    // requests keeps body products. The environment names everything the binding reads outside the
    // package source: the imports' selection and authorities, the route and the request policy.
    let bodyReuse (product: DriverImportProduct) =
        if queries.Retained then
            Some
                { Queries = queries
                  Cancellation = cancellation
                  Package = inputs.Package
                  Environment =
                    DriverKey.hash (
                        [ "bind-environment"
                          inputs.Package
                          inputs.Policy
                          inputs.LoaderProfile
                          inputs.Target.Triple
                          inputs.ToolchainIdentity
                          product.Identity
                          (match product.Imports with
                           | ConsumerImports consumer -> consumer.Selection
                           | LeafImports -> "leaf") ]
                        @ inputs.Context
                    ) }
        else
            None

    let bindWith reuse (product: DriverImportProduct) (raw, trusted, canonical) tree =
        match product.Imports with
        | ConsumerImports consumer ->
            ConsumerBinding.bind reuse inputs.Work.Execution consumer.Prepared inputs.Package raw trusted canonical tree
        | LeafImports ->
            Binding.bindPackageModuleWithWork
                reuse
                inputs.Work.Execution
                inputs.Package
                raw
                trusted
                canonical
                (SemanticContext.create ())
                tree

    let bound () =
        phase "Bind" [] (fun product ->
            match parse () with
            | Error failure -> Error failure
            | Ok tree ->
                let bound =
                    measure route.Spans.Bind (fun () ->
                        bindWith (bodyReuse product) product (product.RawFfi, product.Trusted, product.Canonical) tree)

                // The counterfactual binding PresentBind may ask for: without body reuse it stores
                // no product; only its diagnostics leave.
                let rebind authorities =
                    match bindWith None product authorities tree with
                    | Ok _ -> []
                    | Error diagnostics -> diagnostics

                match bound, route.Treaties with
                | Error diagnostics, _ -> Error(DriverBindFailure.classify (product.PresentBind rebind) diagnostics)
                | Ok module', None -> Ok module'
                | Ok module', Some snapshot ->
                    TreatyVerifier.authenticateModule snapshot module'
                    |> Result.map fst
                    |> Result.mapError (
                        String.concat "; "
                        >> fun message -> InfrastructureFailure("FFI treaty verification failed: " + message)
                    ))

    let program shape =
        phase "Program" [ shapeName shape ] (fun product ->
            bound ()
            |> Result.bind (fun bound ->
                match shape with
                | ExecutableShape ->
                    EntryPoint.validateExecutable (builtinsOf product) bound
                    |> Result.mapError UserDiagnostics
                | LibraryShape -> Ok { Module = bound; Main = None }))

    let hirLowered shape =
        phase "HirLower" [ shapeName shape ] (fun product ->
            program shape
            |> Result.bind (fun program ->
                measure route.Spans.HirLower (fun () ->
                    match product.Imports with
                    | LeafImports -> Ok(Hir.lowerWithReuse (bodyReuse product) (builtinsOf product) program)
                    | ConsumerImports consumer ->
                        ConsumerBinding.lowerHirWithReuse
                            (bodyReuse product)
                            (builtinsOf product)
                            consumer.Prepared
                            program
                        |> Result.mapError (function
                            | ImportedCompletionDiagnostics diagnostics ->
                                if route.Localized then
                                    diagnostics
                                    |> List.map (Diagnostics.localize inputs.Sources)
                                    |> Diagnostics.order
                                    |> CompilerFailure.ofPackageDiagnostics inputs.Sources
                                else
                                    UserDiagnostics diagnostics
                            | ImportedCompletionInvalid problem -> InfrastructureFailure problem))))

    let hirVerified shape =
        phase "VerifyHir" [ shapeName shape ] (fun product ->
            hirLowered shape
            |> Result.bind (fun hir ->
                inputs.Verification.Force()
                |> Result.bind (fun verification ->
                    measure route.Spans.HirVerify (fun () ->
                        hir
                        |> (match shape with
                            | ExecutableShape -> HirVerification.verify
                            | LibraryShape -> HirVerification.verifyLibrary)
                            (VerificationShadow.hirContractCheck verification.Policy)
                            (builtinsOf product)
                        |> VerificationShadow.reportHir verification
                        |> Result.mapError CompilerInvariantFailure
                        |> Result.bind (Result.mapError InfrastructureFailure)))))

    // Whether a Shadow transition of a chain recorded a rejection (PERF-VERIFY-001 T3.1), per shape.
    let shadowed = dict [ ExecutableShape, ref false; LibraryShape, ref false ]

    let mirSpan name =
        route.Spans.Mir |> Option.map (fun prefix -> prefix + name)

    let observeReuse stage counts value =
        for name, amount in counts value do
            queries.Count(stage + "-" + name, amount)

        value

    // Lowering and contract inference own the summary scheduler's substitution catalog, so a
    // transient Contracts(scc) product folds its work into this phase (ruling R95).
    let generic shape =
        phaseWith QueryTransience.Scope "MirGeneric" [ shapeName shape ] (fun product ->
            hirVerified shape
            |> Result.bind (fun hir ->
                inputs.Verification.Force()
                |> Result.map (fun verification ->
                    measure (mirSpan "mir-lower") (fun () ->
                        Pipeline.lowerUnderPolicy verification.Policy inputs.Work.Mir (builtinsOf product) hir))))

    // Runs one transition under the request's policy (VerificationShadow.transition).
    let transition shape name body step rejections =
        inputs.Verification.Force()
        |> Result.bind (fun verification ->
            VerificationShadow.transition verification shadowed[shape] (mirFailure body) name step rejections)

    // A MIR transition: today's physical spans are inclusive of the transitions they demand.
    let mirPhase name (shape: DriverShape) span compute =
        phase name [ shapeName shape ] (fun _ -> measure (mirSpan span) compute)

    // Instantiation admits the SemanticGeneric body first: its query owns the verification catalogs'
    // lifetime, so a transient Verified(function) product folds its work into it (ruling R95).
    let instantiated shape =
        phaseWith QueryTransience.Scope "InstantiateMir" [ shapeName shape ] (fun _ ->
            measure (mirSpan "mir-instantiate") (fun () ->
                generic shape
                |> Result.bind (fun body ->
                    inputs.Verification.Force()
                    |> Result.bind (fun verification ->
                        transition
                            shape
                            "Instantiated"
                            body
                            (fun () -> Pipeline.instantiateWithWork verification.Policy inputs.Work.Mir body)
                            Pipeline.shadowRejections))
                |> Result.map (observeReuse "instantiated" Pipeline.reuseCounts)))

    let specialized shape =
        mirPhase "SpecializeMir" shape "mir-specialize" (fun () ->
            generic shape
            |> Result.bind (fun body ->
                instantiated shape
                |> Result.bind (fun instantiated ->
                    inputs.Verification.Force()
                    |> Result.bind (fun verification ->
                        transition
                            shape
                            "Specialized"
                            body
                            (fun () -> Pipeline.specializeWithWork verification.Policy inputs.Work.Mir instantiated)
                            Pipeline.shadowRejections)))
            |> Result.map (observeReuse "specialized" Pipeline.reuseCounts))

    let primitive shape =
        mirPhase "PrimitiveMir" shape "mir-primitive" (fun () ->
            generic shape
            |> Result.bind (fun body ->
                specialized shape
                |> Result.bind (fun specialized ->
                    inputs.Verification.Force()
                    |> Result.bind (fun verification ->
                        transition
                            shape
                            "Primitive"
                            body
                            (fun () -> Pipeline.primitiveWithWork verification.Policy inputs.Work.Mir specialized)
                            Pipeline.shadowRejections))
                |> Result.map (observeReuse "primitive" Pipeline.reuseCounts)))

    let ready shape =
        mirPhase "CodegenReadyMir" shape "mir-codegen-ready" (fun () ->
            generic shape
            |> Result.bind (fun body ->
                primitive shape
                |> Result.bind (fun primitive ->
                    inputs.Verification.Force()
                    |> Result.bind (fun verification ->
                        transition
                            shape
                            "CodegenReady"
                            body
                            (fun () -> Pipeline.codegenReadyWithWork verification.Policy inputs.Work.Mir primitive)
                            Pipeline.verifiedShadowRejections))
                |> Result.map (observeReuse "codegen-ready" Pipeline.verifiedReuseCounts)))

    let codegenUnit shape =
        phase "CodegenUnit" [ shapeName shape ] (fun _ ->
            ready shape
            |> Result.bind (fun mir ->
                measure route.Spans.AbiPlan (fun () ->
                    Abi.planVerifiedForLoaderProfile
                        inputs.Instrumentation
                        inputs.LoaderProfile
                        inputs.Target
                        (ToolchainObservation.create inputs.ToolchainIdentity)
                        mir)
                |> Result.mapError CompilerFailure.ofCodegen))

    let verifiesEachLlvmPass () =
        inputs.Verification.Force()
        |> Result.map (fun verification -> VerificationPolicy.verifiesEachLlvmPass verification.Policy)

    // The consumer emission: the layout agreement with the imported target overlay, then the
    // executable object, or the library's projection with symbols and its object.
    let emitted shape (library: DriverLibrary option) inspect =
        CompilerBuildIdentity.withNativeImages inputs.Work.NativeImages (fun native ->
            let detail =
                [ shapeName shape
                  string inspect
                  library |> Option.map (_.Key >> StableKey.value) |> Option.defaultValue ""
                  native
                  |> Result.map ContentHash.value
                  |> Result.defaultValue "unqualified-native" ]

            let current () =
                CompilerBuildIdentity.nativeCurrent "driver-emit-current" inputs.Work.NativeImages
                |> Result.isOk

            let publish () =
                CompilerBuildIdentity.nativeCurrent "driver-emit-publish" inputs.Work.NativeImages
                |> Result.isOk

            phaseWithReuse QueryTransience.Refuse (Some(current, publish)) "Emit" detail (fun product ->
                match product.Imports with
                | LeafImports -> Error(CompilerInvariantFailure "a leaf library has no consumer emission")
                | ConsumerImports consumer ->
                    bound ()
                    |> Result.bind (fun bound ->
                        hirVerified shape
                        |> Result.bind (fun hir ->
                            generic shape
                            |> Result.bind (fun generic ->
                                ready shape
                                |> Result.bind (fun mir ->
                                    codegenUnit shape
                                    |> Result.bind (fun verified ->
                                        verifiesEachLlvmPass ()
                                        |> Result.bind (fun verifyEach ->
                                            let targetOverlay = consumer.TargetOverlay
                                            let compilation = consumer.Compilation
                                            let unit = Abi.value verified
                                            let imports = ImportedGenericHir.imports consumer.Prepared
                                            let projectionBound = ConsumerBinding.projectionBound imports bound

                                            let planned =
                                                unit.Layout.Types
                                                |> List.map (fun value -> value.TypeId, value)
                                                |> Map.ofList

                                            let mismatch =
                                                targetOverlay.Layouts
                                                |> List.tryPick (fun (key, contract) ->
                                                    if contract.Size = 0 && contract.Alignment = 1 then
                                                        None
                                                    else
                                                        match Map.tryFind key consumer.Types with
                                                        | None -> None
                                                        | Some typeId ->
                                                            match Map.tryFind typeId planned with
                                                            | Some layout when
                                                                layout.Size = contract.Size
                                                                && layout.Alignment = contract.Alignment
                                                                ->
                                                                None
                                                            | Some _ -> Some(StableKey.value key)
                                                            | None -> None)

                                            let typeApplications =
                                                compilation.TypeApplications
                                                @ consumer.ProjectionTypeApplications
                                                |> List.distinctBy _.TypeKey

                                            match mismatch, library with
                                            | Some key, _ ->
                                                Error(
                                                    InfrastructureFailure
                                                        $"BKI503 target layout mismatch for '{key}'"
                                                )
                                            | None, None ->
                                                // An inspected build renders both texts in this one emission.
                                                let emit =
                                                    (if inspect then
                                                         Backend.emitVerifiedInspectedObjectWithAsyncAbiAnchors
                                                     else
                                                         Backend.emitVerifiedObjectWithAsyncAbiAnchors)
                                                        inputs.Workers
                                                        inputs.Jobs
                                                        inputs.Partitions
                                                        cancellation
                                                        verifyEach

                                                queries.Measure(
                                                    "llvm-emit",
                                                    fun () ->
                                                        CompilerBuildIdentity.nativeCurrent
                                                            "driver-emit-backend"
                                                            inputs.Work.NativeImages
                                                        |> ignore

                                                        emit targetOverlay.AsyncAbiAnchors verified
                                                )
                                                |> Result.mapError InfrastructureFailure
                                                |> Result.map (fun artifact -> artifact, Map.empty, None)
                                            | None, Some library ->
                                                let provided =
                                                    Projection.asyncAbiAnchor
                                                        library.Key
                                                        unit.Runtime.AsyncAbiDigest

                                                queries.Measure(
                                                    "sf-projection",
                                                    fun () ->
                                                        Projection.projectModuleWithClosureAndSymbols
                                                            compilation.Contracts
                                                            compilation.Generics
                                                            compilation.Relations
                                                            typeApplications
                                                            library.Key
                                                            ProjectionCohort.current
                                                            consumer.Builtins
                                                            projectionBound
                                                            hir
                                                            (Pipeline.contracts generic)
                                                            []
                                                            None
                                                            (library.Native
                                                                projectionBound
                                                                compilation.Contracts)
                                                )
                                                |> Result.mapError (sprintf "%A" >> InfrastructureFailure)
                                                |> Result.bind (fun (projection, symbols) ->
                                                    let emit =
                                                        (if inspect then
                                                             Backend.emitVerifiedInspectedLibraryObjectWithAsyncAbiAnchors
                                                         else
                                                             Backend.emitVerifiedLibraryObjectWithAsyncAbiAnchors)
                                                            inputs.Workers
                                                            inputs.Jobs
                                                            inputs.Partitions
                                                            cancellation
                                                            verifyEach

                                                    queries.Measure(
                                                        "llvm-emit",
                                                        fun () ->
                                                            CompilerBuildIdentity.nativeCurrent
                                                                "driver-emit-backend"
                                                                inputs.Work.NativeImages
                                                            |> ignore

                                                            emit
                                                                symbols
                                                                provided
                                                                targetOverlay.AsyncAbiAnchors
                                                                verified
                                                    )
                                                    |> Result.mapError InfrastructureFailure
                                                    |> Result.map (fun artifact ->
                                                        artifact, symbols, Some projection))
                                            |> Result.map (fun (artifact, symbols, projection) ->
                                                queries.Count(
                                                    "llvm-text-renders",
                                                    int64 artifact.LlvmTextRenderCount
                                                )

                                                { Bound = bound
                                                  Projection = projection
                                                  FunctionSymbols = symbols
                                                  ProjectionBound = projectionBound
                                                  ProjectionDeclarations = compilation.Contracts
                                                  ProjectionGenerics = compilation.Generics
                                                  ProjectionRelations = compilation.Relations
                                                  ProjectionTypeApplications = typeApplications
                                                  Hir = hir
                                                  Contracts = Pipeline.contracts generic
                                                  Mir = mir
                                                  Abi = unit
                                                  Artifact = artifact })))))))))

    /// The request's verification of this driver (created when HIR first verifies).
    member _.Verification = inputs.Verification

    member _.Imports() =
        imports () |> Result.bind (Result.mapError UserDiagnostics)

    member _.Parse() = parse ()
    member _.Bound() = bound ()
    member _.Program(shape) = program shape
    member _.HirLowered(shape) = hirLowered shape
    member _.Hir(shape) = hirVerified shape
    member _.Generic(shape) = generic shape
    member _.Instantiated(shape) = instantiated shape
    member _.Specialized(shape) = specialized shape
    member _.Primitive(shape) = primitive shape
    member _.Mir(shape) = ready shape
    member _.CodegenUnit(shape) = codegenUnit shape
    member _.VerifiesEachLlvmPass() = verifiesEachLlvmPass ()

    /// The consumer compilation of an executable (library = None) or a library.
    member _.Emitted(shape, library, inspect) = emitted shape library inspect

    /// The builtins the package binds with.
    member _.Builtins() =
        imports ()
        |> Result.bind (Result.mapError UserDiagnostics)
        |> Result.map builtinsOf
