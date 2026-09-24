// What this file is:
// SemanticDocument and CompilerSession own editor snapshots and snapshot-scoped compiler queries.
// What it does:
// Version-checks document updates and coordinates binding, verified IR, emission and explanations.
// Why and how:
// Document mutation is locked; each session holds one immutable workspace snapshot and semantic
// context while QueryExecutor owns caching, dependency tracking, cancellation and query limits.
namespace Buk.Compiler

open System.Text.RegularExpressions
open System.Threading
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

/// A single open document. Saving its contents is the adapter's responsibility.
type SemanticDocument internal (initial: WorkspaceSnapshot, limits: QueryLimits) =
    let gate = obj ()
    let identity = ContentHash.value initial.Identity
    let fileId = Text.fileId initial.EntrySource
    let mutable snapshot = initial
    let mutable version = System.Guid.NewGuid().ToString("N")

    let read () : SemanticDocumentSnapshotV1 =
        { Version = version
          SnapshotIdentity = ContentHash.value snapshot.Identity
          FileIdentity = snapshot.EntryPath
          SourceFingerprint = ContentHash.value (Text.hash snapshot.EntrySource)
          Source = Text.bytes snapshot.EntrySource }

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
                            snapshot <-
                                { snapshot with
                                    EntrySource = admitted
                                    Identity =
                                        ContentHash.ofString (
                                            identity + ":document:" + ContentHash.value (Text.hash admitted)
                                        ) }

                            version <- System.Guid.NewGuid().ToString("N")
                            Ok(read ())))

// A session never follows document edits. The host captures a versioned snapshot and
// constructs a session for that value; stage queries below share its context and executor.
type internal CompilerSession(snapshot: WorkspaceSnapshot, queries: QueryExecutor, ?cancellation: CancellationToken) =
    let cancellation = defaultArg cancellation CancellationToken.None
    let semantics = SemanticContext.create ()
    let builtins = SemanticContext.builtins semantics

    let checkMirWork () =
        queries.CheckWork(cancellation, "mir-work", queries.Limits.MaxMirWork)

    let conflictName =
        function
        | ResetInvalidationLoan
        | ResetRetentionLoan -> "reset"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> "rewind"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> "release"
        | _ -> "Next/Change"

    // MIR supplies the conflict and origin evidence. Source token-like names only improve
    // display; unavailable ranges retain ID fallbacks and never change borrow admission.
    // Group one activation and choose its most specific loan before ordering diagnostics.
    let borrowDiagnostics checkWork body =
        let source = Text.content snapshot.EntrySource
        let keywords = Set.ofList [ "change"; "in"; "let"; "take"; "using"; "var" ]

        let names (range: TextRange) =
            if range.Start < 0 || range.Start + range.Length > source.Length then
                []
            else
                Regex.Matches(source.Substring(range.Start, range.Length), "[A-Za-z_][A-Za-z0-9_]*")
                |> Seq.cast<Match>
                |> Seq.map _.Value
                |> Seq.filter (keywords.Contains >> not)
                |> Seq.toList

        // Name-first slots put the binding first (`change value: T`); taking the last
        // token would display the type. Locals already start with their binding name.
        let placeName fallback (origin: TextRange option) =
            origin
            |> Option.bind (fun range ->
                match names range with
                | [] -> None
                | values -> Some(List.head values))
            |> Option.defaultValue fallback

        let loanName =
            function
            | SharedLoan -> "shared loan"
            | ExclusiveLoan -> "exclusive lending loan"
            | BackingLoan -> "authenticated backing"
            | InvalidationLoan
            | NextChangeRetentionLoan -> "next conflicting Change invalidator"
            | ResetInvalidationLoan
            | ResetRetentionLoan -> "reset invalidator"
            | RewindInvalidationLoan
            | RewindRetentionLoan -> "rewind invalidator"
            | ReleaseInvalidationLoan
            | ReleaseRetentionLoan -> "release invalidator"
            | GenerationBoundLoan -> "generation bound"

        let rank conflict =
            match conflict.LoanKind with
            | ExclusiveLoan -> 0
            | InvalidationLoan
            | ResetInvalidationLoan
            | RewindInvalidationLoan
            | ReleaseInvalidationLoan -> 1
            | SharedLoan -> 2
            | BackingLoan -> 3
            | _ -> 4

        let conflicts = Pipeline.borrowConflictsWithWork checkWork body

        conflicts
        |> List.groupBy (fun conflict -> conflict.FunctionId, conflict.Item, conflict.ConflictAt)
        |> List.map (fun (_, grouped) ->
            let conflict = grouped |> List.minBy rank
            let origins = Pipeline.borrowConflictOrigins body conflict

            let sourceName =
                placeName $"local#{LocalId.value conflict.Source.Root}" origins.SourceOrigin

            let itemName =
                placeName $"local#{LocalId.value conflict.Item.Root}" origins.ItemOrigin

            let backingNames =
                List.zip conflict.Backings origins.BackingOrigins
                |> List.map (fun ((backing, _), origin) -> placeName $"local#{LocalId.value backing.Root}" origin)

            let conflictOrigin = origins.ConflictOrigin |> Option.orElse origins.FunctionOrigin

            let related =
                [ origins.SourceOrigin; origins.IssuedOrigin; origins.WitnessUseOrigin ]
                @ origins.BackingOrigins
                |> List.choose id
                |> List.distinct

            { Id = "SEM202"
              Category = Semantic
              Stage = "borrow"
              FileId = Some(Text.fileId snapshot.EntrySource)
              Range = conflictOrigin
              Message =
                $"conflicting {conflictName conflict.LoanKind} on source place '{sourceName}' while yielded item '{itemName}' remains live"
              Related = related
              Notes =
                [ $"yielded item: {itemName}"; $"authenticated relation source: {sourceName}" ]
                @ (if backingNames.IsEmpty then
                       [ "storage backing: none" ]
                   else
                       backingNames |> List.map (fun backing -> $"storage backing: {backing}"))
                @ [ $"relation witness: {loanName conflict.LoanKind}"
                    "loan issue: related source span"
                    (if origins.WitnessUseOrigin.IsSome then
                         "witness use: related source span reachable on the conflicting CFG path"
                     else
                         "witness use: none")
                    "conflicting activation: primary source span" ] })
        |> Diagnostics.order

    let query key compute fingerprint =
        queries.Evaluate(QueryKey.create key, cancellation, compute, fingerprint)
        |> CompilerFailure.ofQueryResult

    member _.Snapshot = snapshot
    member _.Queries = queries
    member _.Cancellation = cancellation

    member _.BorrowDiagnostics(body) =
        query
            ("BorrowDiagnostics:" + ContentHash.value (Pipeline.fingerprint body))
            (fun () -> Ok(borrowDiagnostics checkMirWork body))
            (List.map Diagnostics.render >> String.concat "\n" >> ContentHash.ofString)

    member _.Workspace() =
        query "Manifest:package" (fun () -> Ok snapshot) _.Identity

    member this.Parse() =
        query
            "ParseFile:entry"
            (fun () ->
                query "SourceText:entry" (fun () -> this.Workspace() |> Result.map _.EntrySource) Text.hash
                |> Result.bind (fun source ->
                    queries.CheckCapacity(
                        "syntax-characters",
                        queries.Limits.MaxSyntaxCharacters,
                        int64 (Text.content source).Length
                    )
                    |> CompilerFailure.ofQueryResult
                    |> Result.map (fun () -> Parser.parseWithCancellation cancellation source)))
            (Parser.dump >> ContentHash.ofString)

    member this.ModuleHeader() =
        query "ModuleHeader:entry" (fun () -> this.Parse()) (Parser.dump >> ContentHash.ofString)

    // Cache source rejection as an inner Result so diagnostics remain a successful query
    // product. Host/treaty failure remains the outer failure; executable Main policy runs
    // later in Typecheck rather than narrowing the language-generic module binder.
    member this.TypecheckModule() =
        query
            "BindModule:entry"
            (fun () ->
                this.ModuleHeader()
                |> Result.bind (fun tree ->
                    match
                        Binding.bindPackageModuleWithWork
                            (fun () ->
                                queries.CheckWork(cancellation, "inference-work", queries.Limits.MaxInferenceWork))
                            snapshot.Manifest.Name
                            (FfiBindgen.authenticate snapshot)
                            (FfiBindgen.authenticateTrusted snapshot)
                            (FfiBindgen.authenticateCanonicalStd snapshot)
                            semantics
                            tree
                    with
                    // A package bound without authority it requested reports that gap instead.
                    | Error diagnostics -> Ok(Error(FfiBindgen.explainMissingAuthority snapshot snapshot diagnostics))
                    | Ok module' ->
                        TreatyVerifier.authenticateModule snapshot module'
                        |> Result.map (fst >> Ok)
                        |> Result.mapError (
                            String.concat "; "
                            >> fun message -> InfrastructureFailure("FFI treaty verification failed: " + message)
                        )))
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
                |> Result.map (function
                    | Ok _ -> []
                    | Error diagnostics -> Diagnostics.order diagnostics))
            (Diagnostics.order
             >> List.map Diagnostics.render
             >> String.concat "\n"
             >> ContentHash.ofString)

    member this.Bind() =
        this.Typecheck()
        |> Result.bind (function
            | Ok program -> Ok program
            | Error diagnostics ->
                this.Diagnostics()
                |> Result.bind (fun _ -> Error(UserDiagnostics(Diagnostics.order diagnostics))))

    member this.BindModule() =
        this.TypecheckModule()
        |> Result.bind (function
            | Ok module' -> Ok module'
            | Error diagnostics -> Error(UserDiagnostics(Diagnostics.order diagnostics)))

    member this.HirBody() =
        query "HirBody:Main" (fun () -> this.Bind() |> Result.map Hir.lower) Hir.fingerprint

    member this.Hir() =
        query
            "VerifyHir:Main"
            (fun () ->
                this.HirBody()
                |> Result.bind (Hir.verify builtins >> Result.mapError InfrastructureFailure))
            (Hir.dump >> ContentHash.ofString)

    member this.MirGeneric() =
        query "MirGeneric:Main" (fun () -> this.Hir() |> Result.map (Pipeline.lower builtins)) Pipeline.fingerprint

    // Only MIR061 has a source-level borrow explanation fallback. If no concrete
    // conflict is reconstructed, retain the original infrastructure failure.
    member this.InstantiatedMir() =
        query
            "InstantiateMir:Main"
            (fun () ->
                this.MirGeneric()
                |> Result.bind (fun body ->
                    match Pipeline.instantiateWithWork checkMirWork body with
                    | Ok instantiated -> Ok instantiated
                    | Error problem when problem = "MIR061 conflicting imported boundary relation" ->
                        match borrowDiagnostics checkMirWork body with
                        | [] -> Error(InfrastructureFailure problem)
                        | diagnostics -> Error(UserDiagnostics diagnostics)
                    | Error problem -> Error(InfrastructureFailure problem)))
            Pipeline.fingerprint

    member this.SpecializedMir() =
        query
            "SpecializeMir:Main"
            (fun () ->
                this.InstantiatedMir()
                |> Result.bind (
                    Pipeline.specializeWithWork checkMirWork
                    >> Result.mapError InfrastructureFailure
                ))
            Pipeline.fingerprint

    member this.PrimitiveMir() =
        query
            "PrimitiveMir:Main"
            (fun () ->
                this.SpecializedMir()
                |> Result.bind (Pipeline.primitiveWithWork checkMirWork >> Result.mapError InfrastructureFailure))
            Pipeline.fingerprint

    member this.Mir() =
        query
            "CodegenReadyMir:Main"
            (fun () ->
                this.PrimitiveMir()
                |> Result.bind (
                    Pipeline.codegenReadyWithWork checkMirWork
                    >> Result.mapError InfrastructureFailure
                ))
            Pipeline.verifiedFingerprint

    member this.CodegenUnit() =
        query
            "CodegenUnit:Main"
            (fun () ->
                this.Mir()
                |> Result.bind (
                    Abi.planForLoaderProfile
                        snapshot.Profile
                        snapshot.Target
                        (ToolchainObservation.create snapshot.ToolchainIdentity)
                    >> Result.mapError InfrastructureFailure
                ))
            (fun unit ->
                ContentHash.ofString (
                    ContentHash.value (Pipeline.verifiedFingerprint unit.Mir)
                    + CodegenPolicy.identity unit.Policy
                ))

    member this.ObjectFile() =
        query
            "ObjectFile:Main"
            (fun () ->
                this.CodegenUnit()
                |> Result.bind (Backend.emitObject >> Result.mapError InfrastructureFailure))
            (fun artifact -> ContentHash.ofBytes artifact.ObjectBytes)

    member this.PublicProjection() =
        query
            "PackageInterface:entry"
            (fun () ->
                this.BindModule()
                |> Result.bind (fun bound ->
                    Hir.lower { Module = bound; Main = None }
                    |> Hir.verifyLibrary builtins
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun hir ->
                        StableKey.create snapshot.Manifest.Name
                        |> Result.mapError InfrastructureFailure
                        |> Result.bind (fun package ->
                            Projection.projectModule
                                package
                                ProjectionCohort.current
                                builtins
                                bound
                                hir
                                []
                                None
                                None
                            |> Result.mapError (fun problem -> InfrastructureFailure $"{problem}")))))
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
                                snapshot.EntryPath
                                "The public contract format does not yet represent erased-interface runtime dispatch. Explanation and repair are unavailable for this module; this report does not establish source validity."
                        )
                    else
                        this.PublicProjection()
                        |> Result.bind (fun projection ->
                            let report =
                                SemanticExplanations.contracts
                                    subject
                                    (ContentHash.value snapshot.Identity)
                                    (Some snapshot.EntryPath)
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
                                |> Result.bind (
                                    Pipeline.suspensionConflictsWithWork checkMirWork
                                    >> Result.mapError InfrastructureFailure
                                )
                                |> Result.map (fun suspensionConflicts ->
                                    let conflicts =
                                        suspensionConflicts
                                        |> List.map (fun (conflict, local, suspension) ->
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
                                            value.FunctionId, value.Item, value.ConflictAt)
                                        |> List.map (fun (_, conflicts) ->
                                            let origins = Pipeline.borrowConflictOrigins body conflicts.Head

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
                                                   |> List.map (fun value -> conflictName value.LoanKind)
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
