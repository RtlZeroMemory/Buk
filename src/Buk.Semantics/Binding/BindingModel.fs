// What this file is:
// BindingModel contains assembly-internal source declaration and draft facts.
// What it does:
// Shares headers, pending associated defaults and application recipes between
// the source binding owners, with source ranges and existing diagnostic names.
// Why and how:
// These records carry one compilation's source facts, not accepted semantic IR.
// Their consumers own completion and mutation; no completion table or service
// registry lives here. BindingModel's small helpers centralize source names and
// diagnostic origins without allocating semantic identities or resolving types.
// BindingImports carries the existing cross-assembly semantic input; it contains
// no source drafts or mutable completion state and confers no admission proof.
namespace Buk.Semantics

open System
open Buk.Base
open Buk.SourceSyntax

type internal FunctionHeader =
    { Syntax: FunctionSyntax
      FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      CExported: bool
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      CompilerPrimitive: CompilerPrimitive option
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      NoPanic: bool
      NoTrap: bool
      DeclaredEffects: DeclaredEffects
      ExecutionCeiling: ExecutionCeiling
      Relations: RelationDescriptor
      AccessSummary: AccessSummary }

type internal BodyBinding =
    | FunctionBodyBinding of BoundFunction
    | ConstantInitializerBinding of BoundExpression

type internal AssociatedConstantDefault =
    | NormalizedDefault of BoundExpression
    | DefaultInitializer of ExpressionSyntax

type internal FunctionApplicationDraft =
    { FunctionId: FunctionId
      BodyId: BodyId
      Template: FunctionHeader
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      mutable LocalIds: (LocalId * LocalId) list }

type internal TypeHeader =
    { Syntax: TypeDeclarationSyntax
      TypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list }

type internal FunctionDeclaration =
    { Syntax: FunctionSyntax
      Owner: TypeHeader option
      FunctionId: FunctionId
      BodyId: BodyId
      ExplicitParameters: SemanticGenericParameter list
      Problems: Diagnostic list }

type internal TypeAliasHeader =
    { Syntax: TypeAliasSyntax
      Name: string
      Parameters: SemanticGenericParameter list }

type internal InterfaceHeader =
    { Syntax: InterfaceSyntax
      InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list }

type internal InterfaceReference =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list
      Origin: TextRange }

type internal ConformanceDraft =
    { ConformanceId: ConformanceId
      Syntax: ConformanceSyntax
      TargetTypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      Constraints: SemanticConstraint list
      Parameters: SemanticGenericParameter list }

type internal DischargeCandidate =
    | LocalDischargeMethod of ConformanceId * string
    | ImportedDischargeMethod of FunctionHeader

type internal OpaqueInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      mutable FunctionId: FunctionId option
      mutable ImplementerTypeId: TypeId option }

type internal ErasedInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list }

type internal TypeApplicationDraft =
    { TypeId: TypeId
      Template: TypeApplicationTemplate
      Arguments: TypeId list
      Imported: bool
      ImportedConcrete: bool option
      mutable FieldIds: (FieldId * FieldId) list
      mutable CaseIds: (CaseId * CaseId) list }

type BindingImports =
    { Types: SemanticTypeDefinition list
      TypeTemplates: SemanticTypeTemplate list
      TypeApplications: SemanticTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      Constants: SemanticConstant list
      FixedArrays: SemanticFixedArray list
      Functions: ImportedFunction list
      FunctionTemplates: ImportedGenericFunction list
      FunctionApplications: SemanticFunctionApplication list
      Interfaces: SemanticInterface list
      Conformances: SemanticConformance list
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      ClosureEnvironmentTemplates: Set<TypeId> }

// BindingImports supplies the actual no-import input used by standalone binding.
// Package callers provide the same finite semantic fields after their own checks;
// authority and SemanticContext remain explicit inputs to the binding operation.
[<RequireQualifiedAccess>]
module BindingImports =
    let empty =
        { Types = []
          TypeTemplates = []
          TypeApplications = []
          TypeConstructors = []
          TypeAliases = []
          Constants = []
          FixedArrays = []
          Functions = []
          FunctionTemplates = []
          FunctionApplications = []
          Interfaces = []
          Conformances = []
          AuthenticatedTypes = Map.empty
          AuthenticatedProtocols = Map.empty
          ClosureEnvironmentTemplates = Set.empty }

module internal BindingModel =
    let capabilityWitnessPrefix = "__buk_using_"

    let reservedCapabilityWitnessName (name: string) =
        name.StartsWith(capabilityWitnessPrefix, StringComparison.Ordinal)

    let reservedTypeName name =
        BuiltinTypeIdentity.tryParse name |> Option.isSome

    let diagnostic id (tree: SyntaxTree) range message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }
