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

    // In-process forms with an explicit cancellation token run as this process's request.
    let private processRequest cancellation =
        BuildRequest.withCancellation cancellation (BuildRequest.ofProcess ())

    let grantResolvedAuthorityForTarget request target manifestPath packages =
        Target.resolve target
        |> Result.mapError (fun problem -> projectFailure [ problem ])
        |> Result.bind (fun target ->
            match findLinker request with
            | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
            | Some linker ->
                Loader.load (BuildRequest.resolvePath request manifestPath) target "release" (toolchainIdentity linker)
                |> Result.mapError projectFailure
                |> Result.bind (
                    FfiBindgen.grantResolvedAuthorityFor request (Set.ofList packages)
                    >> Result.mapError InfrastructureFailure
                ))

    let grantResolvedAuthority request manifestPath packages =
        Target.admittedHost ()
        |> Result.mapError (fun problem -> InfrastructureFailure problem.Message)
        |> Result.bind (fun target -> grantResolvedAuthorityForTarget request target.Triple manifestPath packages)

    let entryTypecheckRequest manifestPath (cancellation: System.Threading.CancellationToken) limits =
        if cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy (processRequest cancellation) limits manifestPath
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
            createSessionWithPolicy (processRequest cancellation) limits manifestPath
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

    let semanticApiDifference request beforeManifest afterManifest =
        createSessionFor request beforeManifest
        |> Result.bind (fun (before, _) ->
            createSessionFor request afterManifest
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
                | Reclaimed typeId -> $"Reclaimed({typeName typeId})"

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
                |> Map.ofList

            // Each explanation's first line is its label; a label naming a function by its
            // dense ID is replaced as a whole by its source name (never a substring match).
            let named (fact: string) =
                let split = fact.IndexOf '\n'
                let label = if split < 0 then fact else fact.Substring(0, split)

                (Map.tryFind label names |> Option.defaultValue label)
                + fact.Substring label.Length

            borrowFacts
            |> List.map (fun fact ->
                { Kind = "borrow"
                  Subject = bound.Name
                  Properties = [ "normalized-relation", named fact ] })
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

    let semanticReportSingle request operation manifestPath =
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
            createSessionFor request manifestPath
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
                              Fixes =
                                (allocatorMigrationFixes fingerprint tree
                                 @ rejectedSourceFixes fingerprint sources tree diagnostics
                                 |> localized)
                                @ (diagnostics |> List.collect (diagnosticFixesIn sources))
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
                                          Diagnostics =
                                            program.Module.CanonicalFixCandidates
                                            |> List.filter (fun fix -> fix.Id = "CAN020" || fix.Id = "CAN021")
                                            |> List.map (semanticFix fingerprint)
                                            |> localized
                                            |> List.map (fun fix ->
                                                { Id = fix.Id
                                                  File = fix.File
                                                  Severity = "warning"
                                                  Category = "Canonicalization"
                                                  Stage = "binding"
                                                  Range = Some fix.Range
                                                  Message = fix.Message
                                                  Related = []
                                                  Notes =
                                                    fix.Facts
                                                    |> List.map (fun (name, value) -> name + ": " + value) })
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
                            let candidateSnapshot = WorkspaceSnapshot.withSources sources snapshot

                            session.Hir()
                            |> Result.bind (fun originalHir ->
                                session.WithCandidate(
                                    candidateSnapshot,
                                    session.Queries.Limits,
                                    false,
                                    fun candidate ->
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
                                                        Projection.inputPublicContract projection
                                                        |> ContentHash.value

                                                    if hash <> originalHash then
                                                        Error(
                                                            InfrastructureFailure
                                                                "SVC012 repair changes the public contract"
                                                        )
                                                    else
                                                        candidate.Mir()
                                                        |> Result.map (fun _ ->
                                                            { Source = replacement
                                                              SourceFingerprint =
                                                                ContentHash.value (Text.hash source)
                                                              PublicContractHash = hash })))
                                )))))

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

    let private semanticExplanationWith (request: BuildRequest) limits subject manifestPath =
        if request.Cancellation.IsCancellationRequested then
            Error CompilationCancelled
        else
            createSessionWithPolicy request limits manifestPath
            |> Result.bind (fun (session, _) -> explainWithRepairs subject session)

    let semanticExplanationRequest subject manifestPath cancellation limits =
        semanticExplanationWith (processRequest cancellation) limits subject manifestPath

    let semanticExplanation request subject manifestPath =
        semanticExplanationWith request QueryLimits.defaults subject manifestPath

    let openSemanticDocument manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            if PackageSources.isComposite session.Snapshot.Sources then
                Error(InfrastructureFailure "SVC017 semantic documents currently require a single-module package")
            else
                Ok(SemanticDocument(session.Snapshot, session.Queries.Limits)))

    let semanticDocumentExplanation subject (document: SemanticDocument) =
        let version, snapshot = document.Capture()

        sessionFromSnapshot
            LibraryCompilationMemo.shared
            (BuildRequest.ofProcess ())
            (QueryExecutor(document.Limits))
            snapshot
        |> Result.bind (explainWithRepairs subject)
        |> Result.map (fun report -> version, report)

    let applySemanticDocumentRepair (document: SemanticDocument) expectedVersion request =
        let version, snapshot = document.Capture()

        if version <> expectedVersion then
            Error(InfrastructureFailure "SVC016 document version is stale")
        else
            sessionFromSnapshot
                LibraryCompilationMemo.shared
                (BuildRequest.ofProcess ())
                (QueryExecutor(document.Limits))
                snapshot
            |> Result.bind (fun session -> applySemanticRepairInSession session request)
            |> Result.bind (fun repaired -> document.Update(expectedVersion, repaired.Source))

    let emitHirSingle request manifestPath =
        createSessionFor request manifestPath
        |> Result.bind (fun (session, _) -> session.Hir())
        |> Result.map Hir.dump

    let unsafeMap request manifestPath asJson =
        createSessionFor request manifestPath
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

    let generateFfiBindings
        request
        (manifestPath: string)
        (dependencyName: string)
        (moduleName: string)
        (outputPath: string)
        =
        createSessionFor request manifestPath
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

                    FfiBindgen.generateConfiguredFor
                        request
                        configuration
                        header.Path
                        moduleName
                        dependencyName
                        outputPath
                    |> Result.mapError InfrastructureFailure
                | [ dependency ] when dependency.Language <> "c" ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' is not C")
                | [ _ ] ->
                    Error(InfrastructureFailure $"native dependency '{dependencyName}' must name exactly one header")
                | [] -> Error(InfrastructureFailure $"unknown native dependency '{dependencyName}'")
                | _ -> Error(InfrastructureFailure $"duplicate native dependency '{dependencyName}'")))

    let verifyFfiTreaties request manifestPath =
        createSessionFor request manifestPath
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

    let emitMirSingle request manifestPath =
        createSessionFor request manifestPath
        |> Result.bind (fun (session, _) -> session.Mir())
        |> Result.map Pipeline.dump

    let emitLlvmSingle request manifestPath =
        createSessionFor request manifestPath
        |> Result.bind (fun (session, _) ->
            session.VerifiedCodegenUnit()
            |> Result.bind (fun unit ->
                session.VerifiesEachLlvmPass()
                |> Result.bind (fun each ->
                    BuildRequest.jobs request
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun jobs ->
                        Backend.renderVerified request.Workers jobs request.Cancellation each unit
                        |> Result.mapError InfrastructureFailure))))

    let emitLlvmWithOptimization request (profile: string) raw manifestPath =
        let loaderProfile =
            Abi.loaderProfile profile |> Result.mapError InfrastructureFailure

        loaderProfile
        |> Result.bind (fun selected ->
            createSessionWithLoaderProfile request QueryLimits.defaults manifestPath selected)
        |> Result.bind (fun (session, _) ->
            session.VerifiedCodegenUnit()
            |> Result.bind (fun unit ->
                session.VerifiesEachLlvmPass()
                |> Result.bind (fun each ->
                    BuildRequest.jobs request
                    |> Result.mapError InfrastructureFailure
                    |> Result.bind (fun jobs ->
                        Backend.emitVerifiedInspectedObject request.Workers jobs None request.Cancellation each unit
                        |> Result.mapError InfrastructureFailure)))
            |> Result.map (fun artifact ->
                let texts = artifact.Inspection.Value in if raw then texts.RawLlvmText else texts.LlvmText))

    let emitCHeader request manifestPath =
        createSessionFor request manifestPath
        |> Result.bind (fun (session, _) -> session.BindModule())
        |> Result.bind (fun boundModule -> FfiHeader.generate boundModule |> Result.mapError InfrastructureFailure)

    let explainFfi request manifestPath =
        let passing =
            function
            | CAbiIgnore -> "ignore"
            | CAbiDirect registers -> "direct(" + String.concat "," registers + ")"
            | CAbiIndirect alignment -> $"indirect(align={alignment})"

        createSessionFor request manifestPath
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
        createSessionWithPolicy (processRequest cancellation) limits manifestPath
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

    // One fresh-request lifecycle for the API baseline and optional CLI measurements.
    // Metadata snapshots follow the timer/allocation interval; records and phases retain
    // prior observations, whereas request work resets and lifetime counters are differenced.
    let private measureRequest (session: CompilerSession) label action record =
        session.Queries.BeginRequest()
        let before = session.Queries.Statistics()
        let beforeCounters = session.Queries.Counters() |> Map.ofList
        let allocated = GC.GetAllocatedBytesForCurrentThread()
        let startedUtc = DateTimeOffset.UtcNow.ToString("O")
        let started = Stopwatch.GetTimestamp()
        let outcome = action () |> Result.map ignore
        let milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds
        let allocation = GC.GetAllocatedBytesForCurrentThread() - allocated

        let counters =
            session.Queries.Counters()
            |> List.map (fun (name, amount) ->
                name, amount - (Map.tryFind name beforeCounters |> Option.defaultValue 0L))

        let completedUtc = DateTimeOffset.UtcNow.ToString("O")

        record
            label
            startedUtc
            completedUtc
            milliseconds
            allocation
            before
            (session.Queries.Statistics())
            counters
            outcome

        outcome

    let private queryBaselineInSession (session: CompilerSession) afterCodegen record =
        let measure label action =
            measureRequest session label action record

        measure "cold-check" session.Diagnostics
        |> Result.bind (fun () -> measure "retained-repeat-check" session.Diagnostics)
        |> Result.bind (fun () -> measure "explain-after-check" (fun () -> session.Explain "api"))
        |> Result.bind (fun () -> measure "retained-repeat-explain" (fun () -> session.Explain "api"))
        |> Result.bind (fun () -> measure "codegen-after-explain" session.CodegenUnit)
        |> Result.bind (fun () -> measure "retained-repeat-codegen" session.CodegenUnit)
        |> Result.bind (fun () -> afterCodegen |> Option.map (fun run -> run ()) |> Option.defaultValue (Ok()))
        |> Result.bind (fun () ->
            measure "released" (fun () ->
                session.Queries.Release()
                Ok()))

    let queryBaseline manifestPath =
        createSession manifestPath
        |> Result.bind (fun (session, _) ->
            let samples = ResizeArray<string * float * QueryRecord list * QueryStatistics>()

            queryBaselineInSession session None (fun label _ _ milliseconds _ _ statistics _ _ ->
                samples.Add(label, milliseconds, session.Queries.Records(), statistics))
            |> Result.map (fun () -> samples |> Seq.toList))

    let private measureSessionWithRequests request requests edit manifestPath jsonPath =
        let operationId = Guid.NewGuid().ToString("N")
        let startedUtc = DateTimeOffset.UtcNow.ToString("O")
        let proc = Process.GetCurrentProcess()
        proc.Refresh()
        let cpuStarted = proc.TotalProcessorTime
        let allocatedStarted = GC.GetTotalAllocatedBytes true
        let wall = Stopwatch.StartNew()
        let load = Stopwatch.StartNew()

        let session =
            createSessionWithPolicyMeasured request QueryLimits.defaults manifestPath true

        let loadMilliseconds = load.Elapsed.TotalMilliseconds
        let operations = ResizeArray<MeasureSessionOperationV1>()
        let mutable codegenIdentity = "not-emitted"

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

            let runtime = processRuntimeCounters ()

            writeMeasureSample
                jsonPath
                { SchemaVersion = "buk.measure.v2"
                  OperationId = operationId
                  StartedUtc = startedUtc
                  CompletedUtc = DateTimeOffset.UtcNow.ToString("O")
                  Mode = "session"
                  Manifest = Path.GetFullPath(manifestPath, request.WorkingDirectory)
                  Profile = "baseline"
                  CodegenIdentity = codegenIdentity
                  CorrectnessIdentity = "not-executed-by-compiler-measurement"
                  ExecutionExitCode = None
                  MeasuredObjectBytes = 0L
                  MeasuredExecutableBytes = 0L
                  MeasuredRawLlvmChars = 0
                  MeasuredLlvmChars = 0
                  MeasuredAssemblyBytes = 0L
                  WarmupCount = 0
                  RepetitionCount = 1
                  NoisePolicy =
                    if requests then
                        "fresh requests with per-operation current-thread allocations and lifetime-counter deltas; query/phase snapshots retain prior observations; edit controls bind fresh with and without previous borrow proofs; edit query timers exclude snapshot loading and object-byte comparison; release measures query backing; no runtime execution"
                    else
                        "single cold compiler invocation; runtime execution measured separately"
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
                  EstimatedManagedLiveBytes = GC.GetTotalMemory false
                  WorkingSetBytes = proc.WorkingSet64
                  PrivateMemoryBytes = proc.PrivateMemorySize64
                  GcAllocatedBytesLimitation = "Managed allocations only; LLVM and linker native memory are excluded."
                  JitCompiledMethods = runtime.JitCompiledMethods
                  JitMilliseconds = runtime.JitMilliseconds
                  GcGen0Collections = runtime.GcGen0Collections
                  GcGen1Collections = runtime.GcGen1Collections
                  GcGen2Collections = runtime.GcGen2Collections
                  GcPauseMilliseconds = runtime.GcPauseMilliseconds
                  MeasurementEnabled = true
                  Phases = phases
                  Queries = records
                  Counters = counters
                  SessionOperations = if requests then Some(operations.ToArray()) else None }

        match session with
        | Error failure ->
            write "error" (compilerFailureText failure) None
            Error failure
        | Ok(session, _) ->
            let record
                (current: CompilerSession)
                label
                startedUtc
                completedUtc
                milliseconds
                allocated
                (before: QueryStatistics)
                statistics
                counters
                result
                =
                let outcome, failure =
                    match result with
                    | Ok() -> "ok", ""
                    | Error failure -> "error", compilerFailureText failure

                proc.Refresh()

                operations.Add
                    { Label = label
                      OperationId = operationId + ":" + string operations.Count
                      StartedUtc = startedUtc
                      CompletedUtc = completedUtc
                      SnapshotIdentity = ContentHash.value current.Snapshot.Identity
                      Outcome = outcome
                      Failure = failure
                      WallMilliseconds = milliseconds
                      CurrentThreadAllocatedBytes = allocated
                      EstimatedManagedLiveBytes = GC.GetTotalMemory false
                      WorkingSetBytes = proc.WorkingSet64
                      PrivateMemoryBytes = proc.PrivateMemorySize64
                      RequestEvaluations = statistics.RequestEvaluations
                      Evaluations = statistics.Evaluations - before.Evaluations
                      ExecutedQueries = statistics.ExecutedQueries - before.ExecutedQueries
                      CacheHits = statistics.CacheHits - before.CacheHits
                      Cutoffs = statistics.Cutoffs - before.Cutoffs
                      CacheEntries = statistics.CacheEntries
                      RetainedBackingGenerations = statistics.RetainedBackingGenerations
                      RequestWork = statistics.RequestWork |> Map.toList |> measureCounters
                      Counters = measureCounters counters
                      Queries = current.Queries.Records() |> List.map measureQuery |> List.toArray
                      Phases = current.Queries.PhaseRecords() |> List.map measurePhase |> List.toArray }

            let editedRequests =
                edit
                |> Option.map (fun (memberPath, replacementPath) () ->
                    let editedSnapshot =
                        lazy
                            (try
                                let member' =
                                    PackageSources.members session.Snapshot.Sources
                                    |> List.tryFind (fun member' -> member'.RelativePath = memberPath)

                                match member' with
                                | None ->
                                    Error(
                                        InfrastructureFailure
                                            $"SVC017 edited package member '{memberPath}' was not found"
                                    )
                                | Some member' ->
                                    let length = FileInfo(replacementPath).Length

                                    if length > int64 session.Queries.Limits.MaxSourceBytes then
                                        Error(
                                            CompilationCapacity
                                                { Key = "Document.Edit"
                                                  Limit = "source-bytes"
                                                  Maximum = session.Queries.Limits.MaxSourceBytes
                                                  Observed = length
                                                  Location = None }
                                        )
                                    else
                                        Text.admit (Text.fileId member'.Source) (File.ReadAllBytes replacementPath)
                                        |> Result.mapError (fun problem -> InfrastructureFailure $"SVC002 {problem}")
                                        |> Result.bind (fun text ->
                                            let bytes = Text.bytes text |> Array.length |> int64

                                            let total =
                                                PackageSources.members session.Snapshot.Sources
                                                |> List.sumBy (fun other ->
                                                    if other.RelativePath = memberPath then
                                                        0L
                                                    else
                                                        int64 (Text.bytes other.Source).Length)
                                                |> (+) bytes

                                            let capacity limit maximum observed =
                                                Error(
                                                    CompilationCapacity
                                                        { Key = "Document.Edit"
                                                          Limit = limit
                                                          Maximum = maximum
                                                          Observed = observed
                                                          Location = None }
                                                )

                                            if bytes > int64 session.Queries.Limits.MaxSourceBytes then
                                                capacity "source-bytes" session.Queries.Limits.MaxSourceBytes bytes
                                            elif total > int64 session.Queries.Limits.MaxTotalSourceBytes then
                                                capacity
                                                    "total-source-bytes"
                                                    session.Queries.Limits.MaxTotalSourceBytes
                                                    total
                                            elif Text.hash text = Text.hash member'.Source then
                                                Error(
                                                    InfrastructureFailure
                                                        "MEASURE002 edited member contents are unchanged"
                                                )
                                            else
                                                PackageSources.replace memberPath text session.Snapshot.Sources
                                                |> Result.mapError (fun problem ->
                                                    InfrastructureFailure $"SVC017 {problem}"))
                                        |> Result.map (fun sources ->
                                            WorkspaceSnapshot.withSources sources session.Snapshot)
                             with error ->
                                 Error(InfrastructureFailure $"SVC017 {error.Message}"))

                    measureRequest session "edited-snapshot" (fun () -> editedSnapshot.Value) (record session)
                    |> Result.bind (fun () ->
                        let snapshot = editedSnapshot.Value |> Result.toOption |> Option.get

                        sessionFromSnapshot
                            LibraryCompilationMemo.shared
                            session.Request
                            (QueryExecutor(session.Queries.Limits, measure = true))
                            snapshot
                        |> Result.bind (fun control ->

                            try
                                session.WithCandidate(
                                    snapshot,
                                    session.Queries.Limits,
                                    true,
                                    fun seeded ->
                                        let mutable freshBytes = None

                                        measureRequest
                                            control
                                            "edited-fresh-codegen"
                                            control.CodegenUnit
                                            (record control)
                                        |> Result.bind (fun () ->
                                            measureRequest
                                                seeded
                                                "edited-reused-codegen"
                                                seeded.CodegenUnit
                                                (record seeded))
                                        |> Result.bind (fun () ->
                                            measureRequest
                                                control
                                                "edited-fresh-object"
                                                (fun () ->
                                                    control.ObjectFile()
                                                    |> Result.map (fun artifact ->
                                                        freshBytes <-
                                                            Some(NativeObjects.identity artifact.Objects)))
                                                (record control))
                                        |> Result.bind (fun () ->
                                            measureRequest
                                                seeded
                                                "edited-reused-object"
                                                (fun () ->
                                                    seeded.ObjectFile()
                                                    |> Result.bind (fun artifact ->
                                                        if
                                                            freshBytes = Some(
                                                                NativeObjects.identity artifact.Objects
                                                            )
                                                        then
                                                            codegenIdentity <-
                                                                ContentHash.value (
                                                                    NativeObjects.identity artifact.Objects
                                                                )

                                                            Ok()
                                                        else
                                                            Error(
                                                                InfrastructureFailure
                                                                    "MEASURE001 edited fresh/reused object bytes differ"
                                                            )))
                                                (record seeded))
                                )
                            finally
                                control.Queries.Release())))

            let result =
                if requests then
                    queryBaselineInSession session editedRequests (record session)
                else
                    session.Queries.BeginRequest()

                    session.Diagnostics()
                    |> Result.bind (fun _ -> session.Explain "api")
                    |> Result.bind (fun _ -> session.CodegenUnit())
                    |> Result.bind (fun _ -> session.CodegenUnit())
                    |> Result.map ignore

            result
            |> function
                | Ok _ ->
                    write "ok" "" (Some session.Queries)
                    Ok()
                | Error failure ->
                    write "error" (compilerFailureText failure) (Some session.Queries)
                    Error failure

    let measureSession request manifestPath jsonPath =
        measureSessionWithRequests request false None manifestPath jsonPath

    let measureSessionRequests request manifestPath jsonPath =
        measureSessionWithRequests request true None manifestPath jsonPath

    let measureSessionEditRequests request memberPath replacementPath manifestPath jsonPath =
        measureSessionWithRequests request true (Some(memberPath, replacementPath)) manifestPath jsonPath

    let semanticReport request operation manifestPath =
        createSessionFor request manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                semanticReportSingle request operation manifestPath
            elif operation <> "concurrency" then
                semanticReportSingle request operation manifestPath
            else
                let output =
                    Path.Combine(
                        BuildRequest.temporaryDirectory request,
                        "buk-concurrency-" + Guid.NewGuid().ToString("N")
                    )

                try
                    buildWithSession { Inspect = false } (Ok resolved) false output
                    |> Result.bind (fun artifact ->
                        artifact.Bound.Value
                        |> Result.map (fun bound ->
                            { SchemaVersion = 1
                              Operation = operation
                              SourceFingerprint =
                                Text.hash (PackageSources.text session.Snapshot.Sources) |> ContentHash.value
                              Diagnostics = []
                              Facts = semanticFacts operation bound []
                              Fixes = []
                              Tests = [] }))
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let emitResolved request options manifestPath single select =
        createSessionFor request manifestPath
        |> Result.bind (fun ((session, _) as resolved) ->
            if session.Snapshot.Dependencies.IsEmpty then
                single request manifestPath
            else
                let output =
                    Path.Combine(BuildRequest.temporaryDirectory request, "buk-emit-" + Guid.NewGuid().ToString("N"))

                try
                    buildWithSession options (Ok resolved) false output |> Result.bind select
                finally
                    if Directory.Exists output then
                        Directory.Delete(output, true))

    let emitHir request manifestPath =
        emitResolved request { Inspect = false } manifestPath emitHirSingle (fun artifact -> artifact.HirText.Value)

    let emitMir request manifestPath =
        emitResolved request { Inspect = false } manifestPath emitMirSingle (fun artifact -> artifact.MirText.Value)

    let emitLlvm request manifestPath =
        emitResolved request { Inspect = true } manifestPath emitLlvmSingle (fun artifact ->
            artifact.LlvmText
            |> Option.defaultValue (Error(CompilerInvariantFailure "an inspected build carries no LLVM text")))
