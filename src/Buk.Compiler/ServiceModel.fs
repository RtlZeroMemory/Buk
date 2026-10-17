// What this file is:
// Compiler service result contracts.
// What it does:
// Defines host request, diagnostic, projection, emitted-result and measurement DTOs.
// Why and how:
// These values describe host outcomes; semantic identity allocation belongs to the imported catalog owner.
namespace Buk.Compiler

open System
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics

// A diagnostic that names a file arrives in PackageDiagnostics with the sources of the package
// whose member files its file ids index (the request root's, or a dependency's): presentation
// never re-reads a package. UserDiagnostics are file-less (project and manifest problems).
type CompilerFailure =
    | UserDiagnostics of Diagnostic list
    | PackageDiagnostics of DiagnosticSource list * Diagnostic list
    | InfrastructureFailure of string
    /// A compiler invariant failed. The source may be valid; the CLI reports an internal
    /// compiler error with a bug-report hint.
    | CompilerInvariantFailure of string
    | CompilationCancelled
    | CompilationCapacity of QueryCapacity

// CompilerFailure translates query outcomes into host failure categories. It
// preserves cancellation/capacity separately from diagnostics; query cycles are
// infrastructure failures and an already classified failure passes through.
[<RequireQualifiedAccess>]
module CompilerFailure =
    let ofQueryResult =
        function
        | Ok value -> Ok value
        | Error QueryError.Cancelled -> Error CompilationCancelled
        | Error(QueryError.Capacity capacity) -> Error(CompilationCapacity capacity)
        | Error(QueryError.Cycle keys) ->
            let cycle = String.concat " -> " keys
            Error(InfrastructureFailure $"QRY002 query cycle: {cycle}")
        | Error(QueryError.Failed failure) -> Error failure

    /// A codegen planning failure: an invariant of verified MIR is an internal compiler error.
    let ofCodegen =
        function
        | CodegenRejected message -> InfrastructureFailure message
        | CodegenInvariant message -> CompilerInvariantFailure message

    /// The failure of a package's localized diagnostics: PackageDiagnostics with the package's
    /// sources when any names a file, else file-less UserDiagnostics (DIAG-003 item 3, BP-R100).
    let ofPackageDiagnostics (sources: Buk.SourceSyntax.PackageSources) (diagnostics: Diagnostic list) =
        if diagnostics |> List.exists _.FileId.IsSome then
            PackageDiagnostics(Diagnostics.packageSources sources, diagnostics)
        else
            UserDiagnostics diagnostics

    /// The diagnostics of a failure of the package whose sources are `sources` itself: its
    /// UserDiagnostics, or PackageDiagnostics that carry its own sources. A dependency's
    /// attributed failure carries the dependency's sources and is not the package's own: it
    /// stays an outer failure, so its diagnostics are never relabelled as this package's.
    let ownDiagnostics (sources: Buk.SourceSyntax.PackageSources) failure =
        match failure with
        | UserDiagnostics diagnostics -> Some diagnostics
        | PackageDiagnostics(files, diagnostics) when
            List.map _.SourceFile files = List.map _.SourceFile (Diagnostics.packageSources sources)
            ->
            Some diagnostics
        | _ -> None

    /// A failure of the package itself, by `ownDiagnostics`.
    let (|OwnDiagnostics|_|) sources failure = ownDiagnostics sources failure

    /// Localizes a package's diagnostics from its composite source space to member files; the
    /// one route by which a package's source diagnostics become a failure that carries them.
    let localize (sources: Buk.SourceSyntax.PackageSources) failure =
        match failure with
        | UserDiagnostics diagnostics ->
            diagnostics
            |> List.map (Diagnostics.localize sources)
            |> ofPackageDiagnostics sources
        | PackageDiagnostics(files, diagnostics) ->
            PackageDiagnostics(files, diagnostics |> List.map (Diagnostics.localize sources))
        | other -> other

type BuildArtifact =
    { ExecutablePath: string
      ObjectPaths: string list
      // Inspection demands one ordinary checked compilation on an authenticated object hit.
      Bound: Lazy<Result<BoundModule, CompilerFailure>>
      HirText: Lazy<Result<string, CompilerFailure>>
      MirText: Lazy<Result<string, CompilerFailure>>
      // Present exactly for a build with Inspect: both texts of its one emission.
      RawLlvmText: Result<string, CompilerFailure> option
      LlvmText: Result<string, CompilerFailure> option
      CodegenIdentity: string }

/// Native build options. Inspect renders the raw and optimized LLVM texts during the build's one
/// emission (on an executable-store hit, during its one inspection compile); without it no LLVM
/// text is rendered.
type BuildOptions = { Inspect: bool }

type MeasurePhaseV1 =
    { Name: string
      InclusiveMilliseconds: float
      ExclusiveMilliseconds: float
      FingerprintMilliseconds: float
      AllocatedBytes: int64
      CallCount: int64
      Disposition: string }

type MeasureQueryV1 =
    { Key: string
      Dependencies: string list
      Fingerprint: string option
      Disposition: string
      Why: string
      InclusiveMilliseconds: float
      ExclusiveMilliseconds: float
      FingerprintMilliseconds: float
      AllocatedBytes: int64
      EvaluationCount: int64 }

type MeasureCounterV1 = { Name: string; Value: int64 }

type MeasureSessionOperationV1 =
    { Label: string
      OperationId: string
      StartedUtc: string
      CompletedUtc: string
      SnapshotIdentity: string
      Outcome: string
      Failure: string
      WallMilliseconds: float
      CurrentThreadAllocatedBytes: int64
      EstimatedManagedLiveBytes: int64
      WorkingSetBytes: int64
      PrivateMemoryBytes: int64
      RequestEvaluations: int64
      Evaluations: int64
      ExecutedQueries: int64
      CacheHits: int64
      Cutoffs: int64
      CacheEntries: int
      RetainedBackingGenerations: int
      RequestWork: MeasureCounterV1 array
      Counters: MeasureCounterV1 array
      Queries: MeasureQueryV1 array
      Phases: MeasurePhaseV1 array }

type MeasureSampleV1 =
    { SchemaVersion: string
      OperationId: string
      StartedUtc: string
      CompletedUtc: string
      Mode: string
      Manifest: string
      Profile: string
      CodegenIdentity: string
      CorrectnessIdentity: string
      ExecutionExitCode: int option
      MeasuredObjectBytes: int64
      MeasuredExecutableBytes: int64
      MeasuredRawLlvmChars: int
      MeasuredLlvmChars: int
      MeasuredAssemblyBytes: int64
      WarmupCount: int
      RepetitionCount: int
      NoisePolicy: string
      HardwareIdentity: string
      Outcome: string
      Failure: string
      WallMilliseconds: float
      LoadMilliseconds: float
      ProcessCpuMilliseconds: float
      RuntimeWallMilliseconds: float option
      RuntimeProcessCpuMilliseconds: float option
      PeakWorkingSetBytes: int64
      GcAllocatedBytes: int64
      EstimatedManagedLiveBytes: int64
      WorkingSetBytes: int64
      PrivateMemoryBytes: int64
      GcAllocatedBytesLimitation: string
      // Absolute process values when the sample is written (JIT and GC since process start).
      JitCompiledMethods: int64
      JitMilliseconds: float
      GcGen0Collections: int
      GcGen1Collections: int
      GcGen2Collections: int
      GcPauseMilliseconds: float
      MeasurementEnabled: bool
      Phases: MeasurePhaseV1 array
      Queries: MeasureQueryV1 array
      Counters: MeasureCounterV1 array
      [<System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)>]
      SessionOperations: MeasureSessionOperationV1 array option }

type SemanticRangeV1 = { Start: int; Length: int }

/// A related span with the stage's statement of its role, as the CLI JSON carries it (T3.5).
type SemanticRelatedV1 =
    { Start: int
      Length: int
      Label: string }

// `File` is the member file (relative to the package manifest) a diagnostic or fix addresses,
// when the report knows its package; ranges are local to that file.
type SemanticDiagnosticV1 =
    { Id: string
      File: string option
      Severity: string
      Category: string
      Stage: string
      Range: SemanticRangeV1 option
      Message: string
      Related: SemanticRelatedV1 list
      Notes: string list }

type NumericPolicyInputV1 = { Path: string; Sha256: string }

type NumericPolicyAuthorityInputV1 = { Path: string; Sha256: string option }

type NumericPolicyAuthorityStateV1 =
    { Manifest: string
      RawFfi: bool
      Trusted: bool
      CanonicalStd: bool }

type NumericPolicyFileV1 =
    { Path: string
      Sha256: string
      Manifest: string
      CandidateInitializers: int
      Diagnostics: SemanticDiagnosticV1 list }

type NumericPolicyLoadInputV1 =
    { Path: string
      Directory: bool
      Sha256: string option }

type NumericPolicyQualificationV1 =
    { Manifest: string
      Target: string
      Source: NumericPolicyInputV1 option
      SnapshotIdentity: string option
      LoadInputs: NumericPolicyLoadInputV1 list
      AuthorityInputs: NumericPolicyAuthorityInputV1 list
      AuthorityState: NumericPolicyAuthorityStateV1 list
      LoadFailure: string option
      Passed: bool
      FailureKind: string option
      Diagnostics: SemanticDiagnosticV1 list
      Failure: string option }

// One (package, target) row of the report's mir-work: the work of compiling it once (own),
// the work replayed for it into later qualifications, and how many times it was charged.
type NumericPolicyPackageV1 =
    { Package: string
      Target: string
      OwnMirWork: int64
      ReplayedMirWork: int64
      Charges: int64 }

type NumericPolicyReportV1 =
    { SchemaVersion: string
      Root: string
      InventoryIdentity: string
      Strict: bool
      Compliant: bool
      Violations: int
      MirWork: int64
      // Sum of own work over Packages: each (package, target) compiled once per run unless the
      // run's library memo evicts it (more than 64 rows) and compiles it again.
      DistinctMirWork: int64
      ImportedBytes: int64
      Packages: NumericPolicyPackageV1 list
      Inputs: NumericPolicyInputV1 list
      Files: NumericPolicyFileV1 list
      Qualifications: NumericPolicyQualificationV1 list
      UnqualifiedSources: string list }

type SemanticFactV1 =
    { Kind: string
      Subject: string
      Properties: (string * string) list }

type SemanticFixV1 =
    { Id: string
      File: string option
      Applicability: string
      SourceFingerprint: string
      Range: SemanticRangeV1
      Replacement: string
      Message: string
      Facts: (string * string) list }

type SemanticTestResultV1 =
    { Name: string
      Outcome: string
      Details: string list }

type SemanticReportV1 =
    { SchemaVersion: int
      Operation: string
      SourceFingerprint: string
      Diagnostics: SemanticDiagnosticV1 list
      Facts: SemanticFactV1 list
      Fixes: SemanticFixV1 list
      Tests: SemanticTestResultV1 list }

type SemanticRepairRequestV1 =
    { SnapshotIdentity: string
      FileIdentity: string
      SourceFingerprint: string
      ExpectedPublicContractHash: string
      Fixes: SemanticFixV1 list }

type SemanticRepairResultV1 =
    { Source: byte array
      SourceFingerprint: string
      PublicContractHash: string }

type SemanticDocumentSnapshotV1 =
    { Version: string
      SnapshotIdentity: string
      FileIdentity: string
      SourceFingerprint: string
      Source: byte array }

/// One witness of an explanation: its role and its range, which is local to the member file
/// `File` names when the producer localizes it (`explain borrow`, ruling BP-R97 Q2).
type SemanticWitnessV1 =
    { Role: string
      File: string option
      Range: SemanticRangeV1 }

type SemanticExplanationV1 =
    { SubjectIdentity: string
      Name: string
      Truth: SemanticFactV1 list
      Cause: string
      Witnesses: SemanticWitnessV1 list
      Consequence: string
      UnsupportedReason: string option }

type SemanticExplanationReportV1 =
    { SchemaVersion: int
      Subject: string
      SnapshotIdentity: string
      FileIdentity: string option
      PublicContractHash: string option
      Explanations: SemanticExplanationV1 list
      Diagnostics: SemanticDiagnosticV1 list
      Repairs: SemanticRepairRequestV1 list
      UnsupportedReason: string option }

type SourceFreeCompilation =
    { Contracts: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      GenericAuthorities: VerifiedGenericCapsule list
      PublicContract: ContentHash }

// The dependency facts a consumer package binds against, prepared once from its loaded bundles.
type SourceFreeConsumerImports =
    {
        TargetOverlay: TargetOverlay
        Compilation: SourceFreeCompilation
        ProjectionTypeApplications: TypeApplicationContract list
        Prepared: PreparedImportedDeclarations
        Types: Map<StableKey, TypeId>
        Builtins: BuiltinTypes
        /// The identity of the selection these imports were prepared from (each dependency's
        /// admission and required keys, the resolved names and member demand, the target): the
        /// prepared layer, dense identities included, is a function of it (FRONT2, T4.7 d).
        Selection: string
    }

type SourceFreeConsumerFailure =
    | DependencyFailure of BkiError
    | ConsumerDiagnostics of Diagnostic list
    | ConsumerVerification of string
    /// The request itself is invalid (an unknown BUK_VERIFY, or shadow without a directory):
    /// the same request error the session route reports.
    | ConsumerRequest of string
    | ConsumerInvariant of string
    | ConsumerCancelled
    | ConsumerCapacity of QueryCapacity

type SourceFreeConsumerCompilation =
    { Bound: BoundModule
      // A library emission's projection with symbols (its preliminary interface, carrying the
      // native companion); None for an executable.
      Projection: ProjectionInput option
      FunctionSymbols: Map<FunctionId, string>
      ProjectionBound: BoundModule
      ProjectionDeclarations: DeclarationContract list
      ProjectionGenerics: GenericCapsule list
      ProjectionRelations: RelationSummary list
      ProjectionTypeApplications: TypeApplicationContract list
      Hir: VerifiedHir
      // The admitted SemanticGeneric MIR's body-derived contracts, which projection publishes.
      Contracts: ContractTable
      Mir: VerifiedCodegenReady
      Abi: CodegenUnit
      // Carries both LLVM texts exactly when the compile was asked to inspect.
      Artifact: BackendArtifact }

type SourceFreeDependency =
    private
        { Bundle: VerifiedBundle
          Cohort: string
          Catalog: ImportedDeclarationCatalog
          AuthenticatedTypeKeys: Set<StableKey> }
