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
    let current = "buk-0.1|projection-17|generic-ir-8|relation-2|async-abi-1"

type StableKey = private StableKey of string

// StableKey validates finite canonical identity spelling before exposing its value.
[<RequireQualifiedAccess>]
module StableKey =
    let private pattern =
        Regex("^[A-Za-z][A-Za-z0-9_]*(?:[./-][A-Za-z0-9_]+)*$", RegexOptions.CultureInvariant)

    let create value =
        if
            not (String.IsNullOrWhiteSpace value)
            && value.Length <= 240
            && pattern.IsMatch value
        then
            Ok(StableKey value)
        else
            Error $"BKI101 invalid stable key '{value}'"

    let value (StableKey value) = value

    // A key is read by position, never by searching its text for a keyword. Its grammar is a
    // root, then (for a package root) a module segment, then (kind, name) steps, and at most one
    // trailing leaf such as `Self`: `<package>/<module>/<kind>/<name>(/<kind>/<name>)*[/<leaf>]`,
    // or `buk.<namespace>/<kind>/<name>...` for a compiler-owned root. Only kind positions are
    // compared with kind words, so a package, module, declaration or member may be named like any
    // kind (`member`, `type`, `field`, ...).
    let private segments key = (value key).Split('/')

    // The segment index of the first step's kind.
    let private firstStep (segments: string array) =
        if segments[0].StartsWith("buk.", StringComparison.Ordinal) then
            1
        else
            2

    // The key's steps in order: (index of the kind segment, kind, name).
    let private steps key =
        let parts = segments key
        let start = firstStep parts

        [ for index in start..2 .. parts.Length - 2 -> index, parts[index], parts[index + 1] ]

    let private prefix key (index: int) =
        create (String.Join('/', segments key, 0, index)) |> Result.toOption

    // A step, as (owner key before it, kind, the path after the kind).
    let private stepAt key (index: int, kind: string, _: string) =
        let parts = segments key

        prefix key index
        |> Option.map (fun owner -> owner, kind, String.Join('/', parts, index + 1, parts.Length - index - 1))

    /// The last step whose kind is one of `kinds`: its owner key, kind and the path after it.
    let lastStep (kinds: string list) key =
        steps key
        |> List.filter (fun (_, kind, _) -> List.contains kind kinds)
        |> List.tryLast
        |> Option.bind (stepAt key)

    /// The first step whose kind is one of `kinds` (its owner is the shortest such prefix).
    let firstStepOf (kinds: string list) key =
        steps key
        |> List.tryFind (fun (_, kind, _) -> List.contains kind kinds)
        |> Option.bind (stepAt key)

    /// The owner and name of a member key: its last step, read by step parity from the root and
    /// module, is `member/<name>` and no leaf follows it.
    let memberOf key =
        let parts = segments key

        match steps key |> List.tryLast with
        | Some(index, "member", name) when index + 2 = parts.Length ->
            prefix key index |> Option.map (fun owner -> owner, name)
        | _ -> None

    let private declarationKinds =
        [| "type"; "function"; "interface"; "const"; "alias"; "conformance"; "ffi" |]

    let private segmentIs (text: string) start length (candidate: string) =
        candidate.Length = length
        && String.CompareOrdinal(text, start, candidate, 0, length) = 0

    /// True when a package-rooted key is a declaration key of the grammar:
    /// `<package>/<module>/<kind>/<name>` for a type, function, interface, constant (`const`),
    /// alias, conformance or foreign function (`ffi`), then only `member/<name>` or
    /// `default/<name>` steps, and no leaf. A compiler-owned `buk.*` identity (a structural type
    /// or application and its members) has its own compiler-produced spelling and is not a
    /// package declaration key. Verification reads every declaration key, so this scans the text
    /// in place instead of splitting it.
    let isDeclarationKey key =
        let text = value key

        if text.StartsWith("buk.", StringComparison.Ordinal) then
            true
        else
            // Segment `index` (0-based) spans [start, finish); kinds sit at even indexes >= 2.
            let mutable valid = true
            let mutable index = 0
            let mutable start = 0

            while valid && start <= text.Length do
                let slash = text.IndexOf('/', start)
                let finish = if slash < 0 then text.Length else slash
                let length = finish - start

                if index = 2 then
                    let mutable kind = 0
                    valid <- false

                    while not valid && kind < declarationKinds.Length do
                        valid <- segmentIs text start length declarationKinds[kind]
                        kind <- kind + 1
                elif index > 2 && index % 2 = 0 then
                    valid <- segmentIs text start length "member" || segmentIs text start length "default"

                index <- index + 1
                start <- finish + 1

            valid && index >= 4 && index % 2 = 0

    /// True when the key names a member of a type, interface or conformance.
    let isMember key = (memberOf key).IsSome

    /// True when one of the key's steps has kind `kind`.
    let hasStep kind key =
        steps key |> List.exists (fun (_, stepKind, _) -> stepKind = kind)

    /// The owner of a key that ends in the trailing leaf `name` (for example `<owner>/Self`).
    let ownerOfLeaf name key =
        let parts = segments key
        let start = firstStep parts

        if
            parts.Length > start
            && (parts.Length - start) % 2 = 1
            && parts[parts.Length - 1] = name
        then
            prefix key (parts.Length - 1)
        else
            None

    /// The key's root: its package name, or None for a compiler-owned `buk.*` root.
    let package key =
        let root = (segments key)[0]

        if root.StartsWith("buk.", StringComparison.Ordinal) then
            None
        else
            Some root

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

type TypeKindContract =
    | ScalarConstantArgumentContract of ScalarConstantTermContract
    | StructContract
    | ViewStructContract
    | EnumContract
    | FlagsEnumContract
    | UnionContract
    | TupleContract of StableKey list
    | OpaqueContract of StableKey
    | OpaqueInlineContract
    | CFunctionPointerContract of CCallingConvention * StableKey list * StableKey
    | CallableTypeContract of
        bool *
        bool *
        bool *
        bool *
        bool *
        bool *
        bool *
        PassingMode *
        PassingMode list *
        StableKey list *
        StableKey *
        StableKey option *
        ExecutionContract *
        EffectContract *
        ContentHash list *
        BoundaryAccess list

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
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list }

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
