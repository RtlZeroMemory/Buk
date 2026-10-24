// What this file is:
// SemanticDocument and CompilerSession own editor snapshots and the semantic services of one.
// What it does:
// Version-checks document updates; a session demands its package's phases from the one
// CompilationDriver and adds the semantic services (diagnostics, explanations, borrow
// diagnostics, public projection, objects for measurement). Every session resolves imports
// through DependencyImports (MD6), and Candidate sessions for canonical fixes keep that provider.
// Why and how:
// Document mutation is locked; each session holds one immutable workspace snapshot while
// QueryExecutor owns caching, dependency tracking, cancellation and query limits. The driver runs
// on the session route (R21): package-wide syntax capacity, FFI treaty authentication, localized
// failures are session-only inputs of the same phases.
// Object requests retain physical results only under the held native image scope;
// refusal retains semantic preparation with its original demand accounting and emits fresh.
namespace Buk.Compiler

open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

/// A single open document: the only member file of a single-module package. Saving its
/// contents is the adapter's responsibility.
type SemanticDocument internal (initial: WorkspaceSnapshot, limits: QueryLimits) =
    let gate = obj ()
    let fileId = Text.fileId (PackageSources.text initial.Sources)
    let mutable snapshot = initial
    let mutable version = System.Guid.NewGuid().ToString("N")

    let read () : SemanticDocumentSnapshotV1 =
        { Version = version
          SnapshotIdentity = ContentHash.value snapshot.Identity
          FileIdentity = (PackageSources.primary snapshot.Sources).Path
          SourceFingerprint = ContentHash.value (Text.hash (PackageSources.text snapshot.Sources))
          Source = Text.bytes (PackageSources.text snapshot.Sources) }

    member internal _.Capture() = lock gate (fun () -> version, snapshot)
    member internal _.Limits = limits
    member _.Read() = lock gate read

    // Copy and admit bytes before taking the gate; compare the expected version and
    // replace source/identity/version together under the lock. Concurrent stale edits
    // cannot commit, and sessions already holding an older snapshot remain unchanged.
    member _.Update(expectedVersion, source: byte array) =
        let capacity name maximum observed =
            Error(
                CompilationCapacity
                    { Key = "Document.Edit"
                      Limit = name
                      Maximum = maximum
                      Observed = int64 observed
                      Location = None }
            )

        if isNull source then
            Error(InfrastructureFailure "SVC015 document source is null")
        elif source.Length > limits.MaxSourceBytes then
            capacity "source-bytes" limits.MaxSourceBytes source.Length
        else
            Text.admit fileId (Array.copy source)
            |> Result.mapError (fun problem -> InfrastructureFailure $"SVC002 {problem}")
            |> Result.bind (fun admitted ->
                if (Text.content admitted).Length > limits.MaxSyntaxCharacters then
                    capacity "syntax-characters" limits.MaxSyntaxCharacters (Text.content admitted).Length
                else
                    lock gate (fun () ->
                        if version <> expectedVersion then
                            Error(InfrastructureFailure "SVC016 document version is stale")
                        else
                            match
                                PackageSources.replace
                                    (PackageSources.primary snapshot.Sources).RelativePath
                                    admitted
                                    snapshot.Sources
                            with
                            | Error problem -> Error(InfrastructureFailure $"SVC017 {problem}")
                            | Ok sources ->
                                snapshot <- WorkspaceSnapshot.withSources sources snapshot

                                version <- System.Guid.NewGuid().ToString("N")
                                Ok(read ())))

// A session never follows document edits. The host captures a versioned snapshot and
// constructs a session for that value; its semantic services and the one CompilationDriver share
// its context and executor. `dependencyImports` prepares the package's dependency imports through
// the build's route (PackageCompilation.consumerImports); the session's driver binds and lowers
// through ConsumerBinding with those imports, with or without dependencies.
type internal CompilerSession
    (
        snapshot: WorkspaceSnapshot,
        queries: QueryExecutor,
        request: BuildRequest,
        jobs: int,
        dependencyImports:
            QueryExecutor
                -> WorkspaceSnapshot
                -> Result<FfiBindgen.CapturedAuthorities, CompilerFailure>
                -> Result<FfiBindgen.CapturedAuthorities * SourceFreeConsumerImports, CompilerFailure>
    ) =
    let cancellation = request.Cancellation

    // Prepared once per session: the dependency closure is compiled and loaded only once.
    // The provider owns separate work accounting; expose its actual preparation
    // here so the enclosing Imports time does not hide it as source binding.
    // The session's one authority capture: its Imports key binds it (read after the parse, so a
    // host keeping this executor never serves imports prepared under other grants) and its
    // preparation compiles the libraries under it.
    let authorities =
        lazy (FfiBindgen.captureAuthorities request queries.Limits snapshot)

    let preparedImports =
        lazy (queries.Measure("consumer-imports", fun () -> dependencyImports queries snapshot authorities.Value))

    let semantics = SemanticContext.create ()
    let builtins = SemanticContext.builtins semantics

    let checkMirWork () =
        queries.CheckWork(cancellation, "mir-work", queries.Limits.MaxMirWork)

    // The checks Production skips charge their own counter (ruling R7).
    let checkVerifyWork () =
        queries.CheckWork(cancellation, "verify-work", queries.Limits.MaxMirWork)

    // The MIR work capability of this session's requests (ruling R52).
    // Its checks always charge the request counters (QueryExecutor.CheckWork).
    let mirWork =
        { MirWork.ofExecutor queries cancellation snapshot.Target.Triple true checkMirWork checkVerifyWork with
            Workers = request.Workers
            Jobs = jobs }

    let mirFailure generic =
        MirSourceDiagnostics.failure (PackageSources.text snapshot.Sources) generic
        >> CompilerFailure.localize snapshot.Sources

    // The request's verification policy for this package (decision VC1); an invalid setting
    // refuses every MIR demand of the session.
    let verification =
        BuildRequest.verification request
        |> Result.bind (fun policy ->
            VerificationShadow.create
                policy
                (ShadowFindingCount())
                request
                (System.IO.Path.GetDirectoryName snapshot.ManifestPath)
                snapshot.Sources)
        |> Result.mapError InfrastructureFailure

    // The one driver on the session route (R21): the session alone checks the package-wide syntax
    // capacity, authenticates FFI treaties, explains a binding rejection by missing captured
    // authority and localizes its failures.
    // The scope the session's imports are prepared under: the root's authority scopes and every
    // grant and receipt image the capture read (so the dependencies' authority too).
    let importScope =
        lazy
            (match authorities.Value with
             | Ok captured ->
                 let raw, trusted, canonical = FfiBindgen.authoritiesFor captured snapshot

                 DriverImportIdentity.ofAuthorities "consumer" raw trusted canonical
                 :: (FfiBindgen.capturedInputs captured
                     |> List.map (fun (path, hash) -> $"{path}={hash}"))
             | Error _ -> [ "authority-unavailable" ])

    // The product's identity is that scope: every later phase key binds it.
    let importProduct _ =
        preparedImports.Force()
        |> Result.map (fun (authorities, consumer) ->
            let raw, trusted, canonical = FfiBindgen.authoritiesFor authorities snapshot

            ({ Imports = ConsumerImports consumer
               RawFfi = raw
               Trusted = trusted
               Canonical = canonical
               PresentBind = fun rebind -> FfiBindgen.explainWithCaptured authorities snapshot (Some rebind)
               Identity = DriverKey.hash importScope.Value }
            : DriverImportProduct))

    let inputs: DriverInputs =
        { Package = snapshot.Manifest.Name
          Sources = snapshot.Sources
          Identity = snapshot.Identity
          Context = []
          Policy =
            BuildRequest.verification request
            |> Result.map string
            |> Result.defaultValue "invalid"
          Imports = importProduct
          ImportScope = importScope
          Verification = lazy verification
          Work =
            { Execution =
                CompilationHost.bodyExecutionOn queries cancellation request.Workers jobs (fun () ->
                    queries.CheckWork(cancellation, "inference-work", queries.Limits.MaxInferenceWork))
              NativeImages = ref None
              Mir = mirWork }
          Instrumentation = BuildRequest.runtimeInstrumentation request
          Workers = request.Workers
          Jobs = jobs
          Partitions = None
          LoaderProfile = snapshot.Profile
          Target = snapshot.Target
          ToolchainIdentity = snapshot.ToolchainIdentity }

    // Every own-session product binds the complete semantic input scope (H2-SCOPE1/R112),
    // including a second session on the same snapshot. Forcing the existing ImportScope
    // captures and checks current authority before a cached success can be returned.
    let snapshotKey =
        lazy
            ("@"
             + DriverKey.hash (
                 [ ContentHash.value snapshot.Identity; inputs.Policy; inputs.Instrumentation ]
                 @ inputs.ImportScope.Value
             ))

    let query key compute fingerprint =
        queries.Evaluate(QueryKey.create (key + snapshotKey.Value), cancellation, compute, fingerprint)
        |> CompilerFailure.ofQueryResult

    let driver =
        CompilationDriver(
            queries,
            cancellation,
            inputs,
            { SyntaxCapacity = true
              Treaties = Some snapshot
              Localized = true
              Spans = DriverSpans.session }
        )

    // The package's own driver failures leave the session in the shape DIAG-003 item 3 fixes
    // (BP-R100): the consumer route reports in package space, so they are localized here, once;
    // a dependency's attributed failure passes unchanged.
    let localized result =
        result
        |> Result.mapError (function
            | UserDiagnostics _ as failure -> CompilerFailure.localize snapshot.Sources failure
            | failure -> failure)

    // A driver product whose source rejection the session keeps as an inner result.
    let inner =
        function
        | Ok value -> Ok(Ok value)
        | Error(CompilerFailure.OwnDiagnostics snapshot.Sources diagnostics) -> Ok(Error diagnostics)
        | Error failure -> Error failure

    member _.Snapshot = snapshot
    member _.Queries = queries
    member _.Cancellation = cancellation
    /// The request this session serves (environment, directory and diagnostic verification).
    member _.Request = request
    /// The session's one driver.
    member _.Driver = driver

    /// A session of another snapshot of this package (a candidate repair) that binds through the
    /// same route as this one, with the supplied query executor.
    member _.Candidate(candidate: WorkspaceSnapshot, candidateQueries: QueryExecutor) =
        CompilerSession(candidate, candidateQueries, request, jobs, dependencyImports)

    /// Evaluates a candidate within its own request scope (R97). Equal limits share the
    /// parent's content-keyed cache; a different policy gets a fresh executor. The callback
    /// covers the candidate's whole lifetime, so it never releases the shared parent.
    member this.WithCandidate<'T>
        (
            candidate: WorkspaceSnapshot,
            candidateLimits: QueryLimits,
            candidateMeasure: bool,
            evaluate: CompilerSession -> 'T
        ) : 'T =
        let run candidateQueries =
            evaluate (this.Candidate(candidate, candidateQueries))

        if candidateLimits = queries.Limits then
            queries.Nested(fun () -> run queries)
        else
            let candidateQueries = QueryExecutor(candidateLimits, measure = candidateMeasure)

            try
                run candidateQueries
            finally
                candidateQueries.Release()

    member _.Workspace() =
        query "Manifest:package" (fun () -> Ok snapshot) _.Identity

    member _.Parse() = driver.Parse()

    // Source rejection is an inner Result so diagnostics remain a successful query product.
    // Host/treaty failure remains the outer failure; executable Main policy runs later in
    // Typecheck rather than narrowing the language-generic module binder.
    member _.TypecheckModule() = driver.Bound() |> inner

    member _.Typecheck() = driver.Program ExecutableShape |> inner

    member this.Diagnostics() =
        query
            "Diagnostics:entry"
            (fun () ->
                this.Typecheck()
                |> Result.bind (function
                    // Bind asks for Diagnostics only on this source-error branch. Stop here
                    // before entering HIR/MIR so that query dependency cannot cycle.
                    | Error diagnostics ->
                        diagnostics
                        |> List.map (Diagnostics.localize snapshot.Sources)
                        |> Diagnostics.order
                        |> Ok
                    | Ok _ ->
                        // Build admits completed imported HIR and every MIR transition. Reuse
                        // that spine; its source errors are already localized at their boundary.
                        match this.Mir() with
                        | Ok _ -> Ok []
                        | Error(CompilerFailure.OwnDiagnostics snapshot.Sources diagnostics) ->
                            Ok(Diagnostics.order diagnostics)
                        | Error failure -> Error failure))
            (Diagnostics.order
             >> List.map Diagnostics.render
             >> String.concat "\n"
             >> ContentHash.ofString)

    member this.Bind() =
        this.Typecheck()
        |> Result.bind (function
            | Ok program -> Ok program
            | Error _ ->
                this.Diagnostics()
                |> Result.bind (fun localized -> Error(CompilerFailure.ofPackageDiagnostics snapshot.Sources localized)))

    member this.BindModule() =
        this.TypecheckModule()
        |> Result.bind (function
            | Ok module' -> Ok module'
            | Error diagnostics ->
                diagnostics
                |> List.map (Diagnostics.localize snapshot.Sources)
                |> Diagnostics.order
                |> CompilerFailure.ofPackageDiagnostics snapshot.Sources
                |> Error)

    member this.HirBody() =
        this.Bind()
        |> Result.bind (fun _ -> driver.HirLowered ExecutableShape |> localized)

    member this.Hir() =
        this.Bind() |> Result.bind (fun _ -> driver.Hir ExecutableShape |> localized)

    // Every MIR demand first refuses an invalid verification setting, then reports the
    // session's own source rejections, then the driver's MIR chain.
    member private this.MirChain(demand: DriverShape -> Result<'T, CompilerFailure>) =
        verification
        |> Result.bind (fun _ -> this.Hir())
        |> Result.bind (fun _ -> demand ExecutableShape |> localized)

    member this.MirGeneric() = this.MirChain driver.Generic

    member this.InstantiatedMir() = this.MirChain driver.Instantiated

    member this.SpecializedMir() = this.MirChain driver.Specialized

    member this.PrimitiveMir() = this.MirChain driver.Primitive

    member this.Mir() = this.MirChain driver.Mir

    member this.VerifiedCodegenUnit() =
        this.Mir()
        |> Result.bind (fun _ -> driver.CodegenUnit ExecutableShape |> localized)

    /// Whether LLVM verifies this session's modules after every pass: its policy is Paranoid.
    member _.VerifiesEachLlvmPass() =
        verification
        |> Result.map (fun verification -> VerificationPolicy.verifiesEachLlvmPass verification.Policy)

    member this.CodegenUnit() =
        this.VerifiedCodegenUnit() |> Result.map Abi.value

    member this.ObjectFile() =
        CompilerBuildIdentity.withNativeImages inputs.Work.NativeImages (fun native ->
            let identity =
                native
                |> Result.map ContentHash.value
                |> Result.defaultValue "unqualified-native"

            let emit unit =
                this.VerifiesEachLlvmPass()
                |> Result.bind (fun each ->
                    CompilerBuildIdentity.nativeCurrent "session-backend" inputs.Work.NativeImages
                    |> ignore

                    Backend.emitVerifiedObject request.Workers jobs None cancellation each unit
                    |> Result.mapError InfrastructureFailure)

            match native with
            | Ok _ ->
                let current () =
                    CompilerBuildIdentity.nativeCurrent "session-current" inputs.Work.NativeImages
                    |> Result.isOk

                let publish () =
                    CompilerBuildIdentity.nativeCurrent "session-publish" inputs.Work.NativeImages
                    |> Result.isOk

                queries.Evaluate(
                    QueryKey.create ("ObjectFile:Main@" + identity + snapshotKey.Value),
                    cancellation,
                    (fun () -> this.VerifiedCodegenUnit() |> Result.bind emit),
                    (fun artifact -> NativeObjects.identity artifact.Objects),
                    current = (fun _ -> current ()),
                    publish = publish
                )
                |> CompilerFailure.ofQueryResult
            | Error _ ->
                // Keep the original demand/accounting envelope over semantic preparation,
                // but neither retain nor replay a native artifact without image authority.
                // This emit runs outside Evaluate, so it owns the same cancellation
                // conversion the query path performs.
                query "ObjectFileInput:Main@unqualified-native" this.VerifiedCodegenUnit EmissionPlan.inputFingerprint
                |> Result.bind (fun unit ->
                    try
                        emit unit
                    with :? System.OperationCanceledException when cancellation.IsCancellationRequested ->
                        Error CompilationCancelled))

    // The public projection pipeline over the package's prepared imports, with one projection
    // entry point: the interface itself, or the interface with its emitted symbol table.
    member private this.ProjectPublic project =
        this.BindModule()
        |> Result.bind (fun bound ->
            preparedImports.Force()
            |> Result.bind (fun (_, consumer) ->
                verification
                |> Result.bind (fun verification ->
                    driver.Hir LibraryShape
                    |> localized
                    |> Result.map (fun hir -> verification, hir))
                |> Result.bind (fun (verification, hir) ->
                    let generic = Pipeline.lowerWithWork mirWork builtins hir

                    Pipeline.checkedContracts verification.Policy generic
                    |> Result.mapError (mirFailure generic)
                    |> Result.bind (fun contracts ->
                        StableKey.create snapshot.Manifest.Name
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun package ->
                            project
                                consumer.Compilation.Contracts
                                consumer.Compilation.Generics
                                consumer.Compilation.Relations
                                (consumer.Compilation.TypeApplications @ consumer.ProjectionTypeApplications
                                 |> List.distinctBy _.TypeKey)
                                package
                                ProjectionCohort.current
                                builtins
                                (ConsumerBinding.projectionBound
                                    (ImportedGenericHir.imports consumer.Prepared)
                                    bound)
                                hir
                                contracts
                                []
                                None
                                None
                            |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}"))))))

    member this.PublicProjection() =
        query
            "PackageInterface:entry"
            (fun () -> this.ProjectPublic Projection.projectModuleWithClosure)
            Projection.inputPublicContract

    /// Projection's emitted symbol table (FunctionId to code symbol or C export name):
    /// evidence that HIR function keys equal projection's keys per function.
    member internal this.PublicProjectionSymbols() =
        query
            "PackageInterfaceSymbols:entry"
            (fun () -> this.ProjectPublic Projection.projectModuleWithClosureAndSymbols)
            (fst >> Projection.inputPublicContract)
        |> Result.map snd

    // Public projection supplies normalized contracts; optional MIR witnesses supplement
    // them for executable borrow/suspension queries. Unsupported history stays explicit
    // and this report does not itself establish an equivalent source repair.
    member this.Explain(subject: string) =
        query
            ("SemanticExplanation:" + subject)
            (fun () ->
                this.BindModule()
                |> Result.bind (fun bound ->
                    if not bound.ErasedInterfaces.IsEmpty then
                        Ok(
                            SemanticExplanations.unsupported
                                subject
                                (ContentHash.value snapshot.Identity)
                                (PackageSources.primary snapshot.Sources).Path
                                "The public contract format does not yet represent erased-interface runtime dispatch. Explanation and repair are unavailable for this module; this report does not establish source validity."
                        )
                    else
                        this.PublicProjection()
                        |> Result.bind (fun projection ->
                            let report =
                                SemanticExplanations.contracts
                                    subject
                                    (ContentHash.value snapshot.Identity)
                                    (Some (PackageSources.primary snapshot.Sources).Path)
                                    (ContentHash.value (Projection.inputPublicContract projection))
                                    projection.Declarations
                                    projection.Relations
                                    projection.FixedArrays
                                    projection.Conformances

                            let report =
                                if subject = "borrow" then
                                    report
                                else
                                    let operations =
                                        SemanticExplanations.sourceOperations
                                            (fun () ->
                                                queries.CheckWork(
                                                    cancellation,
                                                    "explanation-work",
                                                    queries.Limits.MaxEvaluations
                                                ))
                                            subject
                                            (ContentHash.value snapshot.Identity)
                                            bound

                                    { report with
                                        Explanations = report.Explanations @ operations
                                        UnsupportedReason =
                                            Some
                                                "Source-operation facts cover closure authority, selected call ownership, typed-failure continuations, storage destinations and explicit Panic; other private causes and path-sensitive history are unavailable." }

                            if subject = "storage" && snapshot.Manifest.Kind = "executable" then
                                this.CodegenUnit()
                                |> Result.map (fun unit ->
                                    { report with
                                        Explanations =
                                            report.Explanations
                                            @ SemanticExplanations.targetStorageFootprint
                                                report.SnapshotIdentity
                                                unit })
                            elif subject = "execution" && snapshot.Manifest.Kind = "executable" then
                                this.MirGeneric()
                                |> Result.bind (fun generic ->
                                    verification
                                    |> Result.bind (fun verification ->
                                        Pipeline.suspensionConflictsWithWork
                                            verification.Policy
                                            checkVerifyWork
                                            checkMirWork
                                            generic
                                        |> Result.mapError (mirFailure generic)))
                                |> Result.map (fun suspensionConflicts ->
                                    let conflicts =
                                        suspensionConflicts
                                        |> List.map (fun sourced ->
                                            let conflict = sourced.Suspension
                                            let local = sourced.ValueOrigin
                                            let suspension = sourced.SuspensionOrigin

                                            let witnesses =
                                                [ "live-value", local; "suspension", suspension ]
                                                |> List.choose (fun (role, range) ->
                                                    range
                                                    |> Option.map (fun range ->
                                                        { Role = role
                                                          File = None
                                                          Range =
                                                            { Start = range.Start
                                                              Length = range.Length } }))

                                            let requirement, cause =
                                                match conflict.Requirement with
                                                | NoSuspendRequirement ->
                                                    "NoSuspend",
                                                    "A NoSuspend value remains live across this suspension."
                                                | RetainedSharedBackingRequirement ->
                                                    "retained-backing",
                                                    "The live borrowed value has no proven retained backing across this suspension."
                                                | ClosureEnvironmentRequirement ->
                                                    "closure-environment",
                                                    "The live value holds a closure environment whose site runs again while it is held."
                                                | ErasedSelectableDispatchRequirement ->
                                                    "erased-selectable",
                                                    "The invoked callable type stays Selectable after specialization (runtime-erased dispatch)."
                                                | ContextRequirement fact ->
                                                    string fact,
                                                    "The suspension resume policy does not preserve the live value's required context."

                                            let identity =
                                                report.SnapshotIdentity
                                                + ":suspension:"
                                                + requirement
                                                + ":"
                                                + (witnesses
                                                   |> List.map (fun witness ->
                                                       $"{witness.Role}:{witness.Range.Start}:{witness.Range.Length}")
                                                   |> String.concat ",")

                                            { SubjectIdentity = identity
                                              Name = "invalid suspension crossing"
                                              Truth =
                                                [ { Kind = "suspension-conflict"
                                                    Subject = identity
                                                    Properties = [ "requirement", requirement ] } ]
                                              Cause = cause
                                              Witnesses = witnesses
                                              Consequence =
                                                "The function cannot be instantiated while this value crosses the suspension."
                                              UnsupportedReason =
                                                Some(
                                                    "No semantics-preserving repair has been proven for this crossing."
                                                    + (if local.IsNone then
                                                           " The source origin of the live value is unavailable."
                                                       else
                                                           "")
                                                    + (if suspension.IsNone then
                                                           " The source origin of the suspension is unavailable."
                                                       else
                                                           "")
                                                ) })
                                        |> List.distinct

                                    { report with
                                        Explanations = report.Explanations @ conflicts })
                            elif subject <> "borrow" || snapshot.Manifest.Kind <> "executable" then
                                Ok report
                            else
                                // The build's own SemanticGeneric verification is the one producer
                                // (ruling BP-R97): its rejections in report order (DS1), located
                                // against the SemanticGeneric body and rendered exactly as the
                                // build renders them. An invariant rejection is the build's failure.
                                this.MirGeneric()
                                |> Result.bind (fun body ->
                                    verification
                                    |> Result.bind (fun verification ->
                                        let rejections =
                                            Pipeline.semanticGenericRejectionsWithWork
                                                verification.Policy
                                                mirWork
                                                body

                                        let failures = rejections |> List.map (mirFailure body)

                                        match
                                            failures
                                            // A source rejection is the package's own diagnostics
                                            // (DIAG-003 item 3: they arrive with its sources).
                                            |> List.tryFind (
                                                CompilerFailure.ownDiagnostics snapshot.Sources >> Option.isNone
                                            )
                                        with
                                        | Some failure -> Error failure
                                        | None ->
                                            let witness role (range: TextRange) : SemanticWitnessV1 =
                                                match PackageSources.localize range snapshot.Sources with
                                                | Some(member', local) ->
                                                    { Role = role
                                                      File = Some member'.RelativePath
                                                      Range =
                                                        { Start = local.Start
                                                          Length = local.Length } }
                                                | None ->
                                                    { Role = role
                                                      File = None
                                                      Range =
                                                        { Start = range.Start
                                                          Length = range.Length } }

                                            let located =
                                                rejections
                                                |> List.collect (function
                                                    | SourceViolation violation ->
                                                        (Pipeline.locateSourceViolation body violation)
                                                            .LocatedBorrows
                                                    | InvariantViolation _ -> [])

                                            // Instances of one template (and several MIR points of one
                                            // source operation) witness the same source conflict once.
                                            let explanations =
                                                located
                                                |> List.map (fun sourced ->
                                                    let origins = sourced.BorrowOrigins

                                                    let witnesses =
                                                        [ "activation", origins.ConflictOrigin
                                                          "borrow-issued", origins.IssuedOrigin
                                                          "later-use", origins.WitnessUseOrigin
                                                          "source-place", origins.SourceOrigin
                                                          "borrowed-item", origins.ItemOrigin ]
                                                        @ (origins.BackingOrigins
                                                           |> List.map (fun range -> "backing-place", range))
                                                        |> List.choose (fun (role, origin) ->
                                                            origin |> Option.map (witness role))

                                                    witnesses, sourced)
                                                |> List.groupBy fst
                                                |> List.map (fun (witnesses, sourced) ->
                                                    let conflicts = sourced |> List.map (snd >> _.Borrow)

                                                    let identity =
                                                        report.SnapshotIdentity
                                                        + ":borrow:"
                                                        + (witnesses
                                                           |> List.map (fun witness ->
                                                               let file = witness.File |> Option.defaultValue ""
                                                               $"{witness.Role}:{file}:{witness.Range.Start}:{witness.Range.Length}")
                                                           |> String.concat ",")

                                                    { SubjectIdentity = identity
                                                      Name = "conflicting borrow activation"
                                                      Truth =
                                                        [ { Kind = "borrow-conflict"
                                                            Subject = identity
                                                            Properties =
                                                              [ "relations",
                                                                conflicts
                                                                |> List.map (fun value -> string value.LoanKind)
                                                                |> List.distinct
                                                                |> String.concat ", "
                                                                "witness-use",
                                                                if
                                                                    (snd sourced.Head)
                                                                        .BorrowOrigins.WitnessUseOrigin.IsSome
                                                                then
                                                                    "reachable after activation"
                                                                else
                                                                    "not available" ] } ]
                                                      Cause =
                                                        "Conflicting "
                                                        + (conflicts
                                                           |> List.map (fun value ->
                                                               MirSourceDiagnostics.conflictName value.LoanKind)
                                                           |> List.distinct
                                                           |> String.concat "/")
                                                        + " while the borrowed item remains live."
                                                      Witnesses = witnesses
                                                      Consequence =
                                                        "The activation is rejected; its live borrow must retain the authenticated backing and invalidation contract."
                                                      UnsupportedReason =
                                                        Some
                                                            "No semantics-preserving repair has been proven for this conflict." })

                                            let diagnostics =
                                                failures
                                                |> List.collect (
                                                    CompilerFailure.ownDiagnostics snapshot.Sources
                                                    >> Option.defaultValue []
                                                )
                                                |> List.distinct
                                                |> List.map (
                                                    SemanticServices.semanticDiagnosticIn snapshot.Sources
                                                )

                                            Ok
                                                { report with
                                                    Explanations = report.Explanations @ explanations
                                                    Diagnostics = diagnostics })))))
            (SemanticExplanations.renderJson >> ContentHash.ofString)
