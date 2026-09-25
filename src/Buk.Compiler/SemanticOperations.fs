// What this file is:
// SemanticOperations.
// What it does:
// Public semantic requests, reports and document repairs
// Why and how:
// Reuses CompilerSession and canonical candidate checking; document version/CAS remains owned by the session.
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


module internal SemanticOperations =
    open CompilationHost
    open SourceFreeDependencies
    open SourceFreeCompilationHost
    open PackageCompilation
    open NumericPolicyService
    open NativeBuild
    open CanonicalFixes

    let grantResolvedAuthorityForTarget target manifestPath packages =
        Target.resolve target
        |> Result.mapError (fun problem -> projectFailure [ problem ])
        |> Result.bind (fun target ->
            match findLinker () with
            | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
            | Some linker ->
                Loader.load manifestPath target "release" (toolchainIdentity linker)
                |> Result.mapError projectFailure
                |> Result.bind (
                    FfiBindgen.grantResolvedAuthority (Set.ofList packages)
                    >> Result.mapError InfrastructureFailure
                ))

    let grantResolvedAuthority manifestPath packages =
        Target.admittedHost ()
        |> Result.mapError (fun problem -> InfrastructureFailure problem.Message)
        |> Result.bind (fun target -> grantResolvedAuthorityForTarget target.Triple manifestPath packages)

    let entryTypecheckRequest manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.map (withDependencyImports LibraryCompilationMemo.shared)
            |> Result.bind (fun (session, _) -> session.Diagnostics())

    let entryTypecheckLatest
        (requests: QueryRequests<Result<Diagnostic list, CompilerFailure>>)
        manifestPath
        cancellation
        =
        requests.Run(cancellation, fun token -> entryTypecheckRequest manifestPath token requests.Limits)
        |> CompilerFailure.ofQueryResult
        |> Result.bind id

    let codegenUnitRequest manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.bind (fun (session, _) -> session.CodegenUnit())

    open SemanticServices

    let semanticExplanationInSession subject (session: CompilerSession) =
        if not (SemanticExplanations.subjects.Contains subject) then
            Error(InfrastructureFailure $"SVC006 unknown explanation subject '{subject}'")
        else if not session.Snapshot.Dependencies.IsEmpty then
            Error(
                InfrastructureFailure
                    "SVC007 source dependency explanation is not yet connected; use the authenticated source-free contract service"
            )
        else if PackageSources.isComposite session.Snapshot.Sources then
            Error(InfrastructureFailure "SVC017 semantic explanation currently requires a single-module package")
        else
            match session.Explain subject with
            | Error(UserDiagnostics diagnostics) ->
                Ok(
                    SemanticExplanations.rejected
                        subject
                        (ContentHash.value session.Snapshot.Identity)
                        (PackageSources.primary session.Snapshot.Sources).Path
                        diagnostics
                )
            | result -> result

    let explainSourceFreeRequest subject (dependency: SourceFreeDependency) (queries: QueryExecutor) cancellation =
        let publicHash = Projection.publicContract dependency.Bundle
        let identity = ContentHash.value publicHash

        let query name compute fingerprint =
            queries.Evaluate(
                QueryKey.create $"{name}:{dependency.Cohort}:{identity}",
                cancellation,
                compute,
                fingerprint
            )
            |> CompilerFailure.ofQueryResult

        query
            $"SemanticExplanation:{subject}"
            (fun () ->
                if not (SemanticExplanations.subjects.Contains subject) then
                    Error(InfrastructureFailure $"SVC006 unknown explanation subject '{subject}'")
                else
                    query
                        "PublicContract"
                        (fun () ->
                            Ok(
                                Projection.declarations dependency.Bundle,
                                Projection.conformances dependency.Bundle,
                                Projection.fixedArrays dependency.Bundle
                            ))
                        (fun _ -> publicHash)
                    |> Result.bind (fun (declarations, conformances, arrays) ->
                        let hashes =
                            (declarations |> List.collect _.Relations)
                            @ (conformances
                               |> List.collect _.AssociatedItems
                               |> List.choose (function
                                   | _, AssociatedRelationContract hash -> Some hash
                                   | _ -> None))
                            |> List.distinct

                        let loaded =
                            hashes
                            |> List.fold
                                (fun result hash ->
                                    result
                                    |> Result.bind (fun relations ->
                                        query
                                            $"RelationSummary:{ContentHash.value hash}"
                                            (fun () ->
                                                Projection.relationSectionBytes hash dependency.Bundle
                                                |> Result.mapError (fun problem ->
                                                    InfrastructureFailure $"{problem}")
                                                |> Result.bind (fun bytes ->
                                                    queries.ChargeWork(
                                                        "imported-bytes",
                                                        queries.Limits.MaxImportedBytes,
                                                        int64 bytes
                                                    )
                                                    |> CompilerFailure.ofQueryResult)
                                                |> Result.bind (fun () ->
                                                    cancellation.ThrowIfCancellationRequested()

                                                    Projection.loadRelation hash dependency.Bundle
                                                    |> Result.mapError (fun problem ->
                                                        InfrastructureFailure $"{problem}")))
                                            _.Hash
                                        |> Result.map (fun relation -> relation :: relations)))
                                (Ok [])

                        loaded
                        |> Result.map (fun relations ->
                            SemanticExplanations.contracts
                                subject
                                identity
                                None
                                identity
                                declarations
                                (List.rev relations)
                                arrays
                                conformances)))
            (SemanticExplanations.renderJson >> ContentHash.ofString)

    let explainSourceFree subject dependency =
        explainSourceFreeRequest subject dependency (QueryExecutor()) System.Threading.CancellationToken.None

    let renderSemanticExplanation json report =
        if json then
            SemanticExplanations.renderJson report
        else
            SemanticExplanations.renderHuman report

    let semanticApiDifference beforeManifest afterManifest =
        createSession beforeManifest
        |> Result.bind (fun (before, _) ->
            createSession afterManifest
            |> Result.bind (fun (after, _) ->
                if
                    not before.Snapshot.Dependencies.IsEmpty
                    || not after.Snapshot.Dependencies.IsEmpty
                then
                    Error(InfrastructureFailure "SVC007 source dependency API comparison is not yet connected")
                else
                    before.PublicProjection()
                    |> Result.bind (fun left ->
                        after.PublicProjection()
                        |> Result.bind (fun right ->
                            if left.Package <> right.Package then
                                Error(
                                    InfrastructureFailure "SVC013 API comparison requires the same package identity"
                                )
                            else
                                after.Explain "api"
                                |> Result.bind (fun current ->
                                    before.Explain "api"
                                    |> Result.map (fun previous ->
                                        let explanations =
                                            current.Explanations @ previous.Explanations
                                            |> List.distinctBy _.SubjectIdentity
                                            |> List.map (fun value -> value.SubjectIdentity, value)
                                            |> Map.ofList

                                        let changes =
                                            Projection.semanticPackageDiff
                                                left.Declarations
                                                left.FixedArrays
                                                left.Conformances
                                                right.Declarations
                                                right.FixedArrays
                                                right.Conformances

                                        { current with
                                            Explanations =
                                                changes
                                                |> List.map (fun change ->
                                                    let key, consequence =
                                                        match change with
                                                        | Added key ->
                                                            key, "Public declaration or contract added."
                                                        | Removed key ->
                                                            key, "Public declaration or contract removed."
                                                        | Changed(key, categories) ->
                                                            key,
                                                            "Public contract changed: "
                                                            + String.concat ", " categories

                                                    let identity = StableKey.value key

                                                    let explanation =
                                                        Map.tryFind identity explanations
                                                        |> Option.defaultValue
                                                            { SubjectIdentity = identity
                                                              Name = identity
                                                              Truth = []
                                                              Cause = "canonical package contract comparison"
                                                              Witnesses = []
                                                              Consequence = consequence
                                                              UnsupportedReason =
                                                                Some
                                                                    "This view does not expand conformance or structural array contracts." }

                                                    { explanation with
                                                        Consequence = consequence
                                                        Truth =
                                                            (match change with
                                                             | Removed _ -> []
                                                             | _ -> explanation.Truth)
                                                            @ (previous.Explanations
                                                               |> List.tryFind (fun value ->
                                                                   value.SubjectIdentity = identity)
                                                               |> Option.map (fun value ->
                                                                   value.Truth
                                                                   |> List.map (fun fact ->
                                                                       { fact with
                                                                           Kind = "previous." + fact.Kind }))
                                                               |> Option.defaultValue []) }) }))))))

    let semanticFacts operation (bound: BoundModule) borrowFacts =
        let builtins = SemanticContext.builtins bound.Context

        let builtinNames =
            BuiltinTypeIdentity.all
            |> List.map (fun (identity, name) -> BuiltinTypes.id builtins identity, name)
            |> Map.ofList

        let typeNames =
            bound.Types
            |> List.map (fun definition -> definition.TypeId, definition.Name)
            |> Map.ofList

        let typeName typeId =
            Map.tryFind typeId typeNames
            |> Option.orElseWith (fun () -> Map.tryFind typeId builtinNames)
            |> Option.defaultValue "application"

        let modeName =
            function
            | Look -> "Look"
            | Change -> "Change"
            | Take -> "Take"

        let roleName =
            function
            | Ordinary -> "Ordinary"
            | UsingCapability -> "UsingCapability"
            | StorageDestination -> "StorageDestination"

        let checkFacts () =
            [ { Kind = "check"
                Subject = bound.Name
                Properties =
                  [ "functions", string bound.Functions.Length
                    "types", string bound.Types.Length
                    "interfaces", string bound.Interfaces.Length
                    "conformances", string bound.Conformances.Length ] } ]

        let allocationFacts () =
            bound.Functions
            |> List.map (fun function' ->
                let destinations =
                    function'.Parameters
                    |> List.filter (_.Role >> (=) StorageDestination)
                    |> List.map _.Name

                { Kind = "allocation"
                  Subject = function'.Name
                  Properties =
                    [ "ceiling", if function'.NoAlloc then "noalloc" else "may-allocate"
                      "storage-destination",
                      if destinations.IsEmpty then
                          "none"
                      else
                          String.concat "," destinations ] })

        let iteratorFacts () =
            let iteratorIds =
                bound.Interfaces
                |> List.filter (_.Name >> (=) "Iterator")
                |> List.map _.InterfaceId
                |> Set.ofList

            bound.Conformances
            |> List.filter (_.InterfaceId >> iteratorIds.Contains)
            |> List.map (fun conformance ->
                { Kind = "iterator"
                  Subject = typeName conformance.TargetTypeId
                  Properties =
                    (conformance.AssociatedTypes
                     |> List.map (fun (name, value) -> name, typeName value))
                    @ (conformance.AssociatedRelations
                       |> List.map (fun (name, value) -> name, $"{value}"))
                    @ [ "selected-members", string conformance.MethodBindings.Length ] })

        let ownershipFacts () =
            let functions =
                bound.Functions
                |> List.map (fun function' ->
                    { Kind = "ownership"
                      Subject = function'.Name
                      Properties =
                        function'.Parameters
                        |> List.map (fun parameter ->
                            parameter.Name,
                            $"{modeName parameter.Mode};{roleName parameter.Role};{typeName parameter.Type}") })

            let owners =
                bound.Types
                |> List.choose (fun type' ->
                    let storageReclaim =
                        match type'.Kind with
                        | BoxType _
                        | ListType _
                        | SmallListType _
                        | OwnedArrayType _ -> true
                        | _ -> false

                    if type'.MoveOnlyRoot || type'.MustDropRoot || storageReclaim then
                        Some
                            { Kind = "ownership-type"
                              Subject = type'.Name
                              Properties =
                                [ "move-only", string type'.MoveOnlyRoot
                                  "must-drop", string type'.MustDropRoot
                                  "storage-reclaim", string storageReclaim ] }
                    else
                        None)

            functions @ owners

        let failureFacts () =
            let functionNames =
                bound.Functions
                |> List.map (fun value -> value.FunctionId, value.Name)
                |> Map.ofList

            let disposition =
                function
                | Returned -> "Returned"
                | Transferred typeId -> $"Transferred({typeName typeId})"
                | EnvironmentDischarged typeId -> $"EnvironmentDischarged({typeName typeId})"
                | Discharged functionId ->
                    "Discharged("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "cleanup")
                    + ")"
                | Committed functionId ->
                    "Committed("
                    + (Map.tryFind functionId functionNames |> Option.defaultValue "commit")
                    + ")"
                | Invoked typeId -> $"Invoked({typeName typeId})"

            bound.Functions
            |> List.filter (fun function' ->
                function'.FailureType.IsSome || not function'.TakeFailureDispositions.IsEmpty)
            |> List.map (fun function' ->
                { Kind = "failure"
                  Subject = function'.Name
                  Properties =
                    [ "failure", function'.FailureType |> Option.map typeName |> Option.defaultValue "none"
                      "fallible-take-dispositions",
                      function'.TakeFailureDispositions
                      |> List.map (fun (index, values) ->
                          $"parameter[{index}]=" + (values |> List.map disposition |> String.concat "|"))
                      |> String.concat ";" ] })

        match operation with
        | "check" -> checkFacts ()
        | "allocation" -> allocationFacts ()
        | "borrow" ->
            let names =
                bound.Functions
                |> List.map (fun function' ->
                    $"function {FunctionId.value function'.FunctionId}", $"function {function'.Name}")
                |> fun functions ->
                    functions
                    @ (bound.Interfaces
                       |> List.collect _.Methods
                       |> List.map (fun method' ->
                           $"interface method {FunctionId.value method'.FunctionId}",
                           $"interface method {method'.Name}"))

            borrowFacts
            |> List.map (fun fact ->
                { Kind = "borrow"
                  Subject = bound.Name
                  Properties =
                    [ "normalized-relation",
                      names |> List.fold (fun value (dense, name) -> value.Replace(dense, name)) fact ] })
        | "iterator" -> iteratorFacts ()
        | "ownership" -> ownershipFacts ()
        | "failure" -> failureFacts ()
        | "concurrency" ->
            let analysis = Concurrency.analyze bound

            let names =
                bound.Functions
                |> List.map (fun function' -> function'.FunctionId, function'.Name)
                |> Map.ofList

            let classification =
                function
                | DefiniteRecursion -> "definite-recursion"
                | ProvenCycle -> "proven-cycle"
                | PotentialDynamicIdentityCycle -> "potential-dynamic-identity-cycle"
                | UnknownLockOrder -> "unknown"

            { Kind = "lock-order-summary"
              Subject = bound.Name
              Properties =
                [ "edge-count", string analysis.EdgeCount
                  "primitive-count",
                  string (
                      (bound.Functions
                       |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.ImportedFunctions
                         |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.ImportedFunctionTemplates
                         |> List.filter (fun function' -> function'.ConcurrencyPrimitive.IsSome))
                          .Length
                      + (bound.FunctionTemplates
                         |> List.filter (fun template -> template.Function.ConcurrencyPrimitive.IsSome))
                          .Length
                  ) ] }
            :: (analysis.Findings
                |> List.map (fun finding ->
                    { Kind = "lock-order"
                      Subject =
                        Map.tryFind finding.FunctionId names
                        |> Option.defaultValue $"function#{FunctionId.value finding.FunctionId}"
                      Properties =
                        [ "classification", classification finding.Classification
                          "before", finding.Before |> Option.defaultValue "unknown"
                          "after", finding.After |> Option.defaultValue "unknown" ] }))
        | "test" -> checkFacts ()
        | _ -> []

    open CanonicalFixes

    let semanticReportSingle operation manifestPath =
        let admitted =
            set
                [ "check"
                  "allocation"
                  "borrow"
                  "iterator"
                  "ownership"
                  "failure"
                  "concurrency"
                  "test" ]

        if not (admitted.Contains operation) then
            Error(InfrastructureFailure $"SVC001 unknown semantic report operation '{operation}'")
        else
            createSession manifestPath
            |> Result.map (withDependencyImports LibraryCompilationMemo.shared)
            |> Result.bind (fun (session, _) ->
                let sources = session.Snapshot.Sources

                // Fixes are produced in the package source space, then each names its member file,
                // local range and that file's fingerprint; the report fingerprint covers the package.
                let fingerprint =
                    if PackageSources.isComposite sources then
                        PackageSources.identity sources |> ContentHash.value
                    else
                        Text.hash (PackageSources.text sources) |> ContentHash.value

                let localized fixes =
                    fixes |> List.choose (localizeFix sources)

                session.Diagnostics()
                |> Result.bind (fun diagnostics ->
                    if not diagnostics.IsEmpty then
                        session.Parse()
                        |> Result.map (fun tree ->
                            { SchemaVersion = 1
                              Operation = operation
                              SourceFingerprint = fingerprint
                              Diagnostics = diagnostics |> List.map (semanticDiagnosticIn sources)
                              Facts = []
                              Fixes = allocatorMigrationFixes fingerprint tree |> localized
                              Tests =
                                if operation = "test" then
                                    [ { Name = "compile"
                                        Outcome = "failed"
                                        Details = diagnostics |> List.map _.Id } ]
                                else
                                    [] })
                    else
                        session.Bind()
                        |> Result.bind (fun program ->
                            session.Parse()
                            |> Result.bind (fun tree ->
                                let borrowFacts =
                                    if operation = "borrow" then
                                        session.MirGeneric() |> Result.map Pipeline.borrowRelationExplanations
                                    else
                                        Ok []

                                let iteratorFixes = authenticatedIteratorRelationFixes session fingerprint tree
                                let bodyRelationFixes = authenticatedBodyRelationFixes session fingerprint tree

                                match borrowFacts, iteratorFixes, bodyRelationFixes with
                                | Error problem, _, _
                                | _, Error problem, _
                                | _, _, Error problem -> Error problem
                                | Ok borrowFacts, Ok iteratorFixes, Ok bodyRelationFixes ->
                                    Ok(
                                        let sourceFixes =
                                            sourceCanonicalFixes
                                                fingerprint
                                                (Text.content (PackageSources.text session.Snapshot.Sources))
                                                tree
                                                program

                                        { SchemaVersion = 1
                                          Operation = operation
                                          SourceFingerprint = fingerprint
                                          Diagnostics = []
                                          Facts = semanticFacts operation program.Module borrowFacts
                                          Fixes =
                                            program.Module.CanonicalFixCandidates
                                            |> List.distinct
                                            |> List.map (semanticFix fingerprint)
                                            |> List.append sourceFixes
                                            |> List.append iteratorFixes
                                            |> List.append bodyRelationFixes
                                            |> localized
                                          Tests =
                                            if operation = "test" then
                                                [ { Name = "compile"
                                                    Outcome = "passed"
                                                    Details = [ "semantic and entry validation passed" ] } ]
                                            else
                                                [] }
                                    )))))

    let renderSemanticReport (report: SemanticReportV1) =
        System.Text.Json.JsonSerializer.Serialize(
            report,
            System.Text.Json.JsonSerializerOptions(
                WriteIndented = true,
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
            )
        )

    let applySemanticRepairInSession (session: CompilerSession) (request: SemanticRepairRequestV1) =
        let snapshot = session.Snapshot

        if
            request.SnapshotIdentity <> ContentHash.value snapshot.Identity
            || request.FileIdentity <> (PackageSources.primary snapshot.Sources).Path
            || request.SourceFingerprint
               <> ContentHash.value (Text.hash (PackageSources.text snapshot.Sources))
        then
            Error(InfrastructureFailure "SVC008 repair snapshot or file identity is stale")
        elif not snapshot.Dependencies.IsEmpty then
            Error(InfrastructureFailure "SVC009 repair recheck currently requires a single source package")
        elif PackageSources.isComposite snapshot.Sources then
            Error(InfrastructureFailure "SVC017 source repair currently requires a single-module package")
        else
            session.Bind()
            |> Result.bind (fun program ->
                // Fixes compare in member-file form, whether the request names the file or not.
                let located (fix: SemanticFixV1) =
                    if fix.File.IsSome then
                        Some fix
                    else
                        localizeFix snapshot.Sources fix

                let candidates =
                    program.Module.CanonicalFixCandidates
                    |> List.map (semanticFix request.SourceFingerprint)
                    |> List.choose located
                    |> Set.ofList

                if
                    request.Fixes.IsEmpty
                    || not (request.Fixes |> List.forall (located >> Option.exists candidates.Contains))
                then
                    Error(
                        InfrastructureFailure
                            "SVC014 repair must contain exact compiler-proven canonical candidates from this snapshot"
                    )
                else
                    session.PublicProjection())
            |> Result.bind (fun originalProjection ->
                let originalHash =
                    Projection.inputPublicContract originalProjection |> ContentHash.value

                if originalHash <> request.ExpectedPublicContractHash then
                    Error(InfrastructureFailure "SVC010 repair expected public contract does not match")
                else
                    Encoding.UTF8.GetBytes(Text.content (PackageSources.text snapshot.Sources))
                    |> fun source -> applySemanticFixes source request.Fixes
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun replacement ->
                        Text.admit (Text.fileId (PackageSources.text snapshot.Sources)) replacement
                        |> Result.mapError (fun problem -> InfrastructureFailure $"SVC002 {problem}")
                        |> Result.bind (fun source ->
                            PackageSources.replace
                                (PackageSources.primary snapshot.Sources).RelativePath
                                source
                                snapshot.Sources
                            |> Result.mapError (fun problem -> InfrastructureFailure $"SVC017 {problem}")
                            |> Result.map (fun sources -> source, sources))
                        |> Result.bind (fun (source, sources) ->
                            let candidateSnapshot =
                                { snapshot with
                                    Sources = sources
                                    Identity =
                                        ContentHash.ofString (
                                            ContentHash.value snapshot.Identity
                                            + ":repair:"
                                            + ContentHash.value (Text.hash source)
                                        ) }

                            let candidate =
                                CompilerSession(
                                    candidateSnapshot,
                                    QueryExecutor(session.Queries.Limits),
                                    session.Cancellation
                                )

                            session.Hir()
                            |> Result.bind (fun originalHir ->
                                candidate.Hir()
                                |> Result.bind (fun candidateHir ->
                                    if Hir.dump originalHir <> Hir.dump candidateHir then
                                        Error(
                                            InfrastructureFailure
                                                "SVC011 repair equivalence is not proven by normalized verified HIR"
                                        )
                                    else
                                        candidate.PublicProjection()
                                        |> Result.bind (fun projection ->
                                            let hash =
                                                Projection.inputPublicContract projection |> ContentHash.value

                                            if hash <> originalHash then
                                                Error(
                                                    InfrastructureFailure
                                                        "SVC012 repair changes the public contract"
                                                )
                                            else
                                                candidate.Mir()
                                                |> Result.map (fun _ ->
                                                    { Source = replacement
                                                      SourceFingerprint = ContentHash.value (Text.hash source)
                                                      PublicContractHash = hash })))))))

    let applySemanticRepair manifestPath request =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> applySemanticRepairInSession session request)

    let explainWithRepairs subject (session: CompilerSession) =
        semanticExplanationInSession subject session
        |> Result.bind (fun report ->
            match report.PublicContractHash, report.FileIdentity with
            | Some hash, Some file ->
                session.BindModule()
                |> Result.bind (fun bound ->
                    let fingerprint =
                        Text.hash (PackageSources.text session.Snapshot.Sources) |> ContentHash.value

                    let candidate =
                        bound.CanonicalFixCandidates
                        |> List.sortBy (fun fix -> fix.Range.Length, fix.Range.Start)
                        |> List.tryHead

                    match candidate with
                    | None -> Ok report
                    | Some candidate ->
                        let request =
                            { SnapshotIdentity = report.SnapshotIdentity
                              FileIdentity = file
                              SourceFingerprint = fingerprint
                              ExpectedPublicContractHash = hash
                              Fixes = [ semanticFix fingerprint candidate ] }

                        match applySemanticRepairInSession session request with
                        | Error CompilationCancelled -> Error CompilationCancelled
                        | Error(CompilationCapacity capacity) -> Error(CompilationCapacity capacity)
                        | Error _ -> Ok report
                        | Ok _ -> Ok { report with Repairs = [ request ] })
            | _ -> Ok report)

    let semanticExplanationRequest subject manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy cancellation limits manifestPath
            |> Result.bind (fun (session, _) -> explainWithRepairs subject session)

    let semanticExplanation subject manifestPath =
        semanticExplanationRequest subject manifestPath System.Threading.CancellationToken.None QueryLimits.defaults

    let openSemanticDocument manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            if PackageSources.isComposite session.Snapshot.Sources then
                Error(InfrastructureFailure "SVC017 semantic documents currently require a single-module package")
            else
                Ok(SemanticDocument(session.Snapshot, session.Queries.Limits)))

    let semanticDocumentExplanation subject (document: SemanticDocument) =
        let version, snapshot = document.Capture()

        explainWithRepairs subject (CompilerSession(snapshot, QueryExecutor(document.Limits)))
        |> Result.map (fun report -> version, report)

    let applySemanticDocumentRepair (document: SemanticDocument) expectedVersion request =
        let version, snapshot = document.Capture()

        if version <> expectedVersion then
            Error(InfrastructureFailure "SVC016 document version is stale")
        else
            applySemanticRepairInSession (CompilerSession(snapshot, QueryExecutor(document.Limits))) request
            |> Result.bind (fun repaired -> document.Update(expectedVersion, repaired.Source))

    let emitHirSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Hir())
        |> Result.map Hir.dump

    let unsafeMap manifestPath asJson =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Bind())
        |> Result.map (fun program ->
            let operations = program.Module.UnsafeOperations |> List.sortBy _.Origin.Start

            if asJson then
                operations
                |> List.map (fun operation ->
                    {| category = Ffi.unsafeCategoryName operation.Category
                       reason = operation.Reason
                       enclosingDeclaration = operation.EnclosingDeclaration
                       authority = operation.Authority
                       start = operation.Origin.Start
                       length = operation.Origin.Length |})
                |> fun value -> JsonSerializer.Serialize(value, JsonSerializerOptions(WriteIndented = true))
            else
                operations
                |> List.map (fun operation ->
                    let authority = operation.Authority |> Option.defaultValue "none"
                    $"{Ffi.unsafeCategoryName operation.Category}\t{operation.EnclosingDeclaration}\t{operation.Origin.Start}:{operation.Origin.Length}\t{operation.Reason}\t{authority}")
                |> String.concat Environment.NewLine
                |> fun value -> if value = "" then value else value + Environment.NewLine)

    let generateFfiBindings (manifestPath: string) (dependencyName: string) (moduleName: string) (outputPath: string) =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            let snapshot = session.Snapshot

            Loader.verifyNativeResources snapshot
            |> Result.mapError projectFailure
            |> Result.bind (fun () ->
                match
                    snapshot.Manifest.NativeDependencies
                    |> List.filter (fun (item: ManifestNativeDependency) -> item.Name = dependencyName)
                with
                | [ (dependency: ManifestNativeDependency) ] when
                    dependency.Language = "c" && dependency.Headers.Length = 1
                    ->
                    let configuration: BindgenConfiguration =
                        { Target = snapshot.Target.Triple
                          ClangPath =
                            if dependency.Clang = "sdk-default" then
                                "clang"
                            else
                                dependency.Clang
                          IncludeRoots =
                            Loader.nativeResources snapshot dependency.Name NativeIncludeRoot
                            |> List.map _.Path
                          Defines = dependency.Defines
                          ClangOptions = dependency.ClangOptions }

                    let header =
                        Loader.nativeResources snapshot dependency.Name NativeHeader |> List.exactlyOne

                    FfiBindgen.generateConfigured configuration header.Path moduleName dependencyName outputPath
                    |> Result.mapError InfrastructureFailure
                | [ dependency ] when dependency.Language <> "c" ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' is not C")
                | [ _ ] ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' must name exactly one header")
                | [] -> Error(InfrastructureFailure $"unknown native dependency '{dependencyName}'")
                | _ -> Error(InfrastructureFailure $"duplicate native dependency '{dependencyName}'")))

    let verifyFfiTreaties manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            Loader.verifyNativeResources session.Snapshot
            |> Result.mapError projectFailure
            |> Result.bind (fun () -> session.BindModule())
            |> Result.bind (fun boundModule ->
                TreatyVerifier.authenticateModule session.Snapshot boundModule
                |> Result.mapError (fun messages ->
                    InfrastructureFailure("FFI treaty verification failed: " + String.concat "; " messages))
                |> Result.map (fun (_, applications) ->
                    applications
                    |> List.map (fun application ->
                        $"{application.Plan.Symbol}\t{application.Plan.NativeDependency}\t{application.Plan.Blocking}\t{application.FileName}")
                    |> String.concat Environment.NewLine
                    |> fun value -> if value = "" then value else value + Environment.NewLine)))

    let emitMirSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.Mir())
        |> Result.map Pipeline.dump

    let emitLlvmSingle manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.CodegenUnit())
        |> Result.bind (Backend.render >> Result.mapError InfrastructureFailure)

    let emitLlvmWithOptimization (profile: string) raw manifestPath =
        let loaderProfile =
            Abi.loaderProfile profile |> Result.mapError InfrastructureFailure

        loaderProfile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifestPath
                selected)
        |> Result.bind (fun (session, _) ->
            session.CodegenUnit()
            |> Result.bind (Backend.emitObject >> Result.mapError InfrastructureFailure)
            |> Result.map (fun artifact -> if raw then artifact.RawLlvmText else artifact.LlvmText))

    let emitCHeader manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.BindModule())
        |> Result.bind (fun boundModule -> FfiHeader.generate boundModule |> Result.mapError InfrastructureFailure)

    let explainFfi manifestPath =
        let passing =
            function
            | CAbiIgnore -> "ignore"
            | CAbiDirect registers -> "direct(" + String.concat "," registers + ")"
            | CAbiIndirect alignment -> $"indirect(align={alignment})"

        createSession manifestPath
        |> Result.bind (fun (session, _) -> session.CodegenUnit())
        |> Result.map (fun unit ->
            unit.Abi.ForeignFunctions
            |> List.map (fun function' ->
                let parameters =
                    function'.Parameters
                    |> List.mapi (fun index parameter ->
                        $"p{index}:{parameter.Layout.CSize}/{parameter.Layout.CAlignment}:{passing parameter.Passing}")
                    |> String.concat " "

                let dependency = function'.NativeDependency |> Option.defaultValue "export"

                $"{function'.Symbol}\t{function'.Convention}\t{dependency}\t{parameters}\treturn:{function'.Return.Layout.CSize}/{function'.Return.Layout.CAlignment}:{passing function'.Return.Passing}")
            |> String.concat Environment.NewLine
            |> fun value -> if value = "" then value else value + Environment.NewLine)

    let explainBorrowRequest manifestPath cancellation limits =
        createSessionWithPolicy cancellation limits manifestPath
        |> Result.bind (fun (session, _) ->
            session.MirGeneric()
            |> Result.bind (fun body ->
                session.BorrowDiagnostics body
                |> Result.map (function
                    | [] ->
                        match Pipeline.borrowRelationExplanations body with
                        | [] -> "borrow: no conflicting live loans\n"
                        | relations ->
                            "borrow: normalized associated relations\n"
                            + (relations |> List.map (fun relation -> $"  {relation}\n") |> String.concat "")
                    | diagnostics -> diagnostics |> List.map Diagnostics.render |> String.concat Environment.NewLine)))

    let explainBorrow manifestPath =
        explainBorrowRequest manifestPath System.Threading.CancellationToken.None QueryLimits.defaults

    let queryTrace manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            session.Diagnostics()
            |> Result.bind (fun _ -> session.CodegenUnit())
            |> Result.map (fun _ -> session.Queries.Records()))

    let queryBaseline manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            let samples = ResizeArray<string * float * QueryRecord list * QueryStatistics>()

            let measure label action =
                session.Queries.BeginRequest()
                let timer = Stopwatch.StartNew()

                action ()
                |> Result.map (fun _ ->
                    timer.Stop()

                    samples.Add(
                        label,
                        timer.Elapsed.TotalMilliseconds,
                        session.Queries.Records(),
                        session.Queries.Statistics()
                    ))

            measure "cold-check" session.Diagnostics
            |> Result.bind (fun () -> measure "retained-repeat-check" session.Diagnostics)
            |> Result.bind (fun () -> measure "explain-after-check" (fun () -> session.Explain "api"))
            |> Result.bind (fun () -> measure "retained-repeat-explain" (fun () -> session.Explain "api"))
            |> Result.bind (fun () -> measure "codegen-after-explain" session.CodegenUnit)
            |> Result.bind (fun () -> measure "retained-repeat-codegen" session.CodegenUnit)
            |> Result.bind (fun () ->
                measure "released" (fun () ->
                    session.Queries.Release()
                    Ok()))
            |> Result.map (fun () -> samples |> Seq.toList))

    let measureSession manifestPath jsonPath =
        let proc = Process.GetCurrentProcess()
        proc.Refresh()
        let cpuStarted = proc.TotalProcessorTime
        let allocatedStarted = GC.GetTotalAllocatedBytes true
        let wall = Stopwatch.StartNew()
        let load = Stopwatch.StartNew()

        let session =
            createSessionWithPolicyMeasured
                System.Threading.CancellationToken.None
                QueryLimits.defaults
                manifestPath
                true

        let loadMilliseconds = load.Elapsed.TotalMilliseconds

        let write outcome failure (queries: QueryExecutor option) =
            wall.Stop()
            proc.Refresh()

            let phases, records, counters =
                match queries with
                | Some executor ->
                    executor.PhaseRecords() |> List.map measurePhase |> List.toArray,
                    executor.Records() |> List.map measureQuery |> List.toArray,
                    measureCounters (executor.Counters())
                | None -> [||], [||], [||]

            writeMeasureSample
                jsonPath
                { SchemaVersion = "buk.measure.v1"
                  Mode = "session"
                  Manifest = Path.GetFullPath manifestPath
                  Profile = "baseline"
                  CodegenIdentity = "not-emitted"
                  CorrectnessIdentity = "not-executed-by-compiler-measurement"
                  ExecutionExitCode = None
                  MeasuredObjectBytes = 0L
                  MeasuredExecutableBytes = 0L
                  MeasuredRawLlvmChars = 0
                  MeasuredLlvmChars = 0
                  MeasuredAssemblyBytes = 0L
                  WarmupCount = 0
                  RepetitionCount = 1
                  NoisePolicy = "single cold compiler invocation; runtime execution measured separately"
                  HardwareIdentity = Environment.OSVersion.VersionString
                  Outcome = outcome
                  Failure = failure
                  WallMilliseconds = wall.Elapsed.TotalMilliseconds
                  LoadMilliseconds = loadMilliseconds
                  ProcessCpuMilliseconds = (proc.TotalProcessorTime - cpuStarted).TotalMilliseconds
                  RuntimeWallMilliseconds = None
                  RuntimeProcessCpuMilliseconds = None
                  PeakWorkingSetBytes = proc.PeakWorkingSet64
                  GcAllocatedBytes = GC.GetTotalAllocatedBytes true - allocatedStarted
                  GcAllocatedBytesLimitation = "Managed allocations only; LLVM and linker native memory are excluded."
                  MeasurementEnabled = true
                  Phases = phases
                  Queries = records
                  Counters = counters }

        match session with
        | Error failure ->
            write "error" (compilerFailureText failure) None
            Error failure
        | Ok(session, _) ->
            session.Queries.BeginRequest()

            session.Diagnostics()
            |> Result.bind (fun _ -> session.Explain "api")
            |> Result.bind (fun _ -> session.CodegenUnit())
            |> Result.bind (fun _ -> session.CodegenUnit())
            |> function
                | Ok _ ->
                    write "ok" "" (Some session.Queries)
                    Ok()
                | Error failure ->
                    write "error" (compilerFailureText failure) (Some session.Queries)
                    Error failure

    let semanticReport operation manifestPath =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                semanticReportSingle operation manifestPath
            elif operation <> "concurrency" then
                semanticReportSingle operation manifestPath
            else
                let output =
                    Path.Combine(Path.GetTempPath(), "buk-concurrency-" + Guid.NewGuid().ToString("N"))

                try
                    buildWithSession (Ok resolved) false output
                    |> Result.map (fun artifact ->
                        { SchemaVersion = 1
                          Operation = operation
                          SourceFingerprint =
                            Text.hash (PackageSources.text session.Snapshot.Sources) |> ContentHash.value
                          Diagnostics = []
                          Facts = semanticFacts operation artifact.Bound []
                          Fixes = []
                          Tests = [] })
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let emitResolved manifestPath single select =
        createSession manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                single manifestPath
            else
                let output =
                    Path.Combine(Path.GetTempPath(), "buk-emit-" + Guid.NewGuid().ToString("N"))

                try
                    buildWithSession (Ok resolved) false output |> Result.map select
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let emitHir manifestPath =
        emitResolved manifestPath emitHirSingle _.HirText

    let emitMir manifestPath =
        emitResolved manifestPath emitMirSingle _.MirText

    let emitLlvm manifestPath =
        emitResolved manifestPath emitLlvmSingle _.LlvmText
