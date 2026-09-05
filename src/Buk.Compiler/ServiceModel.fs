namespace Buk.Compiler

open Buk.Backend.Llvm
open Buk.Base
open Buk.Mir
open Buk.Semantics

type CompilerFailure =
    | UserDiagnostics of Diagnostic list
    | InfrastructureFailure of string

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
    | RehydratedFunction of FunctionId * BodyId
    | RehydratedInterface of InterfaceId

type SourceFreeDependency =
    private
        { Bundle: VerifiedBundle
          Cohort: string
          Context: SemanticContext
          LocalDeclarations: Map<StableKey, RehydratedDeclarationId>
          AuthenticatedTypeKeys: Set<StableKey> }
