// What this file is:
// NumericPolicyService.
// What it does:
// Numeric qualification reports and authenticated report IO
// Why and how:
// Preserves source inventory membership, strictness, bounded qualification and stream-based hashing; report publication retains the existing atomic route.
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


module internal NumericPolicyService =
    open CompilationHost
    open SourceFreeDependencies
    open SourceFreeCompilationHost
    open PackageCompilation

    let numericPolicyFailure =
        function
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) ->
            diagnostics
            |> Diagnostics.order
            |> List.map Diagnostics.render
            |> String.concat "\n"
        | InfrastructureFailure message -> $"infrastructure: {message}"
        | CompilerInvariantFailure message -> $"internal compiler error: {message}"
        | CompilationCancelled -> "compilation cancelled"
        | CompilationCapacity capacity -> $"capacity: {capacity.Limit} exceeds {capacity.Maximum}: {capacity.Key}"

    let numericPolicyInput path hash : NumericPolicyInputV1 =
        { Path = path
          Sha256 = ContentHash.value hash }

    let numericPolicyTargets (manifest: PackageManifest) =
        if manifest.TargetSources.IsEmpty then
            Target.admittedTargets |> List.map _.Triple
        else
            manifest.TargetSources |> List.map fst

    let loadNumericPolicyTarget cancellation limits toolchain manifest triple =
        match Target.resolve triple with
        | Error problem -> Error(projectFailure [ problem ]), []
        | Ok target ->
            let result, inputs =
                Loader.loadWithInputsWithPolicy cancellation limits manifest target "release" toolchain

            result |> Result.mapError projectFailure, inputs

    let numericPolicyAuthority request limits snapshot =
        FfiBindgen.captureAuthorities request limits snapshot
        |> Result.map (fun authorities ->
            (FfiBindgen.capturedInputs authorities
             |> List.map (fun (path, hash) ->
                 { NumericPolicyAuthorityInputV1.Path = path
                   Sha256 = hash })),
            FfiBindgen.capturedState authorities)

    let numericPolicyQualificationInputs request limits manifest triple snapshot loadInputs =
        let authority =
            match snapshot with
            | Ok snapshot -> numericPolicyAuthority request limits snapshot
            | Error _ -> Ok([], [])

        authority
        |> Result.map (fun (inputs, state) ->
            { Manifest = manifest
              Target = triple
              Source =
                snapshot
                |> Result.toOption
                |> Option.map (fun (snapshot: WorkspaceSnapshot) ->
                    let primary = PackageSources.primary snapshot.Sources
                    numericPolicyInput primary.Path (Text.hash primary.Source))
              SnapshotIdentity =
                snapshot
                |> Result.toOption
                |> Option.map (fun snapshot -> ContentHash.value snapshot.Identity)
              LoadInputs =
                loadInputs
                |> List.map (fun (input: LoadInput) ->
                    { Path = input.Path
                      Directory = input.Directory
                      Sha256 = input.Hash |> Option.map ContentHash.value })
              AuthorityInputs = inputs
              AuthorityState = state
              LoadFailure =
                match snapshot with
                | Ok _ -> None
                | Error problem -> Some(numericPolicyFailure problem)
              Passed = false
              FailureKind = None
              Diagnostics = []
              Failure = None })

    let numericPolicyInventoryInputs (inventory: SourceInventory) =
        (inventory.Packages
         |> List.map (fun package -> numericPolicyInput package.ManifestPath package.Manifest.Hash))
        @ (inventory.Sources
           |> List.map (fun (path, source) -> numericPolicyInput path (Text.hash source)))

    let validNumericPolicyReport (report: NumericPolicyReportV1) =
        let present value = not (isNull (box value))
        let text value = not (String.IsNullOrWhiteSpace value)

        let hash (value: string) =
            text value
            && value.Length = 64
            && (value |> Seq.forall (fun c -> (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))

        let values check items =
            present items
            && (items |> List.forall (fun value -> present value && check value))

        let input (value: NumericPolicyInputV1) =
            present value && text value.Path && hash value.Sha256

        let range (value: SemanticRangeV1) =
            present value && value.Start >= 0 && value.Length >= 0

        let diagnostic (value: SemanticDiagnosticV1) =
            text value.Id
            && text value.Severity
            && text value.Category
            && text value.Stage
            && text value.Message
            && Option.forall range value.Range
            && values
                (fun (related: SemanticRelatedV1) ->
                    present related
                    && related.Start >= 0
                    && related.Length >= 0
                    && text related.Label)
                value.Related
            && values (fun _ -> true) value.Notes

        let file (value: NumericPolicyFileV1) =
            text value.Path
            && hash value.Sha256
            && text value.Manifest
            && value.CandidateInitializers >= 0
            && values diagnostic value.Diagnostics

        let qualification (value: NumericPolicyQualificationV1) =
            text value.Manifest
            && text value.Target
            && Option.forall input value.Source
            && Option.forall hash value.SnapshotIdentity
            && values
                (fun (input: NumericPolicyLoadInputV1) -> text input.Path && Option.forall hash input.Sha256)
                value.LoadInputs
            && values
                (fun (value: NumericPolicyAuthorityInputV1) -> text value.Path && Option.forall hash value.Sha256)
                value.AuthorityInputs
            && values (fun (value: NumericPolicyAuthorityStateV1) -> text value.Manifest) value.AuthorityState
            && Option.forall text value.LoadFailure
            && Option.forall text value.Failure
            && values diagnostic value.Diagnostics
            && (value.Source.IsSome = value.SnapshotIdentity.IsSome)
            && (if value.Passed then
                    value.Source.IsSome
                    && value.LoadFailure.IsNone
                    && value.FailureKind.IsNone
                    && value.Failure.IsNone
                    && value.Diagnostics.IsEmpty
                else
                    value.Failure.IsSome
                    && (value.FailureKind
                        |> Option.exists (fun kind ->
                            List.contains kind [ "diagnostics"; "infrastructure"; "cancelled"; "capacity" ])))

        let package (value: NumericPolicyPackageV1) =
            text value.Package
            && text value.Target
            && value.OwnMirWork >= 0L
            && value.ReplayedMirWork >= 0L
            && value.Charges >= 1L

        // One row per (package, target), in ordinal order; the rows partition mirWork.
        let packagesPartitionMirWork () =
            let keys = report.Packages |> List.map (fun value -> value.Package, value.Target)

            keys = (keys |> List.distinct |> List.sortWith compare)
            && report.Packages
               |> List.sumBy (fun value -> value.OwnMirWork + value.ReplayedMirWork) = report.MirWork
            && report.DistinctMirWork = (report.Packages |> List.sumBy _.OwnMirWork)

        present report
        && report.SchemaVersion = "buk.numeric-policy.v3"
        && text report.Root
        && hash report.InventoryIdentity
        && report.Violations >= 0
        && report.MirWork >= 0L
        && report.ImportedBytes >= 0L
        && values package report.Packages
        && packagesPartitionMirWork ()
        && values input report.Inputs
        && values file report.Files
        && values qualification report.Qualifications
        && values text report.UnqualifiedSources
        && report.Violations = (report.Files
                                |> List.sumBy (fun file ->
                                    file.Diagnostics
                                    |> List.filter (fun problem -> problem.Id = "STD001")
                                    |> List.length))
        && report.Compliant = (report.Violations = 0
                               && (report.Files |> List.forall (fun file -> file.Diagnostics.IsEmpty))
                               && (report.Qualifications |> List.forall _.Passed)
                               && report.UnqualifiedSources.IsEmpty)

    /// Rechecks the inputs of an already executed report. The receipt owns proof that it was executed.
    let verifyNumericPolicyInputsFor (request: BuildRequest) limits directory (report: NumericPolicyReportV1) =
        let cancellation = request.Cancellation
        let directory = BuildRequest.resolvePath request directory

        try
            Loader.sourceInventoryWithPolicy cancellation limits directory
            |> Result.mapError projectFailure
            |> Result.bind (fun inventory ->
                if
                    not (validNumericPolicyReport report)
                    || report.Root <> inventory.Root
                    || report.InventoryIdentity <> ContentHash.value inventory.Identity
                    || report.Inputs <> numericPolicyInventoryInputs inventory
                then
                    Error(InfrastructureFailure "numeric-policy report inventory is missing or changed")
                elif
                    isNull (box report.Qualifications)
                    || (report.Qualifications |> List.exists (box >> isNull))
                then
                    Error(InfrastructureFailure "numeric-policy report qualification inputs are missing")
                else
                    match findLinker request with
                    | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
                    | Some linker ->
                        let toolchain = toolchainIdentity linker

                        let expected =
                            inventory.Packages
                            |> List.collect (fun package ->
                                numericPolicyTargets package.Manifest
                                |> List.map (fun triple -> package.ManifestPath, triple))
                            |> List.fold
                                (fun state (manifest, triple) ->
                                    state
                                    |> Result.bind (fun values ->
                                        let snapshot, loadInputs =
                                            loadNumericPolicyTarget cancellation limits toolchain manifest triple

                                        match snapshot with
                                        | Error(CompilationCancelled as problem)
                                        | Error(CompilationCapacity _ as problem) -> Error problem
                                        | _ ->
                                            numericPolicyQualificationInputs
                                                request
                                                limits
                                                manifest
                                                triple
                                                snapshot
                                                loadInputs
                                            |> Result.map (fun value -> value :: values)))
                                (Ok [])
                            |> Result.map List.rev

                        expected
                        |> Result.bind (fun expected ->
                            let recorded =
                                report.Qualifications
                                |> List.map (fun value ->
                                    { value with
                                        Passed = false
                                        FailureKind = None
                                        Diagnostics = []
                                        Failure = None })

                            if expected <> recorded then
                                Error(
                                    InfrastructureFailure
                                        "numeric-policy target, snapshot or authority inputs changed"
                                )
                            else
                                Loader.sourceInventoryWithPolicy cancellation limits directory
                                |> Result.mapError projectFailure
                                |> Result.bind (fun current ->
                                    cancellation.ThrowIfCancellationRequested()

                                    if current.Identity = inventory.Identity then
                                        Ok()
                                    else
                                        Error(
                                            InfrastructureFailure
                                                "numeric-policy source inventory changed during verification"
                                        ))))
        with
        | :? OperationCanceledException when cancellation.IsCancellationRequested -> Error CompilationCancelled
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)

    let verifyNumericPolicyInputsWithPolicy cancellation limits directory report =
        verifyNumericPolicyInputsFor
            (BuildRequest.withCancellation cancellation (BuildRequest.ofProcess ()))
            limits
            directory
            report

    let verifyNumericPolicyInputs directory report =
        verifyNumericPolicyInputsFor (BuildRequest.ofProcess ()) QueryLimits.defaults directory report

    let numericPolicyFor (request: BuildRequest) limits directory strict =
        let cancellation = request.Cancellation
        let directory = BuildRequest.resolvePath request directory

        compilationWork request limits
        |> Result.bind (fun work ->
            Loader.sourceInventoryWithPolicy cancellation limits directory
            |> Result.mapError projectFailure
            |> Result.map (fun inventory -> { work with BoundAggregateWork = true }, inventory))
        |> Result.bind (fun (work, inventory) ->
            try
                let pathComparer =
                    if OperatingSystem.IsWindows() then
                        StringComparer.OrdinalIgnoreCase
                    else
                        StringComparer.Ordinal

                let sourceInputs = Dictionary<string, SourceText>(pathComparer)
                let manifestInputs = Dictionary<string, SourceInventoryPackage>(pathComparer)
                let owners = Dictionary<string, string>(pathComparer)

                for path, source in inventory.Sources do
                    sourceInputs.Add(path, source)

                for package in inventory.Packages do
                    manifestInputs.Add(package.ManifestPath, package)

                    for source in package.SourcePaths do
                        owners.Add(source, package.ManifestPath)

                let files =
                    inventory.Sources
                    |> List.map (fun (path, source) ->
                        cancellation.ThrowIfCancellationRequested()
                        let characters = (Text.content source).Length

                        if characters > limits.MaxSyntaxCharacters then
                            Error(
                                CompilationCapacity
                                    { Key = path
                                      Limit = "syntax-characters"
                                      Maximum = limits.MaxSyntaxCharacters
                                      Observed = int64 characters
                                      Location = None }
                            )
                        else
                            let tree = Parser.parseWithCancellation cancellation source

                            let syntax =
                                tree.Diagnostics
                                |> List.map (fun problem ->
                                    { Id = problem.Id
                                      Category = Syntax
                                      Stage = "syntax"
                                      FileId = Some tree.FileId
                                      Range = Some problem.Range
                                      Message = problem.Message
                                      Related = []
                                      Fixes = []
                                      Notes = [] })

                            Ok
                                { Path = path
                                  Sha256 = ContentHash.value (Text.hash source)
                                  Manifest = owners[path]
                                  CandidateInitializers = tree.ConstantInitializers.Length
                                  Diagnostics =
                                    syntax @ NumericPolicy.diagnostics cancellation tree
                                    |> Diagnostics.order
                                    |> List.map SemanticServices.semanticDiagnostic })
                    |> List.fold
                        (fun state value ->
                            state
                            |> Result.bind (fun values -> value |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.map List.rev

                files
                |> Result.bind (fun files ->
                    match findLinker request with
                    | None -> Error(InfrastructureFailure "TOOL001 native linker was not found")
                    | Some linker ->
                        let toolchain = toolchainIdentity linker
                        // One memo per run: dependencies are compiled once within the run and
                        // replayed into their dependents, while the report (own, replayed and
                        // distinct work) stays a function of the run's inputs, never of what
                        // the process compiled before.
                        let memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity

                        let qualifications = ResizeArray<NumericPolicyQualificationV1>()
                        let qualified = HashSet<string>(pathComparer)
                        let mutable terminalFailure = None

                        let matchesInventory snapshot =
                            let visited = HashSet<string * ContentHash>()

                            let rec matches (snapshot: WorkspaceSnapshot) =
                                cancellation.ThrowIfCancellationRequested()

                                if not (visited.Add(snapshot.ManifestPath, snapshot.Identity)) then
                                    true
                                else
                                    let current =
                                        match manifestInputs.TryGetValue snapshot.ManifestPath with
                                        | true, expected ->
                                            expected.Manifest.Hash = snapshot.Manifest.Hash
                                            && (PackageSources.members snapshot.Sources
                                                |> List.forall (fun member' ->
                                                    match sourceInputs.TryGetValue member'.Path with
                                                    | true, source -> Text.hash source = Text.hash member'.Source
                                                    | _ -> false))
                                        | _ -> false

                                    current && (snapshot.Dependencies |> List.forall (snd >> matches))

                            matches snapshot

                        for package in inventory.Packages do
                            for triple in numericPolicyTargets package.Manifest do
                                if terminalFailure.IsNone then
                                    cancellation.ThrowIfCancellationRequested()

                                    let snapshot, loadInputs =
                                        loadNumericPolicyTarget
                                            cancellation
                                            limits
                                            toolchain
                                            package.ManifestPath
                                            triple

                                    match
                                        numericPolicyQualificationInputs
                                            request
                                            limits
                                            package.ManifestPath
                                            triple
                                            snapshot
                                            loadInputs
                                    with
                                    | Error failure -> terminalFailure <- Some failure
                                    | Ok inputs ->
                                        let validation =
                                            snapshot
                                            |> Result.bind (fun snapshot ->
                                                if package.Manifest.Kind <> "library" then
                                                    Error(
                                                        InfrastructureFailure
                                                            "numeric-policy qualification requires a library package"
                                                    )
                                                elif not (matchesInventory snapshot) then
                                                    Error(
                                                        InfrastructureFailure
                                                            "numeric-policy inventory differs from the actual compilation graph"
                                                    )
                                                else
                                                    let staging =
                                                        Path.Combine(
                                                            BuildRequest.temporaryDirectory request,
                                                            "buk-policy-" + Guid.NewGuid().ToString("N")
                                                        )

                                                    Directory.CreateDirectory staging |> ignore

                                                    try
                                                        let _, _, compileLibrary =
                                                            libraryCompiler
                                                                memo
                                                                work
                                                                snapshot
                                                                staging
                                                                (captureAuthorities work snapshot)

                                                        compileLibrary snapshot
                                                        |> Result.bind (fun _ ->
                                                            cancellation.ThrowIfCancellationRequested()

                                                            numericPolicyAuthority request limits snapshot
                                                            |> Result.bind (fun current ->
                                                                if
                                                                    current = (inputs.AuthorityInputs,
                                                                               inputs.AuthorityState)
                                                                then
                                                                    Ok()
                                                                else
                                                                    Error(
                                                                        InfrastructureFailure
                                                                            "numeric-policy authority input changed during qualification"
                                                                    )))
                                                    finally
                                                        Directory.Delete(staging, true))

                                        match validation with
                                        | Error(CompilationCancelled as failure)
                                        | Error(CompilationCapacity _ as failure) -> terminalFailure <- Some failure
                                        | _ -> ()

                                        // A passing qualification covers every member file it compiled.
                                        match validation, snapshot with
                                        | Ok _, Ok snapshot ->
                                            for member' in PackageSources.members snapshot.Sources do
                                                qualified.Add member'.Path |> ignore
                                        | _ -> ()

                                        qualifications.Add
                                            { inputs with
                                                Passed = Result.isOk validation
                                                FailureKind =
                                                    match validation with
                                                    | Ok _ -> None
                                                    | Error(UserDiagnostics _)
                                                    | Error(PackageDiagnostics _) -> Some "diagnostics"
                                                    | Error(InfrastructureFailure _)
                                                    | Error(CompilerInvariantFailure _) -> Some "infrastructure"
                                                    | Error CompilationCancelled -> Some "cancelled"
                                                    | Error(CompilationCapacity _) -> Some "capacity"
                                                Diagnostics =
                                                    match validation with
                                                    | Error(UserDiagnostics problems)
                                                    | Error(PackageDiagnostics(_, problems)) ->
                                                        problems
                                                        |> Diagnostics.order
                                                        |> List.map SemanticServices.semanticDiagnostic
                                                    | _ -> []
                                                Failure =
                                                    match validation with
                                                    | Ok _ -> None
                                                    | Error failure -> Some(numericPolicyFailure failure) }

                        let qualifications = qualifications |> Seq.toList

                        let unqualified =
                            files |> List.map _.Path |> List.filter (qualified.Contains >> not)

                        let violations =
                            files
                            |> List.sumBy (fun file ->
                                file.Diagnostics
                                |> List.filter (fun problem -> problem.Id = "STD001")
                                |> List.length)

                        match terminalFailure with
                        | Some failure -> Error failure
                        | None when not work.Attribution.Exact ->
                            Error(
                                CompilerInvariantFailure
                                    "numeric-policy mir-work attribution replayed other than its retained shares"
                            )
                        | None ->
                            let statistics = work.Queries.Statistics()

                            let packages =
                                work.Attribution.Rows()
                                |> List.map (fun row ->
                                    ({ Package = row.Package
                                       Target = row.Target
                                       OwnMirWork = row.OwnMirWork
                                       ReplayedMirWork = row.ReplayedMirWork
                                       Charges = row.Charges }
                                    : NumericPolicyPackageV1))

                            let report =
                                { SchemaVersion = "buk.numeric-policy.v3"
                                  Root = inventory.Root
                                  InventoryIdentity = ContentHash.value inventory.Identity
                                  Strict = strict
                                  Compliant =
                                    violations = 0
                                    && (files |> List.forall (fun file -> file.Diagnostics.IsEmpty))
                                    && (qualifications |> List.forall _.Passed)
                                    && unqualified.IsEmpty
                                  Violations = violations
                                  MirWork = statistics.RequestWork |> Map.tryFind "mir-work" |> Option.defaultValue 0L
                                  DistinctMirWork = packages |> List.sumBy _.OwnMirWork
                                  ImportedBytes =
                                    statistics.RequestWork |> Map.tryFind "imported-bytes" |> Option.defaultValue 0L
                                  Packages = packages
                                  Inputs = numericPolicyInventoryInputs inventory
                                  Files = files
                                  Qualifications = qualifications
                                  UnqualifiedSources = unqualified }

                            verifyNumericPolicyInputsFor request limits inventory.Root report
                            |> Result.map (fun () -> report))
            with
            | :? OperationCanceledException when cancellation.IsCancellationRequested -> Error CompilationCancelled
            | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
            | :? IOException as problem -> Error(InfrastructureFailure problem.Message))

    let numericPolicyWithPolicy cancellation limits directory strict =
        numericPolicyFor
            (BuildRequest.withCancellation cancellation (BuildRequest.ofProcess ()))
            limits
            directory
            strict

    let numericPolicy directory strict =
        numericPolicyFor (BuildRequest.ofProcess ()) QueryLimits.defaults directory strict

    let numericPolicyJsonOptions () =
        JsonSerializerOptions(
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = Serialization.JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false
        )

    let writeNumericPolicyReport path (report: NumericPolicyReportV1) =
        try
            if not (validNumericPolicyReport report) then
                Error(InfrastructureFailure "malformed numeric-policy report shape")
            else
                let path = AbsolutePath.normalize path
                let root = Path.TrimEndingDirectorySeparator(AbsolutePath.normalize report.Root)

                let rootPrefix =
                    if Path.EndsInDirectorySeparator root then
                        root
                    else
                        root + string Path.DirectorySeparatorChar

                let comparison =
                    if OperatingSystem.IsWindows() then
                        StringComparison.OrdinalIgnoreCase
                    else
                        StringComparison.Ordinal

                let inputPaths =
                    (report.Inputs |> List.map _.Path)
                    @ (report.Qualifications
                       |> List.collect (fun value -> value.AuthorityInputs |> List.map _.Path))
                    @ (report.Qualifications
                       |> List.collect (fun value -> value.LoadInputs |> List.map _.Path))

                let inputDirectory =
                    report.Qualifications
                    |> List.collect _.LoadInputs
                    |> List.exists (fun input ->
                        let directory = Path.TrimEndingDirectorySeparator(AbsolutePath.normalize input.Path)

                        let prefix =
                            if Path.EndsInDirectorySeparator directory then
                                directory
                            else
                                directory + string Path.DirectorySeparatorChar

                        input.Directory
                        && (path.Equals(directory, comparison) || path.StartsWith(prefix, comparison)))

                let mutable ancestor = path
                let mutable linked = false

                while not (String.IsNullOrEmpty ancestor) do
                    if File.Exists ancestor || Directory.Exists ancestor then
                        linked <-
                            linked
                            || ((File.GetAttributes ancestor &&& FileAttributes.ReparsePoint) <> enum 0)

                    ancestor <- Path.GetDirectoryName ancestor

                if
                    linked
                    || inputDirectory
                    || path.Equals(root, comparison)
                    || path.StartsWith(rootPrefix, comparison)
                    || (inputPaths
                        |> List.exists (fun input -> path.Equals(AbsolutePath.normalize input, comparison)))
                then
                    Error(
                        InfrastructureFailure
                            "numeric-policy report output must be outside the audited root and input paths, without links"
                    )
                else
                    let bytes = JsonSerializer.SerializeToUtf8Bytes(report, numericPolicyJsonOptions ())
                    let maximum = QueryLimits.defaults.MaxSourceBytes

                    if bytes.Length > maximum then
                        Error(
                            CompilationCapacity
                                { Key = path
                                  Limit = "numeric-report-bytes"
                                  Maximum = maximum
                                  Observed = int64 bytes.Length
                                  Location = None }
                        )
                    else
                        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
                        let temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp"

                        try
                            File.WriteAllBytes(temporary, bytes)
                            File.Move(temporary, path, true)
                            Ok path
                        finally
                            if File.Exists temporary then
                                File.Delete temporary
        with
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)
        | :? ArgumentException as problem -> Error(InfrastructureFailure problem.Message)

    /// Reads the report `path` names for `request`: a relative path resolves against the request's
    /// directory, while the capacity key keeps the path as written (the argument stays raw).
    let readNumericPolicyReportFor request (path: string) =
        try
            use stream = File.OpenRead(BuildRequest.resolvePath request path)
            let maximum = QueryLimits.defaults.MaxSourceBytes

            if stream.Length > int64 maximum then
                Error(
                    CompilationCapacity
                        { Key = path
                          Limit = "numeric-report-bytes"
                          Maximum = maximum
                          Observed = stream.Length
                          Location = None }
                )
            else
                let bytes = Array.zeroCreate<byte> (int stream.Length)
                stream.ReadExactly bytes

                if stream.ReadByte() <> -1 then
                    Error(InfrastructureFailure "numeric-policy report changed while reading")
                else
                    let report =
                        JsonSerializer.Deserialize<NumericPolicyReportV1>(
                            ReadOnlySpan<byte>(bytes),
                            numericPolicyJsonOptions ()
                        )

                    if not (validNumericPolicyReport report) then
                        Error(InfrastructureFailure "malformed numeric-policy report shape")
                    else
                        Ok report
        with
        | :? JsonException as problem ->
            Error(InfrastructureFailure $"malformed numeric-policy report: {problem.Message}")
        | :? UnauthorizedAccessException as problem -> Error(InfrastructureFailure problem.Message)
        | :? IOException as problem -> Error(InfrastructureFailure problem.Message)
        | :? ArgumentException as problem -> Error(InfrastructureFailure problem.Message)

    let readNumericPolicyReport path =
        readNumericPolicyReportFor (BuildRequest.ofProcess ()) path
