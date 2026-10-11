// What this file is:
// SemanticDocument and CompilerSession own editor snapshots and snapshot-scoped compiler queries.
// What it does:
// Version-checks document updates and coordinates binding, verified IR, emission and explanations.
// ConsumerBinding binds and lowers one package against prepared dependency imports; both this
// session and the source-free host compile through it. Every session resolves imports through
// DependencyImports (MD6), and Candidate sessions for canonical fixes keep that provider.
// Why and how:
// Document mutation is locked; each session holds one immutable workspace snapshot and semantic
// context while QueryExecutor owns caching, dependency tracking, cancellation and query limits.
// CompilationDriver owns its admitted MIR phase queries, shared with physical package compilation.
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
                      Observed = int64 observed }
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

/// The one route that binds a package against its prepared dependency imports. Builds
/// (compileSourceFreeModules) and the semantic services (a CompilerSession given the same prepared
/// imports) both bind here, so `bukc facts` and `bukc build` resolve every name alike.
module internal ConsumerBinding =
    /// Binds the package tree against the prepared imports.
    let bind checkWork prepared rawFfiPackage rawFfiAuthority trustedAuthority canonicalStdAuthority tree =
        Binding.bindModuleWithImportsWithWork
            checkWork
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

// A session never follows document edits. The host captures a versioned snapshot and
// constructs a session for that value; stage queries below share its context and executor.
// `dependencyImports` prepares the package's dependency imports through the build's route
// (PackageCompilation.consumerImports); a session given it binds and lowers through ConsumerBinding
// with those imports, with or without dependencies.
type internal CompilerSession
    (
        snapshot: WorkspaceSnapshot,
        queries: QueryExecutor,
        request: BuildRequest,
        dependencyImports:
            QueryExecutor
                -> WorkspaceSnapshot
                -> Result<FfiBindgen.CapturedAuthorities * SourceFreeConsumerImports, CompilerFailure>,
        ?previousMir: MirReuseFacts
    ) as this =
    let cancellation = request.Cancellation

    // Prepared once per session: the dependency closure is compiled and loaded only once.
    // The provider owns separate work accounting; expose its actual preparation
    // here so the enclosing BindModule time does not hide it as source binding.
    let preparedImports =
        lazy (queries.Measure("consumer-imports", fun () -> dependencyImports queries snapshot))

    let semantics = SemanticContext.create ()
    let builtins = SemanticContext.builtins semantics

    let checkMirWork () =
        queries.CheckWork(cancellation, "mir-work", queries.Limits.MaxMirWork)

    // The checks Production skips charge their own counter (ruling R7).
    let checkVerifyWork () =
        queries.CheckWork(cancellation, "verify-work", queries.Limits.MaxMirWork)

    // MIR supplies the conflicts and their source ranges; MirSourceDiagnostics names them.
    // Source names only improve display and never change borrow admission.
    let borrowDiagnostics checkWork body =
        Pipeline.borrowConflictsWithWork checkWork body
        |> MirSourceDiagnostics.borrowDiagnostics (PackageSources.text snapshot.Sources)

    let mirFailure generic =
        MirSourceDiagnostics.failure (PackageSources.text snapshot.Sources) generic
        >> CompilerFailure.localize snapshot.Sources

    let query key compute fingerprint =
        queries.Evaluate(QueryKey.create key, cancellation, compute, fingerprint)
        |> CompilerFailure.ofQueryResult

    let lowerHir program =
        preparedImports.Force()
        |> Result.bind (fun (_, consumer) ->
            ConsumerBinding.lowerHir consumer.Prepared program
            |> Result.mapError (function
                | ImportedCompletionDiagnostics diagnostics ->
                    diagnostics
                    |> List.map (Diagnostics.localize snapshot.Sources)
                    |> Diagnostics.order
                    |> UserDiagnostics
                | ImportedCompletionInvalid problem -> InfrastructureFailure problem))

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

    let compilation =
        lazy
            (verification
             |> Result.map (fun verification ->
                 CompilationDriver(
                     RetainedPhases(queries, cancellation, ":Main"),
                     builtins,
                     checkMirWork,
                     checkVerifyWork,
                     verification,
                     mirFailure,
                     (fun () -> this.Hir()),
                     ?previousMir = previousMir
                 )))

    member _.Snapshot = snapshot
    member _.Queries = queries
    member _.Cancellation = cancellation
    /// The request this session serves (environment, directory and diagnostic verification).
    member _.Request = request

    /// A session of another snapshot of this package (a candidate repair) that binds through the
    /// same route as this one, with its own query executor.
    member _.Candidate(candidate: WorkspaceSnapshot, candidateQueries: QueryExecutor) =
        let previous =
            if compilation.IsValueCreated then
                compilation.Value |> Result.toOption |> Option.bind _.ReuseFacts()
            else
                None

        CompilerSession(candidate, candidateQueries, request, dependencyImports, ?previousMir = previous)

    member _.BorrowDiagnostics(body) =
        query
            ("BorrowDiagnostics:" + ContentHash.value (Pipeline.fingerprint body))
            (fun () -> Ok(borrowDiagnostics checkMirWork body))
            (List.map Diagnostics.render >> String.concat "\n" >> ContentHash.ofString)

    member _.Workspace() =
        query "Manifest:package" (fun () -> Ok snapshot) _.Identity

    // Each member file's parse product is file-relative, keyed by (relative path, content hash,
    // parser identity) and counted under `files-parsed` when computed, so an edit that shifts or
    // renumbers a member leaves every other member's product reusable; `Parser.rebase` places
    // each product at its member's base and the package tree merges them in member order. Every
    // product is a pure function of its inputs, so the hash of those inputs is its exact
    // fingerprint (`Parser.dump` names only declarations and could cut off a changed tree).
    member this.Parse() =
        query
            "ParsePackage"
            (fun () ->
                this.Workspace()
                |> Result.bind (fun workspace ->
                    queries.CheckCapacity(
                        "syntax-characters",
                        queries.Limits.MaxSyntaxCharacters,
                        int64 (Text.content (PackageSources.text workspace.Sources)).Length
                    )
                    |> CompilerFailure.ofQueryResult
                    |> Result.bind (fun () ->
                        PackageSources.members workspace.Sources
                        |> List.map (fun member' ->
                            let key =
                                $"ParseFile:{member'.RelativePath.Length}:{member'.RelativePath}:{ContentHash.value (Text.hash member'.Source)}:{Parser.identity}"

                            query
                                key
                                (fun () ->
                                    queries.Count "files-parsed"
                                    Ok(Parser.parseFile cancellation member'.Source))
                                (fun _ -> ContentHash.ofString key)
                            |> Result.map (Parser.rebase member'))
                        |> List.fold
                            (fun state tree ->
                                state
                                |> Result.bind (fun trees -> tree |> Result.map (fun tree -> tree :: trees)))
                            (Ok [])
                        |> Result.map (List.rev >> Parser.mergeMembers workspace.Sources))))
            (fun _ -> Parser.packageFingerprint snapshot.Sources)

    member this.ModuleHeader() =
        query "ModuleHeader:entry" (fun () -> this.Parse()) (fun _ -> Parser.packageFingerprint snapshot.Sources)

    // Cache source rejection as an inner Result so diagnostics remain a successful query
    // product. Host/treaty failure remains the outer failure; executable Main policy runs
    // later in Typecheck rather than narrowing the language-generic module binder.
    member this.TypecheckModule() =
        query
            "BindModule:entry"
            (fun () ->
                this.ModuleHeader()
                |> Result.bind (fun tree ->
                    let checkWork () =
                        queries.CheckWork(cancellation, "inference-work", queries.Limits.MaxInferenceWork)

                    // A package bound without authority it requested reports that gap instead.
                    let explained authorities bound =
                        match bound with
                        | Error diagnostics ->
                            Ok(Error(FfiBindgen.explainWithCaptured authorities snapshot diagnostics))
                        | Ok module' ->
                            TreatyVerifier.authenticateModule snapshot module'
                            |> Result.map (fst >> Ok)
                            |> Result.mapError (
                                String.concat "; "
                                >> fun message -> InfrastructureFailure("FFI treaty verification failed: " + message)
                            )

                    match preparedImports.Force() with
                    | Ok(authorities, consumer) ->
                        let rawFfi, trusted, canonicalStd = FfiBindgen.authoritiesFor authorities snapshot

                        queries.Measure(
                            "source-binding",
                            fun () ->
                                ConsumerBinding.bind
                                    checkWork
                                    consumer.Prepared
                                    snapshot.Manifest.Name
                                    rawFfi
                                    trusted
                                    canonicalStd
                                    tree
                        )
                        |> explained authorities
                    // Import resolution problems (SEM211, SEM212, ...) are this package's source
                    // diagnostics, reported exactly as a build reports them: no binding ran, so
                    // no missing authority explains them.
                    | Error(UserDiagnostics diagnostics) -> Ok(Error diagnostics)
                    | Error failure -> Error failure))
            (function
             | Ok program -> ContentHash.ofString ("ok|" + ContentHash.value (StructuralFingerprint.ofValue program))
             | Error diagnostics ->
                 diagnostics
                 |> Diagnostics.order
                 |> List.map Diagnostics.render
                 |> String.concat "\n"
                 |> fun text -> ContentHash.ofString $"error|{text}")

    member this.Typecheck() =
        query
            "TypecheckBody:Main"
            (fun () ->
                this.TypecheckModule()
                |> Result.map (Result.bind (EntryPoint.validateExecutable builtins)))
            (function
             | Ok program -> ContentHash.ofString ("ok|" + ContentHash.value (StructuralFingerprint.ofValue program))
             | Error diagnostics ->
                 diagnostics
                 |> Diagnostics.order
                 |> List.map Diagnostics.render
                 |> String.concat "\n"
                 |> fun text -> ContentHash.ofString $"error|{text}")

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
                        | Error(UserDiagnostics diagnostics) -> Ok(Diagnostics.order diagnostics)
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
                |> Result.bind (fun localized -> Error(UserDiagnostics localized)))

    member this.BindModule() =
        this.TypecheckModule()
        |> Result.bind (function
            | Ok module' -> Ok module'
            | Error diagnostics ->
                diagnostics
                |> List.map (Diagnostics.localize snapshot.Sources)
                |> Diagnostics.order
                |> UserDiagnostics
                |> Error)

    member this.HirBody() =
        query "HirBody:Main" (fun () -> this.Bind() |> Result.bind lowerHir) Hir.fingerprint

    member this.Hir() =
        query
            "VerifyHir:Main"
            (fun () ->
                this.HirBody()
                |> Result.bind (fun program ->
                    verification
                    |> Result.bind (fun verification ->
                        program
                        |> HirVerification.verify (VerificationShadow.hirContractCheck verification.Policy) builtins
                        |> VerificationShadow.reportHir verification
                        |> Result.mapError CompilerInvariantFailure
                        |> Result.bind (Result.mapError InfrastructureFailure))))
            (Hir.value >> Hir.fingerprint)

    member _.MirGeneric() =
        compilation.Value |> Result.bind _.Generic()

    member _.InstantiatedMir() =
        compilation.Value |> Result.bind _.Instantiated()

    member _.SpecializedMir() =
        compilation.Value |> Result.bind _.Specialized()

    member _.PrimitiveMir() =
        compilation.Value |> Result.bind _.Primitive()

    member _.Mir() =
        compilation.Value |> Result.bind _.Mir()

    member this.VerifiedCodegenUnit() =
        query
            "CodegenUnit:Main"
            (fun () ->
                this.Mir()
                |> Result.bind (
                    Abi.planVerifiedForLoaderProfile
                        snapshot.Profile
                        snapshot.Target
                        (ToolchainObservation.create snapshot.ToolchainIdentity)
                    >> Result.mapError CompilerFailure.ofCodegen
                ))
            (fun verified ->
                let unit = Abi.value verified

                ContentHash.ofString (
                    ContentHash.value (Pipeline.verifiedFingerprint unit.Mir)
                    + CodegenPolicy.identity unit.Policy
                ))

    /// Whether LLVM verifies this session's modules after every pass: its policy is Paranoid.
    member _.VerifiesEachLlvmPass() =
        verification
        |> Result.map (fun verification -> VerificationPolicy.verifiesEachLlvmPass verification.Policy)

    member this.CodegenUnit() =
        this.VerifiedCodegenUnit() |> Result.map Abi.value

    member this.ObjectFile() =
        query
            "ObjectFile:Main"
            (fun () ->
                this.VerifiedCodegenUnit()
                |> Result.bind (fun unit ->
                    this.VerifiesEachLlvmPass()
                    |> Result.bind (fun each ->
                        Backend.emitVerifiedObject each unit |> Result.mapError InfrastructureFailure)))
            (fun artifact -> ContentHash.ofBytes artifact.ObjectBytes)

    member this.PublicProjection() =
        query
            "PackageInterface:entry"
            (fun () ->
                this.BindModule()
                |> Result.bind (fun bound ->
                    preparedImports.Force()
                    |> Result.bind (fun (_, consumer) ->
                        verification
                        |> Result.bind (fun verification ->
                            lowerHir { Module = bound; Main = None }
                            |> Result.bind (
                                HirVerification.verifyLibrary
                                    (VerificationShadow.hirContractCheck verification.Policy)
                                    builtins
                                >> VerificationShadow.reportHir verification
                                >> Result.mapError CompilerInvariantFailure
                                >> Result.bind (Result.mapError InfrastructureFailure)
                            )
                            |> Result.map (fun hir -> verification, hir))
                        |> Result.bind (fun (verification, hir) ->
                            let generic = Pipeline.lowerWithWork checkMirWork builtins hir

                            Pipeline.checkedContracts verification.Policy generic
                            |> Result.mapError (mirFailure generic)
                            |> Result.bind (fun contracts ->
                                StableKey.create snapshot.Manifest.Name
                                |> Result.mapError InfrastructureFailure
                                |> Result.bind (fun package ->
                                    Projection.projectModuleWithClosure
                                        consumer.Compilation.Contracts
                                        consumer.Compilation.Generics
                                        consumer.Compilation.Relations
                                        (consumer.Compilation.TypeApplications
                                         @ consumer.ProjectionTypeApplications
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
                                    |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}")))))))
            Projection.inputPublicContract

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
                                this.MirGeneric()
                                |> Result.map (fun body ->
                                    let conflicts =
                                        Pipeline.borrowConflictsWithWork checkMirWork body
                                        |> List.groupBy (fun value ->
                                            value.Borrow.FunctionId, value.Borrow.Item, value.Borrow.ConflictAt)
                                        |> List.map (fun (_, sourced) ->
                                            let origins = sourced.Head.BorrowOrigins
                                            let conflicts = sourced |> List.map _.Borrow

                                            let witnesses: SemanticWitnessV1 list =
                                                [ "activation", origins.ConflictOrigin
                                                  "borrow-issued", origins.IssuedOrigin
                                                  "later-use", origins.WitnessUseOrigin
                                                  "source-place", origins.SourceOrigin
                                                  "borrowed-item", origins.ItemOrigin ]
                                                @ (origins.BackingOrigins
                                                   |> List.map (fun range -> "backing-place", range))
                                                |> List.choose (fun (role, origin) ->
                                                    origin
                                                    |> Option.map (fun range ->
                                                        { Role = role
                                                          Range =
                                                            { Start = range.Start
                                                              Length = range.Length } }))

                                            let identity =
                                                report.SnapshotIdentity
                                                + ":borrow:"
                                                + (witnesses
                                                   |> List.map (fun witness ->
                                                       $"{witness.Role}:{witness.Range.Start}:{witness.Range.Length}")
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
                                                        if origins.WitnessUseOrigin.IsSome then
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

                                    { report with
                                        Explanations = report.Explanations @ conflicts
                                        Diagnostics =
                                            borrowDiagnostics checkMirWork body
                                            |> List.map SemanticServices.semanticDiagnostic }))))
            (SemanticExplanations.renderJson >> ContentHash.ofString)
