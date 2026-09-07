namespace Buk.Compiler

open Buk.Backend.Llvm
open Buk.Base
open Buk.Mir
open Buk.Semantics

type CompilerFailure =
    | UserDiagnostics of Diagnostic list
    | InfrastructureFailure of string
    | CompilationCancelled
    | CompilationCapacity of QueryCapacity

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

type BuildArtifact =
    { ExecutablePath: string
      ObjectPath: string
      Bound: BoundModule
      HirText: string
      MirText: string
      LlvmText: string }

type SemanticRangeV1 = { Start: int; Length: int }

type SemanticDiagnosticV1 =
    { Id: string
      Severity: string
      Category: string
      Stage: string
      Range: SemanticRangeV1 option
      Message: string
      Related: SemanticRangeV1 list
      Notes: string list }

type SemanticFactV1 =
    { Kind: string
      Subject: string
      Properties: (string * string) list }

type SemanticFixV1 =
    { Id: string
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

type SemanticWitnessV1 =
    { Role: string; Range: SemanticRangeV1 }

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
      PublicContract: ContentHash }

type SourceFreeConsumerFailure =
    | DependencyFailure of BkiError
    | ConsumerDiagnostics of Diagnostic list
    | ConsumerVerification of string
    | ConsumerCancelled
    | ConsumerCapacity of QueryCapacity

type SourceFreeConsumerCompilation =
    { Bound: BoundModule
      FunctionSymbols: Map<FunctionId, string>
      ProjectionBound: BoundModule
      ProjectionDeclarations: DeclarationContract list
      ProjectionGenerics: GenericCapsule list
      ProjectionRelations: RelationSummary list
      ProjectionTypeApplications: TypeApplicationContract list
      Hir: VerifiedHir
      Mir: VerifiedCodegenReady
      Artifact: BackendArtifact }

type private RehydratedDeclarationId =
    | RehydratedType of TypeId
    | RehydratedAlias
    | RehydratedConstant
    | RehydratedFunction of FunctionId * BodyId
    | RehydratedInterface of InterfaceId

type SourceFreeDependency =
    private
        { Bundle: VerifiedBundle
          Cohort: string
          Context: SemanticContext
          LocalDeclarations: Map<StableKey, RehydratedDeclarationId>
          AuthenticatedTypeKeys: Set<StableKey> }
