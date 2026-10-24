// What this file is:
// Immutable raw BKI schema and explicit signer/trust material.
// What it does:
// Defines declaration, generic body, companion and error contracts, and the stable key, which is
// read by position (root, module, then kind and name steps) and never by keyword substring.
// Why and how:
// Raw schema is constructible for decoding and adversarial tests; bundle admission owns accepted values.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Security.Cryptography
open System.Text.RegularExpressions
open Buk.Base

// ProjectionCohort pins the wire/compiler compatibility identity used at admission.
[<RequireQualifiedAccess>]
module ProjectionCohort =
    let current = "buk-0.1|projection-22|generic-ir-9|relation-3|async-abi-1"

type ParameterContract =
    { Name: string
      Role: ParameterRole
      Mode: PassingMode
      TypeKey: StableKey }

type ConstantContract =
    | Int32ConstantContract of int32
    | FloatBitsConstantContract of uint64
    | Int64ConstantContract of int64
    | UnsignedConstantContract of uint64
    | BooleanConstantContract of bool
    | TextConstantContract of ImmutableBytes
    | UnitConstantContract
    | ScalarRecipeConstantContract of StableKey

// Scalar arguments are compile-time identities, never runtime nominal types.
// Each node retains its exact value type; provenance is deliberately not serialized.
type AssociatedConstantSelectionContract =
    { SubjectTypeKey: StableKey
      InterfaceKey: StableKey
      ArgumentKeys: StableKey list
      Name: string }

type ScalarConstantTermContract =
    { ValueTypeKey: StableKey
      Kind: ScalarConstantTermKindContract }

and ScalarConstantTermKindContract =
    | ScalarValueContract of ConstantContract
    | ScalarParameterContract of StableKey
    | ScalarAssociatedConstantContract of AssociatedConstantSelectionContract
    | ScalarUnaryContract of BoundUnaryOperator * ScalarConstantTermContract
    | ScalarBinaryContract of ScalarConstantTermContract * BoundBinaryOperator * ScalarConstantTermContract

type ConstantExtentContract =
    | KnownExtentContract of uint64
    | DependentExtentContract of StableKey

type ExecutionContract =
    | DirectContract
    | SelectableContract
    | SuspendingContract

type EffectContract =
    { Domains: EffectDomain list
      Blocking: BlockingPolicy }

/// A callable type's projected contract: its flags (the `must_drop` obligation
/// permission among them, CE2), invocation, signature keys, execution, effect
/// ceiling, relation hashes and access summary. A record, so a new contract
/// component is one field and not another positional edit at every reader.
type CallableShapeContract =
    { UnsafeCallerObligation: bool
      Scoped: bool
      Escaping: bool
      MustDrop: bool
      NoAlloc: bool
      NonBlocking: bool
      NoPanic: bool
      NoTrap: bool
      Invocation: PassingMode
      ParameterModes: PassingMode list
      ParameterKeys: StableKey list
      ResultKey: StableKey
      FailureKey: StableKey option
      Execution: ExecutionContract
      Effects: EffectContract
      Relations: ContentHash list
      Accesses: BoundaryAccess list }

type TypeKindContract =
    | ScalarConstantArgumentContract of ScalarConstantTermContract
    | StructContract
    | ViewStructContract
    | EnumContract
    | FlagsEnumContract
    | UnionContract
    | FailureSetContract of StableKey list
    | TupleContract of StableKey list
    | OpaqueContract of StableKey
    | OpaqueInlineContract
    | CFunctionPointerContract of CCallingConvention * StableKey list * StableKey
    | CallableTypeContract of CallableShapeContract

type FieldContract = { Name: string; TypeKey: StableKey }

type CaseContract =
    { Name: string
      Fields: FieldContract list
      DiscriminantBits: uint64 option
      FlagsRole: FiniteScalarCaseRole }

type ConstraintContract =
    { SubjectTypeKey: StableKey
      InterfaceKey: StableKey
      ArgumentTypeKeys: StableKey list }

type TypeDeclarationContract =
    { Kind: TypeKindContract
      GenericParameters: (string * StableKey) list
      Constraints: ConstraintContract list
      Representation: CRepresentation option
      Sealed: bool
      InlineOpaque: bool
      MoveOnlyRoot: bool
      MustDropRoot: bool
      NoSendRoot: bool
      NoSuspendRoot: bool
      Fields: FieldContract list
      Cases: CaseContract list
      IntegerRepresentation: StableKey option }

[<RequireQualifiedAccess>]
module internal CallableShapeContract =
    /// The identity flags of a projected callable shape (StableIdentity.callableTypeIdentity).
    let identityFlags (shape: CallableShapeContract) : CallableIdentityFlags =
        { UnsafeCallerObligation = shape.UnsafeCallerObligation
          Scoped = shape.Scoped
          Escaping = shape.Escaping
          MustDrop = shape.MustDrop
          NoAlloc = shape.NoAlloc
          NonBlocking = shape.NonBlocking
          NoPanic = shape.NoPanic
          NoTrap = shape.NoTrap }

/// The ownership roots a callable type's contract implies (CE2): a `func take`
/// callable is MoveOnly, and a `must_drop` one is a MustDrop (and MoveOnly) root.
/// The import derives a callable type's roots here instead of trusting the shape,
/// and `ProjectionIndexVerify` rejects a shape whose root bits disagree.
[<RequireQualifiedAccess>]
module ProjectedCallableRoots =
    let moveOnly (shape: TypeDeclarationContract) =
        match shape.Kind with
        | CallableTypeContract callable -> callable.Invocation = Take || callable.MustDrop
        | _ -> shape.MoveOnlyRoot

    let mustDrop (shape: TypeDeclarationContract) =
        match shape.Kind with
        | CallableTypeContract callable -> callable.MustDrop
        | _ -> shape.MustDropRoot

type RelationApplicationContract =
    { Name: string
      Target: BoundaryPlace
      Source: BoundaryPlace }

type TakeFailureDispositionContract =
    | ReturnedContract
    | TransferredContract of StableKey
    | DischargedContract of StableKey
    | EnvironmentDischargedContract of StableKey
    | CommittedContract of StableKey
    | InvokedContract of StableKey
    | ReclaimedContract of StableKey

type InterfaceMethodContract =
    { MemberKey: StableKey
      DefaultImplementation: StableKey option
      Name: string
      GenericParameters: (string * StableKey) list
      Constraints: ConstraintContract list
      HasReceiver: bool
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: EffectContract
      NoPanic: bool
      NoTrap: bool
      Execution: ExecutionContract
      EntersRuntimeHost: bool
      Relations: ContentHash list
      Accesses: BoundaryAccess list
      RelationApplications: RelationApplicationContract list }

type InterfaceContract =
    { SelfTypeKey: StableKey
      DefaultNoop: bool
      GenericParameters: (string * StableKey) list
      Constraints: ConstraintContract list
      AssociatedTypes: (string * StableKey * StableKey option) list
      AssociatedConstructors: (string * StableKey * int * StableKey option) list
      AssociatedConsts: (string * StableKey * ConstantContract option) list
      AssociatedRelations: (string * ContentHash) list
      Methods: InterfaceMethodContract list }

type OpaqueAccessContract =
    { Construction: StableKey list
      Fields: (StableKey * StableKey) list
      Operations: (StableKey * StableKey * OpaqueReceiverMode * BoundaryAccessKind) list }

type FunctionContract =
    { GenericParameters: (string * StableKey) list
      GenerativeParameter: StableKey option
      Constraints: ConstraintContract list
      IsCleanup: bool
      HasReceiver: bool
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: EffectContract
      MayPanic: bool
      MayTrap: bool
      ActualExecution: ExecutionContract
      Execution: ExecutionContract
      EntersRuntimeHost: bool
      CExported: bool
      Ffi: ImportedFfiBoundary option
      UnsafeCallerObligation: bool
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      Accesses: BoundaryAccess list
      OpaqueAccess: OpaqueAccessContract option
      LockOrder: LockOrderSummary
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list
      // Whether the source states the result relations (contract state Explicit): a caller reads
      // a stated contract exactly; an inferred one may be read through its concrete types
      // (BorrowIssue.accessIssueKind, CO-R96). A generic capsule's relations are re-derived at
      // each instantiation, so its definitions carry no such bit.
      StatedRelations: bool
      // The Take retention summaries (C6 B2, CLOSEOUT-C6-RETENTION1): positions only, no semantic IDs.
      TakeRetentions: (int * TakeRetention) list }

type TypeAliasContract =
    { GenericParameters: (string * StableKey) list
      TargetTypeKey: StableKey }

type DeclarationShape =
    | TypeDeclaration of TypeDeclarationContract
    | TypeAliasDeclaration of TypeAliasContract
    | FunctionDeclaration of FunctionContract
    | InterfaceDeclaration of InterfaceContract
    | ConstantDeclaration of StableKey * ConstantContract

type DeclarationContract =
    { DeclarationKey: StableKey
      ModuleKey: StableKey
      Name: string
      ConstructorParameters: (StableKey * int) list
      ConstantParameters: (StableKey * StableKey) list
      Shape: DeclarationShape
      Relations: ContentHash list
      GenericCapsule: ContentHash option
      CodeSymbol: string option }

type AssociatedItemContract =
    | AssociatedTypeContract of StableKey
    | AssociatedConstructorContract of int * StableKey
    | AssociatedRelationContract of ContentHash
    | AssociatedConstContract of ConstantContract

type ConformanceContract =
    { ConformanceKey: StableKey
      ParentConformanceKey: StableKey option
      GenericParameters: StableKey list
      ConstructorParameters: (StableKey * int) list
      ConstantParameters: (StableKey * StableKey) list
      Constraints: ConstraintContract list
      TargetTypeKey: StableKey
      InterfaceKey: StableKey
      InterfaceArguments: StableKey list
      AssociatedItems: (string * AssociatedItemContract) list
      MemberBindings: ConformanceMemberBinding<StableKey> list }

type TypeApplicationContract =
    { TypeKey: StableKey
      TemplateKey: StableKey
      ArgumentKeys: StableKey list
      HoleIndexes: int list }

type FixedArrayContract =
    { TypeKey: StableKey
      ElementTypeKey: StableKey
      Length: ConstantExtentContract }

type RelationSummary =
    { Hash: ContentHash
      Descriptor: RelationDescriptor }

type GenericHirNode =
    { Kind: string
      NodeTypeKey: StableKey
      Keys: StableKey list
      Numbers: int64 list
      Flags: bool list
      Texts: string list
      Children: GenericHirNode list }

type GenericDefinition =
    { DefinitionKey: StableKey
      GenericParameters: StableKey list
      GenerativeParameter: StableKey option
      Constraints: ConstraintContract list
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      IsCleanup: bool
      UnsafeCallerObligation: bool
      CompilerPrimitive: CompilerPrimitive option
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      Effects: EffectContract
      MayPanic: bool
      MayTrap: bool
      ActualExecution: ExecutionContract
      Execution: ExecutionContract
      EntersRuntimeHost: bool
      Relations: ContentHash list
      Accesses: BoundaryAccess list
      OpaqueAccess: OpaqueAccessContract option
      LockOrder: LockOrderSummary
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list
      // Re-derived from the body by MirTakeRetention and reported as BKI253 when not covered.
      TakeRetentions: (int * TakeRetention) list
      Body: GenericHirNode list }

type GenericFunctionApplication =
    { ApplicationKey: StableKey
      TemplateKey: StableKey
      ArgumentKeys: StableKey list
      GenerativeDomain: StableKey option
      Concrete: bool }

type GenericCapsule =
    { Hash: ContentHash
      DefinitionKey: StableKey
      BodyKey: StableKey
      PrivateClosure: StableKey list
      RelationInputs: ContentHash list
      Cohort: string
      Definitions: GenericDefinition list
      Applications: GenericFunctionApplication list
      PrivateDeclarations: DeclarationContract list
      PrivateTypeApplications: TypeApplicationContract list
      PrivateFixedArrays: FixedArrayContract list
      PrivateConformances: ConformanceContract list }

type LayoutContract = { Size: int; Alignment: int }

type TargetOverlay =
    { Hash: ContentHash
      Triple: string
      PointerBits: int
      Layouts: (StableKey * LayoutContract) list
      AsyncAbis: (string * string) list
      AsyncAbiAnchors: string list }

type ToolingCompanion =
    { Hash: ContentHash
      Declarations: (StableKey * string) list }

type NativeCompanion =
    { Hash: ContentHash
      Requirements: StableKey list }

type ProjectionInput =
    { Package: StableKey
      Cohort: string
      // Every member module of the package after target selection, as `<package>/<module>`
      // keys, whether or not it exports anything: import paths resolve against this list.
      Modules: StableKey list
      Declarations: DeclarationContract list
      OpaqueRepresentations: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      Targets: TargetOverlay list
      Tooling: ToolingCompanion option
      Native: NativeCompanion option }

type ApiChange =
    | Added of StableKey
    | Removed of StableKey
    | Changed of StableKey * string list

type BkiError =
    | Malformed of string
    | HashMismatch of string
    | AuthenticationFailed of string
    | VerificationFailed of string
    | MissingSection of string
    | WrongTarget of string
    | WrongCohort of string

type internal BundleManifest =
    { Package: StableKey
      Cohort: string
      PublicContract: ContentHash
      Authority: ContentHash
      Sections: (string * ContentHash) list
      Signature: string }

/// The channel hashes of one produced package image, which dependent library and executable
/// keys bind (decision ECUT1). Implementation hashes the whole image except the per-process
/// signature envelope, so version 1, where every consumer binds every channel, binds all physical
/// content; a consumer that later binds fewer channels changes values, not this schema.
type InterfaceVector =
    { PublicContract: ContentHash
      Implementation: ContentHash
      Companion: ContentHash
      Tooling: ContentHash
      Codegen: ContentHash }

type ProjectionSigner =
    private
        { PrivateKey: byte array
          Authority: ContentHash }

type ProjectionTrust =
    private
        { PublicKey: byte array
          Authority: ContentHash }

// ProjectionAuthority creates paired signer/trust material from an owned RSA key;
// the embedded manifest identity never creates a trust grant.
[<RequireQualifiedAccess>]
module ProjectionAuthority =
    let private fromPrivateKey (privateKey: byte array) =
        use authority = RSA.Create()
        authority.ImportPkcs8PrivateKey(ReadOnlySpan<byte> privateKey) |> ignore
        let publicKey = authority.ExportSubjectPublicKeyInfo()
        let identity = ContentHash.ofBytes publicKey

        { PrivateKey = privateKey
          Authority = identity },
        { PublicKey = publicKey
          Authority = identity }

    let createEphemeral () =
        use authority = RSA.Create(2048)
        fromPrivateKey (authority.ExportPkcs8PrivateKey())
