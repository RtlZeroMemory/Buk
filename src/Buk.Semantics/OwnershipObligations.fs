// What this file is:
// Ownership shapes and the OwnershipObligations analysis module.
// What it does:
// Classifies cleanup/copy obligations and resolves Take-failure disposition dependencies,
// and finds the obligation roots that recursive storage may not reach (RS2).
// Why and how:
// Each graph walk owns its temporary tables. Capacity exhaustion gives conservative
// answers rather than granting Copy, no-op disposal or a proven failure disposition.

namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type OwnershipObligation =
    | NoDispositionObligation
    | CleanupObligation
    | StorageReclaimObligation
    | NestedObligation of OwnershipObligation list
    | UnknownObligation

type DispositionCopyShape<'typeId> =
    | DispositionAggregate of moveOnlyRoot: bool * mustDropRoot: bool * members: 'typeId list
    | DispositionStorageOwner
    | DispositionFixedArray of length: uint64 * elementType: 'typeId

type CleanupShape<'typeId> =
    | CleanupAggregate of mustDropRoot: bool * members: 'typeId list
    | CleanupFixedArray of length: uint64 * elementType: 'typeId

/// What a MustDrop query answers for a type with no shape (a type parameter, a missing
/// definition): unknown is never silently proven absence (BA4), so each caller names it.
type UnknownCleanup =
    | UnknownRequiresCleanup
    | UnknownHasNoCleanup

/// The ownership class of a builtin identity: the one builtin ownership table (BA4).
[<RequireQualifiedAccess>]
type BuiltinOwnership =
    /// Integers, bool, Rune, Unit, StringView, AllocError and the C scalars: Copy.
    | CopyScalar
    /// View, Span and the read, mutable and nullable raw pointers: Copy.
    | CopyView
    /// MutView and MutableSpan (OD2b): MoveOnly, never Copy.
    | WriteToken
    /// Atomic, Out, OutPtr and Uninit: MoveOnly.
    | MoveOnlyValue
    /// Box, List and OwnedArray: storage owners with StorageReclaim, never Copy.
    | StorageOwner
    /// The Allocator protocol value: an erased interface, never Copy, no obligation.
    | ErasedInterface
    /// Shared and Weak: MoveOnly MustDrop ownership claims.
    | SharedClaim
    /// SmallList: inline value storage, Copy exactly when its payload is Copy; its root is
    /// MoveOnly for the Take-self cleanup invocation.
    | InlineCollection
    /// The SmallList consuming iterator: MoveOnly, cleanup through its representation.
    | InlineIterator

/// A type kind as the ownership predicates see it; each layer's catalog has one adapter
/// onto it (TypeDefinitions, HirTypeDefinition, MirFacts, the projection index).
type OwnershipRepresentation<'typeId> =
    /// A builtin application with its type arguments (SmallList: its payload only).
    | BuiltinRepresentation of BuiltinTypeIdentity * payload: 'typeId list
    /// An erased interface value.
    | ErasedRepresentation
    /// A representation-hidden opaque type whose representation is stored out of line.
    | OpaqueRepresentation of representation: 'typeId
    /// A declared or structural type: its stored fields and case fields are its members.
    | DeclaredRepresentation

/// An obligation root that recursive storage may not reach (RS2, fail closed).
[<RequireQualifiedAccess>]
type RecursiveObligationRoot =
    /// A `@must_drop` type, or one that owns an exact `@cleanup` target.
    | MustDrop
    /// A `Shared` or `Weak` claim: its release is a reference-count transition.
    | Claim
    /// An erased interface owner, whose reclaim runs a stored discharge thunk.
    | ErasedInterface
    /// A missing definition or an exhausted walk.
    | Unproven

/// One member step of a path to an obligation root: the member's label and its type.
type RecursiveObligationStep = { Member: string; Type: TypeId }

[<RequireQualifiedAccess>]
module OwnershipObligations =
    let private maxNodes = 16384
    let private maxEdges = 65536

    /// The one builtin ownership table: exhaustive, so a new builtin needs a decision.
    let builtinOwnership identity =
        match identity with
        | BuiltinTypeIdentity.I8
        | BuiltinTypeIdentity.I16
        | BuiltinTypeIdentity.I32
        | BuiltinTypeIdentity.I64
        | BuiltinTypeIdentity.ISize
        | BuiltinTypeIdentity.U8
        | BuiltinTypeIdentity.U16
        | BuiltinTypeIdentity.U32
        | BuiltinTypeIdentity.U64
        | BuiltinTypeIdentity.USize
        | BuiltinTypeIdentity.F32
        | BuiltinTypeIdentity.F64
        | BuiltinTypeIdentity.Bool
        | BuiltinTypeIdentity.Rune
        | BuiltinTypeIdentity.Unit
        | BuiltinTypeIdentity.StringView
        | BuiltinTypeIdentity.AllocError
        | BuiltinTypeIdentity.CVoid
        | BuiltinTypeIdentity.CChar
        | BuiltinTypeIdentity.CSChar
        | BuiltinTypeIdentity.CUChar
        | BuiltinTypeIdentity.CShort
        | BuiltinTypeIdentity.CUShort
        | BuiltinTypeIdentity.CInt
        | BuiltinTypeIdentity.CUInt
        | BuiltinTypeIdentity.CLong
        | BuiltinTypeIdentity.CULong
        | BuiltinTypeIdentity.CLongLong
        | BuiltinTypeIdentity.CULongLong
        | BuiltinTypeIdentity.CSize
        | BuiltinTypeIdentity.CSSize
        | BuiltinTypeIdentity.CFloat
        | BuiltinTypeIdentity.CDouble
        | BuiltinTypeIdentity.CWChar
        | BuiltinTypeIdentity.CBool -> BuiltinOwnership.CopyScalar
        | BuiltinTypeIdentity.View
        | BuiltinTypeIdentity.Span
        | BuiltinTypeIdentity.Ptr
        | BuiltinTypeIdentity.MutPtr
        | BuiltinTypeIdentity.NullablePtr
        | BuiltinTypeIdentity.NullableMutPtr -> BuiltinOwnership.CopyView
        | BuiltinTypeIdentity.MutView
        | BuiltinTypeIdentity.MutableSpan -> BuiltinOwnership.WriteToken
        | BuiltinTypeIdentity.Atomic
        | BuiltinTypeIdentity.Out
        | BuiltinTypeIdentity.OutPtr
        | BuiltinTypeIdentity.Uninit -> BuiltinOwnership.MoveOnlyValue
        | BuiltinTypeIdentity.Box
        | BuiltinTypeIdentity.List
        | BuiltinTypeIdentity.OwnedArray -> BuiltinOwnership.StorageOwner
        | BuiltinTypeIdentity.Allocator -> BuiltinOwnership.ErasedInterface
        | BuiltinTypeIdentity.Shared
        | BuiltinTypeIdentity.Weak -> BuiltinOwnership.SharedClaim
        | BuiltinTypeIdentity.SmallList -> BuiltinOwnership.InlineCollection
        | BuiltinTypeIdentity.SmallListIterator -> BuiltinOwnership.InlineIterator

    /// A builtin storage owner (Box, List, OwnedArray), not every allocation-backed claim.
    /// The storage-owner roots (storageOwnerRoot) add the unmarked `func take` callable.
    let builtinStorageOwner representation =
        match representation with
        | BuiltinRepresentation(identity, _) -> builtinOwnership identity = BuiltinOwnership.StorageOwner
        | DeclaredRepresentation
        | OpaqueRepresentation _
        | ErasedRepresentation -> false

    /// Whether a builtin application's root is MoveOnly: the representation tables' flag.
    let builtinMoveOnlyRoot identity =
        match builtinOwnership identity with
        | BuiltinOwnership.CopyScalar
        | BuiltinOwnership.CopyView
        | BuiltinOwnership.ErasedInterface -> false
        | BuiltinOwnership.WriteToken
        | BuiltinOwnership.MoveOnlyValue
        | BuiltinOwnership.StorageOwner
        | BuiltinOwnership.SharedClaim
        | BuiltinOwnership.InlineCollection
        | BuiltinOwnership.InlineIterator -> true

    /// Whether a builtin application's root is MustDrop: only the Shared and Weak claims.
    let builtinMustDropRoot identity =
        builtinOwnership identity = BuiltinOwnership.SharedClaim

    /// The builtin identity of a raw pointer kind.
    let pointerIdentity kind =
        match kind with
        | ReadPointer -> BuiltinTypeIdentity.Ptr
        | MutablePointer -> BuiltinTypeIdentity.MutPtr
        | NullableReadPointer -> BuiltinTypeIdentity.NullablePtr
        | NullableMutablePointer -> BuiltinTypeIdentity.NullableMutPtr
        | OutValue -> BuiltinTypeIdentity.Out
        | OutPointer -> BuiltinTypeIdentity.OutPtr
        | Uninitialized -> BuiltinTypeIdentity.Uninit

    /// A builtin Copy scalar of this context: the table's CopyScalar identities.
    let isCopyScalar (builtins: BuiltinTypes) typeId =
        BuiltinTypes.tryIdentity builtins typeId
        |> Option.exists (fun identity -> builtinOwnership identity = BuiltinOwnership.CopyScalar)

    /// A builtin Copy scalar named by its stable key (the projection catalog).
    let isCopyScalarKey key =
        BuiltinTypeIdentity.tryParseStableKey key
        |> Option.exists (fun identity -> builtinOwnership identity = BuiltinOwnership.CopyScalar)

    /// Whether a value of one type can carry write authority into storage it does not own
    /// (carriesWriteAuthority): it is such a root, or it may hold one through these members.
    type WriteAuthorityShape<'typeId> =
        | WriteAuthorityRoot
        | WriteAuthorityMembers of 'typeId list

    // The builtins that write into storage they do not own.
    let private writeAuthorityIdentities =
        set
            [ BuiltinTypeIdentity.MutView
              BuiltinTypeIdentity.MutableSpan
              BuiltinTypeIdentity.Out
              BuiltinTypeIdentity.OutPtr
              BuiltinTypeIdentity.MutPtr
              BuiltinTypeIdentity.NullableMutPtr ]

    /// The write-authority shape of a representation (BP-R61 retention): a mutable view, span,
    /// out slot or mutable pointer is a root; a callable (whose environment may capture one) and
    /// an erased value are assumed to be; an allocator, a scalar and a read-only view hold none;
    /// any other value may hold one through its members or payloads.
    let writeAuthorityShape callable (storedMembers: 'typeId list) representation =
        if callable then
            WriteAuthorityRoot
        else
            match representation with
            | BuiltinRepresentation(identity, payload) ->
                if writeAuthorityIdentities.Contains identity then
                    WriteAuthorityRoot
                elif identity = BuiltinTypeIdentity.Allocator then
                    WriteAuthorityMembers []
                else
                    match builtinOwnership identity with
                    | BuiltinOwnership.CopyScalar
                    | BuiltinOwnership.CopyView -> WriteAuthorityMembers []
                    | BuiltinOwnership.ErasedInterface -> WriteAuthorityRoot
                    | BuiltinOwnership.WriteToken
                    | BuiltinOwnership.MoveOnlyValue
                    | BuiltinOwnership.StorageOwner
                    | BuiltinOwnership.SharedClaim
                    | BuiltinOwnership.InlineCollection
                    | BuiltinOwnership.InlineIterator -> WriteAuthorityMembers payload
            | ErasedRepresentation -> WriteAuthorityRoot
            | OpaqueRepresentation representation -> WriteAuthorityMembers [ representation ]
            | DeclaredRepresentation -> WriteAuthorityMembers storedMembers

    /// Whether a value of `root` can carry write authority into storage it does not own, so a
    /// callee receiving it beside a taken owner may store the owner there (BP-R61: a MutView,
    /// MutableSpan or an aggregate holding one, passed by Look or Take). A type without a shape
    /// (a generic parameter, an unknown type) is assumed to carry one. The binder, HIR and MIR
    /// retention rules read this one walk (FunctionSummaries, HirCallContracts, MirCallContracts).
    let carriesWriteAuthority isCopyScalar (tryShape: 'typeId -> WriteAuthorityShape<'typeId> option) (root: 'typeId) =
        let visited = HashSet<'typeId>()
        let pending = Stack<'typeId>()
        pending.Push root
        let mutable found = false

        while not found && pending.Count > 0 do
            let typeId = pending.Pop()

            if visited.Add typeId && not (isCopyScalar typeId) then
                match tryShape typeId with
                | Some(WriteAuthorityMembers members) -> members |> List.iter pending.Push
                | Some WriteAuthorityRoot
                | None -> found <- true

        found

    /// The Copy shape of a representation. Declared types use their root flags and
    /// stored members; builtins use the table, whatever flags their definition carries.
    let copyShape moveOnlyRoot mustDropRoot (storedMembers: 'typeId list) representation =
        match representation with
        | BuiltinRepresentation(identity, payload) ->
            match builtinOwnership identity with
            | BuiltinOwnership.CopyScalar
            | BuiltinOwnership.CopyView -> DispositionAggregate(false, false, [])
            | BuiltinOwnership.StorageOwner
            | BuiltinOwnership.ErasedInterface -> DispositionStorageOwner
            | BuiltinOwnership.WriteToken
            | BuiltinOwnership.MoveOnlyValue
            | BuiltinOwnership.InlineIterator -> DispositionAggregate(true, false, [])
            | BuiltinOwnership.SharedClaim -> DispositionAggregate(true, true, [])
            | BuiltinOwnership.InlineCollection -> DispositionAggregate(false, false, payload)
        | ErasedRepresentation -> DispositionStorageOwner
        | OpaqueRepresentation representation -> DispositionAggregate(moveOnlyRoot, mustDropRoot, [ representation ])
        | DeclaredRepresentation -> DispositionAggregate(moveOnlyRoot, mustDropRoot, storedMembers)

    /// A root whose declared/builtin flags already rule out Copy, independently
    /// of substitution in its members. Unknown/member-dependent roots may still
    /// need a deferred Copy observation; known MoveOnly/storage roots never do.
    let hasNonCopyRoot tryShape typeId =
        match tryShape typeId with
        | Some(DispositionAggregate(true, _, _))
        | Some(DispositionAggregate(_, true, _))
        | Some DispositionStorageOwner -> true
        | Some(DispositionAggregate(false, false, _))
        | Some(DispositionFixedArray _)
        | None -> false

    /// The cleanup (MustDrop) shape of a representation: every owning container
    /// (collections, the inline iterator and the storage owners Box, List and
    /// OwnedArray) carries its payload's obligation, so a Box of a MustDrop payload is
    /// MustDrop exactly as the payload is; views and pointers carry none; Shared and
    /// Weak are MustDrop roots. StorageReclaim is a separate question.
    let cleanupShape mustDropRoot (storedMembers: 'typeId list) representation =
        match representation with
        | BuiltinRepresentation(identity, payload) ->
            match builtinOwnership identity with
            | BuiltinOwnership.InlineCollection
            | BuiltinOwnership.InlineIterator
            | BuiltinOwnership.StorageOwner -> CleanupAggregate(false, payload)
            | BuiltinOwnership.SharedClaim -> CleanupAggregate(true, [])
            | BuiltinOwnership.CopyScalar
            | BuiltinOwnership.CopyView
            | BuiltinOwnership.WriteToken
            | BuiltinOwnership.MoveOnlyValue
            | BuiltinOwnership.ErasedInterface -> CleanupAggregate(false, [])
        | ErasedRepresentation -> CleanupAggregate(mustDropRoot, storedMembers)
        | OpaqueRepresentation representation -> CleanupAggregate(mustDropRoot, representation :: storedMembers)
        | DeclaredRepresentation -> CleanupAggregate(mustDropRoot, storedMembers)

    /// The shape of a type parameter that `requires T: MustDrop` permits to carry a cleanup
    /// obligation (decision BF-G3): inside its template it is a MustDrop root whose cleanup is
    /// unknown, so the template disposes of it explicitly or passes it on.
    let mustDropParameterShape<'typeId> : CleanupShape<'typeId> =
        CleanupAggregate(true, [])

    /// The shape of a type parameter outside every MustDrop scope (decision BF-G3): its
    /// arguments carry no cleanup obligation, so it carries none, whatever an instance owns.
    let unboundedParameterShape<'typeId> : CleanupShape<'typeId> =
        CleanupAggregate(false, [])

    /// The MustDrop shape of a container whose discharge policy disposes of each remaining
    /// item at instantiation (a `List` of a MustDrop-scope payload, decision BF-G3 ruling A):
    /// no MustDrop owner in the template.
    let policyDischargedShape<'typeId> : CleanupShape<'typeId> =
        CleanupAggregate(false, [])

    /// Whether a value of this type is itself an owned value whose retiring take
    /// transfers ownership (the SEM173 transfer-before-exit question, CO-R162): a
    /// declared, erased, opaque or move-only value and every storage or claim owner
    /// count; a scalar, a view and a write token are descriptors over another
    /// owner's storage and do not. Distinct from owned disposition below: a plain
    /// struct needs no disposal, but taking it still retires its local.
    let ownedValueShape mustDropRoot (storedMembers: 'typeId list) representation =
        match representation with
        | BuiltinRepresentation(identity, _) ->
            match builtinOwnership identity with
            | BuiltinOwnership.CopyScalar
            | BuiltinOwnership.CopyView
            | BuiltinOwnership.WriteToken -> CleanupAggregate(mustDropRoot, [])
            | BuiltinOwnership.InlineCollection
            | BuiltinOwnership.InlineIterator
            | BuiltinOwnership.StorageOwner
            | BuiltinOwnership.SharedClaim
            | BuiltinOwnership.MoveOnlyValue
            | BuiltinOwnership.ErasedInterface -> CleanupAggregate(true, [])
        | ErasedRepresentation -> CleanupAggregate(true, storedMembers)
        | OpaqueRepresentation representation -> CleanupAggregate(true, representation :: storedMembers)
        | DeclaredRepresentation -> CleanupAggregate(true, storedMembers)

    /// Owned disposition, a distinct question from MustDrop: a storage owner (Box, List,
    /// OwnedArray) also needs disposal, by StorageReclaim.
    let ownedDispositionShape mustDropRoot (storedMembers: 'typeId list) representation =
        match representation with
        | BuiltinRepresentation(identity, _) when builtinOwnership identity = BuiltinOwnership.StorageOwner ->
            CleanupAggregate(true, [])
        | BuiltinRepresentation _
        | ErasedRepresentation
        | OpaqueRepresentation _
        | DeclaredRepresentation -> cleanupShape mustDropRoot storedMembers representation

    /// The fixed-array rule: `[T; 0]` holds no element, so it is Copy and carries no
    /// obligation whatever T is; a positive or dependent length carries its element's.
    let fixedArrayCopyShape extent (elementType: 'typeId) =
        match extent with
        | KnownExtent length -> DispositionFixedArray(length, elementType)
        | DependentExtent _ -> DispositionAggregate(false, false, [ elementType ])

    let fixedArrayCleanupShape extent (elementType: 'typeId) =
        match extent with
        | KnownExtent length -> CleanupFixedArray(length, elementType)
        | DependentExtent _ -> CleanupAggregate(false, [ elementType ])

    /// The binder catalog's adapter (BA4): a SemanticTypeKind as an ownership representation.
    /// HirTypeDefinition.ownershipRepresentation and MirFacts.ownershipRepresentation are its
    /// twins over the HIR and MIR kinds; OwnershipAgreementTests checks all three agree.
    let semanticRepresentation kind inlineOpaque =
        match kind with
        | StructType
        | ViewStructType
        | EnumType
        | FlagsEnumType
        | UnionType
        | FailureSetType _
        | TupleType _
        | CallableType _
        | CFunctionPointerType _ -> DeclaredRepresentation
        | OpaqueType _ when inlineOpaque -> DeclaredRepresentation
        | OpaqueType representation -> OpaqueRepresentation representation
        | ErasedInterfaceType _ -> ErasedRepresentation
        | BoxType payload -> BuiltinRepresentation(BuiltinTypeIdentity.Box, [ payload ])
        | ViewType payload -> BuiltinRepresentation(BuiltinTypeIdentity.View, [ payload ])
        | MutViewType payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutView, [ payload ])
        | SpanType payload -> BuiltinRepresentation(BuiltinTypeIdentity.Span, [ payload ])
        | MutableSpanType payload -> BuiltinRepresentation(BuiltinTypeIdentity.MutableSpan, [ payload ])
        | ListType payload -> BuiltinRepresentation(BuiltinTypeIdentity.List, [ payload ])
        | SmallListType(payload, _, _) -> BuiltinRepresentation(BuiltinTypeIdentity.SmallList, [ payload ])
        | SmallListIteratorType representation ->
            BuiltinRepresentation(BuiltinTypeIdentity.SmallListIterator, [ representation ])
        | OwnedArrayType payload -> BuiltinRepresentation(BuiltinTypeIdentity.OwnedArray, [ payload ])
        | SharedType payload -> BuiltinRepresentation(BuiltinTypeIdentity.Shared, [ payload ])
        | WeakType payload -> BuiltinRepresentation(BuiltinTypeIdentity.Weak, [ payload ])
        | AtomicType payload -> BuiltinRepresentation(BuiltinTypeIdentity.Atomic, [ payload ])
        | RawPointerType(pointer, payload) -> BuiltinRepresentation(pointerIdentity pointer, [ payload ])

    let private semanticStoredMembers (definition: SemanticTypeDefinition) =
        definition.Fields @ (definition.Cases |> List.collect _.Fields)
        |> List.map _.Type

    /// The Copy shape of a binder definition.
    let semanticCopyShape (definition: SemanticTypeDefinition) =
        semanticRepresentation definition.Kind definition.InlineOpaque
        |> copyShape definition.MoveOnlyRoot definition.MustDropRoot (semanticStoredMembers definition)

    /// The write-authority shape of a binder definition (carriesWriteAuthority).
    let semanticWriteAuthorityShape (definition: SemanticTypeDefinition) =
        semanticRepresentation definition.Kind definition.InlineOpaque
        |> writeAuthorityShape definition.Kind.IsCallableType (semanticStoredMembers definition)

    /// The cleanup shape of a binder definition.
    let semanticCleanupShape (definition: SemanticTypeDefinition) =
        semanticRepresentation definition.Kind definition.InlineOpaque
        |> cleanupShape definition.MustDropRoot (semanticStoredMembers definition)

    /// The owned-value shape of a binder definition (ownedValueShape).
    let semanticOwnedValueShape (definition: SemanticTypeDefinition) =
        semanticRepresentation definition.Kind definition.InlineOpaque
        |> ownedValueShape definition.MustDropRoot (semanticStoredMembers definition)

    /// The owned-disposition shape of a binder definition.
    let semanticOwnedDispositionShape (definition: SemanticTypeDefinition) =
        semanticRepresentation definition.Kind definition.InlineOpaque
        |> ownedDispositionShape definition.MustDropRoot (semanticStoredMembers definition)

    /// The empty-case update exception (C10, R2-5): a field whose type is a union that is
    /// neither a DECLARED MoveOnly nor a DECLARED MustDrop root, with a fieldless case, may be
    /// overwritten where current flow evidence proves it holds a fieldless case. The roots are
    /// the declared attributes, never a closure over members: an empty case owns nothing,
    /// whatever its siblings hold. This is the one derivation. The binder asks it through
    /// semanticEmptyCaseUpdateEligible, HIR lowering records its answer as the
    /// HirTypeDefinition.EmptyCaseUpdateEligible fact (MIR copies it), and the HIR and MIR
    /// verifiers read that fact and check it with emptyCaseUpdateFactAdmissible (HIR012,
    /// MIR019). Each still requires its own empty-case evidence at the update (SEM203,
    /// HIR044, MIR057).
    let emptyCaseUpdateEligible isUnion declaredMoveOnlyRoot declaredMustDropRoot hasFieldlessCase =
        isUnion
        && not declaredMoveOnlyRoot
        && not declaredMustDropRoot
        && hasFieldlessCase

    /// Whether a recorded EmptyCaseUpdateEligible fact can be emptyCaseUpdateEligible's answer
    /// for a definition whose MoveOnlyRoot may already be closed over members (verified HIR
    /// and MIR carry the closure). The closure only adds MoveOnly roots, so a definition that
    /// is not MoveOnly here has the declared answer exactly, and an eligible one must be a
    /// union with a fieldless case and no MustDrop root. Over declared roots (freshly lowered
    /// HIR) this is equality with the rule.
    let emptyCaseUpdateFactAdmissible fact isUnion moveOnlyRoot mustDropRoot hasFieldlessCase =
        if fact then
            emptyCaseUpdateEligible isUnion false mustDropRoot hasFieldlessCase
        else
            not (emptyCaseUpdateEligible isUnion moveOnlyRoot mustDropRoot hasFieldlessCase)

    /// The binder catalog's adapter onto emptyCaseUpdateEligible.
    let semanticEmptyCaseUpdateEligible (definition: SemanticTypeDefinition) =
        emptyCaseUpdateEligible
            (definition.Kind = UnionType)
            definition.MoveOnlyRoot
            definition.MustDropRoot
            (definition.Cases |> List.exists (fun case -> case.Fields.IsEmpty))

    /// The complement rule of empty-case evidence (EMPTY-CASE-EVIDENCE-001), shared by the
    /// three derivations that apply it independently: the binder's SEM203
    /// (BoundFlow.unprovenEmptyCaseUpdates), HIR044
    /// (HirOwnershipVerification.verifyEmptyCaseUpdatesWithFacts) and MIR057's CFG facts
    /// (MirFlowVerification). The false edge of a test that excludes one case of a two-case
    /// union (an irrefutable payload, so failing it means the other case) proves the other
    /// case. A union with more cases proves nothing from one exclusion.
    let emptyCaseComplement (cases: CaseId list) (excluded: CaseId) =
        match cases with
        | [ first; second ] when first = excluded -> Some second
        | [ first; second ] when second = excluded -> Some first
        | _ -> None

    /// The facts of the paths that continue, joined (each keeps what every path knows); None
    /// when no path continues.
    let emptyCaseJoin (paths: Set<'fact> option list) =
        match List.choose id paths with
        | [] -> None
        | first :: rest -> Some(List.fold Set.intersect first rest)

    /// A match's facts after its arms (EMPTY-CASE-EVIDENCE-001): each arm starts from the facts
    /// after the subject, never from another arm's (FR1 C10), refined by the earlier guards'
    /// false edges (an arm is reached when an earlier pattern fails or its guard is false), and
    /// its value from its own guard's true edge. `refine truth facts guard` is the twin's
    /// condition refinement, `effects` its value walk and `stops` its divergence test.
    let emptyCaseArms refine effects stops (subject: Set<'fact>) (arms: ('condition option * 'value) list) =
        arms
        |> List.mapFold
            (fun start (condition, value) ->
                let guarded, next =
                    match condition with
                    | Some condition -> refine true start condition, Set.intersect start (refine false start condition)
                    | None -> start, start

                let reached = effects guarded value
                (if stops value then None else Some reached), next)
            subject
        |> fst
        |> emptyCaseJoin
        |> Option.defaultValue Set.empty

    /// The `break` and `continue` facts of the loops enclosing a point, innermost first, and
    /// the scope exit actions registered so far. A `defer` or a `use` registers an action that
    /// runs when its scope ends: at the scope's end, and at a `break` or `continue` that leaves
    /// it. Such an action can store into, move or change any root it reaches (a deferred
    /// `Fill(change b)`), so no fact survives an exit that runs one (EMPTY-CASE-EVIDENCE-001,
    /// review F1): a scope that registered an action ends with no facts, and a `break` or
    /// `continue` past an action registered inside its loop carries none.
    type EmptyCaseLoopFrames<'fact when 'fact: comparison>() =
        let frames = Stack<ResizeArray<Set<'fact>> * ResizeArray<Set<'fact>> * int>()
        let mutable exitActions = 0

        // The facts a jump carries: none when it leaves an action registered inside the loop.
        let jumped facts =
            let _, _, entered = frames.Peek()
            if exitActions > entered then Set.empty else facts

        member _.Break facts =
            if frames.Count > 0 then
                let breaks, _, _ = frames.Peek()
                breaks.Add(jumped facts)

        member _.Continue facts =
            if frames.Count > 0 then
                let _, continues, _ = frames.Peek()
                continues.Add(jumped facts)

        /// A `defer` or `use` registers an action that runs at its scope's exits.
        member _.RegisterExitAction() = exitActions <- exitActions + 1

        /// Runs one scope (a block, a branch, a value block or a loop body). When the scope
        /// registered an exit action, `emptied` clears the facts it ends with.
        member _.Scope(run: unit -> 'result, emptied: 'result -> 'result) =
            let mark = exitActions
            let ended = run ()
            let registered = exitActions > mark
            exitActions <- mark
            if registered then emptied ended else ended

        /// A statement scope (Scope): no facts after it when it registered an exit action.
        member this.ScopeFacts(run: unit -> Set<'fact> option) =
            this.Scope(run, Option.map (fun _ -> Set.empty))

        /// A value block (Scope): no facts after it when it registered an exit action.
        member this.ScopeValue(run: unit -> Set<'fact>) = this.Scope(run, fun _ -> Set.empty)

        /// A statement scope whose walk can fail (Scope).
        member this.ScopeOutcome(run: unit -> Result<Set<'fact> option, 'error>) =
            this.Scope(run, Result.map (Option.map (fun _ -> Set.empty)))

        /// One pass of a loop body from `start`, the body being one scope: its back-edge facts
        /// (the end and each `continue`) and its `break` facts.
        member this.Pass (run: Set<'fact> -> Set<'fact> option) start =
            let breaks = ResizeArray()
            let continues = ResizeArray()
            frames.Push((breaks, continues, exitActions))
            let ended = this.ScopeFacts(fun () -> run start)
            frames.Pop() |> ignore
            Option.toList ended @ List.ofSeq continues, List.ofSeq breaks

    /// A loop's facts after it (EMPTY-CASE-EVIDENCE-001). The head keeps what every back edge
    /// keeps: passes from the entry facts shrink them until a pass keeps them all (at most one
    /// pass per entry fact). `restart` runs before each pass (a twin discards the previous pass's
    /// findings there), `enter` refines the head into the body (a `while` condition's true
    /// edge), and `leave` gives the head's exit facts (its false edge; None for `loop`). The
    /// last pass is the one from the head, so its findings and `break` facts are the loop's;
    /// after the loop are the facts every exit keeps (a `loop` with no `break`, none).
    let emptyCaseLoop
        (frames: EmptyCaseLoopFrames<'fact>)
        restart
        (enter: Set<'fact> -> Set<'fact>)
        (leave: Set<'fact> -> Set<'fact> option)
        (run: Set<'fact> -> Set<'fact> option)
        (entry: Set<'fact>)
        =
        let exits = ref []

        let rec fixpoint head =
            restart ()
            let backEdges, breaks = frames.Pass run (enter head)
            exits.Value <- breaks
            let next = backEdges |> List.fold Set.intersect head
            if next = head then head else fixpoint next

        let head = fixpoint entry

        emptyCaseJoin (leave head :: List.map Some exits.Value)
        |> Option.defaultValue Set.empty

    /// The storage-owner root rule (CE1): a builtin storage owner (Box, List, OwnedArray) or
    /// an unmarked `func take` callable, whose obligation-free environment its death reclaims.
    /// MirStorageOwners.isRoot is its MIR twin and the binder's statement-discard rule (K58)
    /// asks it through semanticStorageOwnerRoot; OwnershipAgreementTests checks they agree.
    let storageOwnerRoot (callable: CallableContract option) representation =
        match callable with
        | Some contract -> CallableContract.storageRoot contract
        | None -> builtinStorageOwner representation

    /// The binder catalog's adapter onto storageOwnerRoot.
    let semanticStorageOwnerRoot (definition: SemanticTypeDefinition) =
        let callable =
            match definition.Kind with
            | CallableType contract -> Some contract
            | _ -> None

        semanticRepresentation definition.Kind definition.InlineOpaque
        |> storageOwnerRoot callable

    // Test exits against ownership accumulated from earlier values. A value that first
    // transfers ownership and may exit does not count as an exit after that transfer.
    let transferPrecedesExit owns mayExit values =
        let rec scan owned =
            function
            | [] -> false
            | value :: rest -> (owned && mayExit value) || scan (owned || owns value) rest

        scan false values

    // Visit each reachable type once: 16,384 nodes and 65,536 counted member edges.
    // Copy scalars and empty fixed arrays add no cleanup; a type without a shape takes the
    // caller's named unknown policy; exhaustion requires cleanup. A positive array length
    // visits the element once, not once per stored element.
    let requiresCleanup unknown isCopyScalar tryShape root =
        let seen = HashSet<_>()
        let pending = Stack<_>()
        let mutable nodes = 0
        let mutable edges = 0
        let mutable bounded = true
        let mutable required = false
        pending.Push root

        while bounded && not required && pending.Count > 0 do
            let typeId = pending.Pop()

            if seen.Add typeId then
                nodes <- nodes + 1
                bounded <- nodes <= maxNodes

                if bounded then
                    match tryShape typeId with
                    | Some(CleanupAggregate(true, _)) -> required <- true
                    | Some(CleanupAggregate(false, members)) ->
                        edges <- edges + members.Length
                        bounded <- edges <= maxEdges

                        if bounded then
                            members |> List.iter pending.Push
                    | Some(CleanupFixedArray(0UL, _)) -> ()
                    | None when isCopyScalar typeId -> ()
                    | None ->
                        match unknown with
                        | UnknownRequiresCleanup -> required <- true
                        | UnknownHasNoCleanup -> ()
                    | Some(CleanupFixedArray(_, elementType)) ->
                        edges <- edges + 1
                        bounded <- edges <= maxEdges

                        if bounded then
                            pending.Push elementType

        required || not bounded

    /// CE4: whether a closure environment's Take capture of this type is obligation-class,
    /// read from the captured type, never the captured value. A MustDrop root, an exact
    /// `@cleanup` type, an obligation carrier, a Shared or Weak claim, a `must_drop`
    /// callable, an aggregate containing one, and a type parameter in the MustDrop scope
    /// are; a missing definition or an exhausted walk fails closed. Each layer's shape
    /// adapter applies BF-G3's bounds: a permitted parameter is `mustDropParameterShape`,
    /// any other one `unboundedParameterShape`. Storage owners and MoveOnly values that
    /// reach no obligation (a `@move_only` token) are not.
    let environmentCaptureObligation isCopyScalar tryShape capturedType =
        requiresCleanup UnknownRequiresCleanup isCopyScalar tryShape capturedType

    // Explicit postorder frames avoid recursive type traversal. An active back-edge
    // provisionally satisfies Copy; a completed member result takes precedence.
    // This is a traversal rule, not a second fixed-point solver. Root move/drop flags,
    // storage owners and unknown shapes reject Copy; either graph limit also rejects it.
    let isDispositionCopy (bounds: CopyBounds<'typeId>) isCopyScalar tryShape (root: 'typeId) =
        let isBuiltin typeId =
            CopyBounds.proves typeId bounds || isCopyScalar typeId

        // A scalar or authenticated Copy bound already answers the root query.
        // Avoid allocating a graph walk for that common case; other roots keep
        // the same per-query node/edge limits and callback order.
        if isBuiltin root then
            true
        else
            let results = Dictionary<_, bool>()
            let active = HashSet<_>()
            let stack = Stack<_>()
            let mutable nodes = 0
            let mutable edges = 0
            let mutable bounded = true
            stack.Push(root, false, [])

            while bounded && stack.Count > 0 do
                let typeId, expanded, members = stack.Pop()

                if expanded then
                    let result =
                        members
                        |> List.forall (fun memberType ->
                            match results.TryGetValue memberType with
                            | true, result -> result
                            | _ -> active.Contains memberType)

                    active.Remove typeId |> ignore
                    results[typeId] <- result
                elif results.ContainsKey typeId || active.Contains typeId then
                    ()
                else
                    nodes <- nodes + 1
                    bounded <- nodes <= maxNodes

                    if bounded then
                        if typeId <> root && isBuiltin typeId then
                            results[typeId] <- true
                        else
                            match tryShape typeId with
                            | Some(DispositionAggregate(false, false, members)) ->
                                edges <- edges + members.Length
                                bounded <- edges <= maxEdges

                                if bounded then
                                    active.Add typeId |> ignore
                                    stack.Push(typeId, true, members)

                                    members
                                    |> List.rev
                                    |> List.iter (fun memberType -> stack.Push(memberType, false, []))
                            | Some(DispositionFixedArray(0UL, _)) -> results[typeId] <- true
                            | Some(DispositionFixedArray(_, elementType)) ->
                                edges <- edges + 1
                                bounded <- edges <= maxEdges

                                if bounded then
                                    active.Add typeId |> ignore
                                    stack.Push(typeId, true, [ elementType ])
                                    stack.Push(elementType, false, [])
                            | _ -> results[typeId] <- false

            bounded
            && (match results.TryGetValue root with
                | true, result -> result
                | _ -> false)

    let private combine obligations =
        let required = obligations |> List.filter ((<>) NoDispositionObligation)

        match required with
        | [] -> NoDispositionObligation
        | [ obligation ] -> obligation
        | _ -> NestedObligation required

    // Unlike the Copy walk, an unresolved active member becomes UnknownObligation.
    // Generic or missing definitions remain unknown; representation and field/case
    // obligations combine on postorder completion. The same node/edge ceilings apply.
    let classifyType (genericParameters: Set<TypeId>) (tryDefinition: TypeId -> SemanticTypeDefinition option) typeId =
        let classified = Dictionary<TypeId, OwnershipObligation>()

        let active = HashSet<TypeId>()
        let stack = Stack<_>()
        let mutable nodes = 0
        let mutable edges = 0
        let mutable bounded = true
        stack.Push(typeId, false, NoDispositionObligation, [])

        while bounded && stack.Count > 0 do
            let current, expanded, representation, members = stack.Pop()

            if expanded then
                active.Remove current |> ignore

                let obligations =
                    members
                    |> List.map (fun memberType ->
                        match classified.TryGetValue memberType with
                        | true, obligation -> obligation
                        | _ -> UnknownObligation)

                classified[current] <- combine (representation :: obligations)
            elif classified.ContainsKey current || active.Contains current then
                ()
            elif genericParameters.Contains current then
                classified[current] <- UnknownObligation
            else
                nodes <- nodes + 1
                bounded <- nodes <= maxNodes

                if bounded then
                    match tryDefinition current with
                    | None -> classified[current] <- UnknownObligation
                    | Some definition when definition.MustDropRoot -> classified[current] <- CleanupObligation
                    | Some definition ->
                        let representation, representationMembers =
                            match definition.Kind, semanticRepresentation definition.Kind definition.InlineOpaque with
                            // An unmarked `func take` owns an obligation-free environment that
                            // its death reclaims (CE1); a repeatable callable is borrow-only. A
                            // `must_drop` one is a MustDrop root, classified above.
                            | CallableType contract, _ when contract.Invocation = Take -> StorageReclaimObligation, []
                            | CallableType _, _ -> NoDispositionObligation, []
                            | _, BuiltinRepresentation(identity, payload) ->
                                match builtinOwnership identity with
                                | BuiltinOwnership.StorageOwner -> StorageReclaimObligation, []
                                | BuiltinOwnership.SharedClaim -> CleanupObligation, []
                                | BuiltinOwnership.InlineCollection -> NoDispositionObligation, payload
                                | BuiltinOwnership.CopyScalar
                                | BuiltinOwnership.CopyView
                                | BuiltinOwnership.WriteToken
                                | BuiltinOwnership.MoveOnlyValue
                                | BuiltinOwnership.ErasedInterface
                                | BuiltinOwnership.InlineIterator -> NoDispositionObligation, []
                            | _, OpaqueRepresentation payload -> NoDispositionObligation, [ payload ]
                            | _, ErasedRepresentation
                            | _, DeclaredRepresentation -> NoDispositionObligation, []

                        let members =
                            representationMembers
                            @ (definition.Fields @ (definition.Cases |> List.collect _.Fields)
                               |> List.map _.Type)

                        edges <- edges + members.Length
                        bounded <- edges <= maxEdges

                        if bounded then
                            active.Add current |> ignore
                            stack.Push(current, true, representation, members)

                            members
                            |> List.rev
                            |> List.iter (fun memberType -> stack.Push(memberType, false, NoDispositionObligation, []))

        if not bounded then
            UnknownObligation
        else
            match classified.TryGetValue typeId with
            | true, obligation -> obligation
            | _ -> UnknownObligation

    /// The members the recursive-storage obligation walk descends into: every inline member
    /// and every storage owner's payload (Box, List, OwnedArray). Views, spans, pointers and
    /// atomics own nothing; claims and erased owners are roots themselves, and a callable
    /// is a leaf (K46).
    let recursiveStorageMembers (definition: SemanticTypeDefinition) =
        let fields =
            definition.Fields
            |> List.map (fun field ->
                { Member = $"field '{field.Name}'"
                  Type = field.Type })

        let caseFields =
            definition.Cases
            |> List.collect (fun case ->
                case.Fields
                |> List.map (fun field ->
                    { Member = $"case '{case.Name}'"
                      Type = field.Type }))

        match definition.Kind with
        | BoxType payload
        | ListType payload
        | OwnedArrayType payload -> [ { Member = "payload"; Type = payload } ]
        | SmallListType(payload, _, _) -> [ { Member = "element"; Type = payload } ]
        | SmallListIteratorType representation ->
            [ { Member = "representation"
                Type = representation } ]
        | OpaqueType representation when not definition.InlineOpaque ->
            { Member = "representation"
              Type = representation }
            :: fields
        | TupleType elements ->
            elements
            |> List.mapi (fun index element ->
                { Member = $"element {index}"
                  Type = element })
        | ViewType _
        | MutViewType _
        | SpanType _
        | MutableSpanType _
        | RawPointerType _
        | AtomicType _
        | CFunctionPointerType _
        | SharedType _
        | WeakType _
        | CallableType _
        | ErasedInterfaceType _ -> []
        | StructType
        | ViewStructType
        | EnumType
        | FlagsEnumType
        | UnionType
        | FailureSetType _
        | OpaqueType _ -> fields @ caseFields

    /// RS2: whether recursive storage reaches an obligation root, and the first member path
    /// to one. Unlike `classifyType`, the walk descends into storage payloads, a back edge
    /// (a type already walked) contributes nothing, `isCleanupRoot` types (exact `@cleanup`
    /// owners, and a template's MustDrop-permitted parameters where the template rule asks)
    /// are roots, other `isUnbounded` types (type parameters, which callers check at their
    /// applications) are not, an erased interface owner
    /// other than the builtin `Allocator` is a root, and only a missing definition or an
    /// exhausted walk is unproven. `stop` types are reported on their own and not entered.
    /// Breadth first from each start in order, so the path names the first member that
    /// reaches a root and is the shortest from it.
    let recursiveStorageObligation
        (isUnbounded: TypeId -> bool)
        (isBuiltinValue: TypeId -> bool)
        (isCleanupRoot: TypeId -> bool)
        (stop: TypeId -> bool)
        (tryDefinition: TypeId -> SemanticTypeDefinition option)
        (tryFixedArrayElement: TypeId -> TypeId option)
        (allocator: TypeId)
        (starts: RecursiveObligationStep list)
        =
        let visited = HashSet<TypeId>()
        let mutable nodes = 0
        let mutable edges = 0
        let mutable found = None
        let mutable remaining = starts

        while found.IsNone && not remaining.IsEmpty do
            let start = remaining.Head
            remaining <- remaining.Tail
            let pending = Queue<RecursiveObligationStep list>()
            pending.Enqueue [ start ]

            while found.IsNone && pending.Count > 0 do
                let path = pending.Dequeue()
                let current = (List.head path).Type

                if not (stop current) && visited.Add current then
                    nodes <- nodes + 1

                    let root, members =
                        if nodes > maxNodes || edges > maxEdges then
                            Some RecursiveObligationRoot.Unproven, []
                        elif isCleanupRoot current then
                            Some RecursiveObligationRoot.MustDrop, []
                        elif isUnbounded current || current = allocator then
                            None, []
                        else
                            match tryDefinition current with
                            | Some definition ->
                                match definition.Kind with
                                | SharedType _
                                | WeakType _ -> Some RecursiveObligationRoot.Claim, []
                                // A callable other than a `must_drop` one is no root (K46 as
                                // CALLABLE-ENV-DROP-001 completes it): a repeatable callable is
                                // obligation-free (SEM227) and an unmarked `func take` owns an
                                // obligation-free environment (SEM418), which the reclaim routine
                                // disposes of through the descriptor's cleanup word (CE1). A
                                // `must_drop` callable is a MustDrop root (CE2), the next arm.
                                | CallableType contract when not (CallableContract.mustDropRoot contract) -> None, []
                                | ErasedInterfaceType _ -> Some RecursiveObligationRoot.ErasedInterface, []
                                | _ when definition.MustDropRoot -> Some RecursiveObligationRoot.MustDrop, []
                                | _ -> None, recursiveStorageMembers definition
                            | None ->
                                match tryFixedArrayElement current with
                                | Some element -> None, [ { Member = "element"; Type = element } ]
                                | None when isBuiltinValue current -> None, []
                                | None -> Some RecursiveObligationRoot.Unproven, []

                    match root with
                    | Some root -> found <- Some(root, List.rev path)
                    | None ->
                        edges <- edges + members.Length

                        for step in members do
                            pending.Enqueue(step :: path)

        found

    /// The semantic canonical form of Take-failure rows, the one the binder publishes and the
    /// HIR, MIR and projection verifiers check: rows by parameter index, each parameter's
    /// dispositions distinct and in structural order. Rehydration restores it from a `.bki`
    /// row, whose canonical order is the stable-key spelling's (ProjectionCodec,
    /// decision ID1b), and after a dense identity remap (TV-12b).
    let canonicalTakeFailureDispositions (rows: (int * 'disposition list) list) =
        rows
        |> List.sortBy fst
        |> List.map (fun (index, dispositions) -> index, dispositions |> List.distinct |> List.sort)

    // The one rule for which parameters of a fallible signature carry a Take-failure
    // disposition row (IE-04, decision GC4): a Take whose type is not Copy under the
    // declaration's proven Copy bound. `isDispositionCopy` closes over that bound, so a
    // `requires T: Copy` parameter has no row: its value needs no disposition on a failure
    // edge. The binder publishes the rows; the HIR, MIR and projection verifiers re-derive
    // them; every owner asks this predicate with the same scope bound (the Copy rows of
    // the function templates and conformances in scope).
    let takeFailureDispositionIndices
        (isDispositionCopy: 'typeId -> bool)
        fallible
        (parameters: (PassingMode * 'typeId) list)
        =
        if fallible then
            parameters
            |> List.indexed
            |> List.choose (fun (index, (mode, typeId)) ->
                if mode = Take && not (isDispositionCopy typeId) then
                    Some index
                else
                    None)
        else
            []

    // Seed external entries from initial, then replace analyzed entries with direct facts.
    // Reverse dependencies include both sides of deferred invocation pairs; normalize
    // their identities through the caller's application-to-template mapping.
    // Missing invocation evidence can empty a result, so no monotone-growth claim is made.
    let resolveTakeFailureDispositions
        normalizeDependency
        directDisposition
        (invocations: Map<FunctionId * int, Set<(FunctionId * int) * (FunctionId * int)>>)
        (ownerTypes: Map<FunctionId * int, TypeId>)
        (initial: Map<FunctionId * int, Set<TakeFailureDisposition>>)
        (analyses: Map<FunctionId * int, Set<TakeFailureDisposition> * Set<FunctionId * int>>)
        =
        let nodeCount = analyses.Count

        let edgeCount =
            analyses
            |> Seq.sumBy (fun (KeyValue(key, (_, dependencies))) ->
                dependencies.Count
                + 2
                  * (Map.tryFind key invocations |> Option.map Set.count |> Option.defaultValue 0))

        if nodeCount > maxNodes || edgeCount > maxEdges then
            analyses |> Map.fold (fun state key _ -> Map.add key Set.empty state) initial
        else
            let summaries = Dictionary<_, Set<TakeFailureDisposition>>()
            initial |> Map.iter (fun key values -> summaries[key] <- values)
            analyses |> Map.iter (fun key (direct, _) -> summaries[key] <- direct)

            let dependents = Dictionary<_, ResizeArray<_>>()

            analyses
            |> Map.iter (fun key (_, dependencies) ->
                let dependencies =
                    Map.tryFind key invocations
                    |> Option.defaultValue Set.empty
                    |> Set.fold
                        (fun dependencies (consumer, capture) -> dependencies |> Set.add consumer |> Set.add capture)
                        dependencies

                dependencies
                |> Set.iter (fun dependency ->
                    let dependency = normalizeDependency dependency

                    match dependents.TryGetValue dependency with
                    | true, values -> values.Add key
                    | _ -> dependents[dependency] <- ResizeArray([ key ])))

            let queue = Queue<_>(analyses |> Map.keys)
            let queued = HashSet<_>(analyses |> Map.keys)
            let mutable steps = 0
            // Besides 16,384 analysis nodes and 65,536 counted dependency endpoints,
            // allow 475,136 dequeues. On overflow clear all analyzed entries to empty
            // while retaining external entries; empty means no proven disposition.
            let maxSteps = maxNodes + maxEdges * 7
            let mutable bounded = true

            while bounded && queue.Count > 0 do
                let key = queue.Dequeue()
                queued.Remove key |> ignore
                steps <- steps + 1
                bounded <- steps <= maxSteps

                if bounded then
                    let direct, dependencies = analyses[key]
                    let ownerType = ownerTypes[key]

                    let normalizeDisposition =
                        function
                        | Invoked _ -> Invoked ownerType
                        | EnvironmentDischarged _ -> EnvironmentDischarged ownerType
                        | Reclaimed _ -> Reclaimed ownerType
                        | disposition -> disposition

                    let resolved =
                        dependencies
                        |> Seq.fold
                            (fun state dependency ->
                                let dependency = normalizeDependency dependency

                                match summaries.TryGetValue dependency with
                                | true, dispositions -> dispositions |> Set.map normalizeDisposition |> Set.union state
                                | _ -> state)
                            direct

                    let invoked values =
                        match Set.toList values with
                        | [ Invoked _ ] -> true
                        | _ -> false

                    let resolved =
                        Map.tryFind key invocations
                        |> Option.defaultValue Set.empty
                        |> Set.fold
                            (fun state (consumer, capture) ->
                                state
                                |> Option.bind (fun values ->
                                    match summaries.TryGetValue(normalizeDependency consumer) with
                                    | true, consumerValues when invoked consumerValues ->
                                        let target, _ = capture

                                        let captureValues =
                                            match directDisposition target with
                                            | Some disposition -> Set.singleton disposition
                                            | None ->
                                                match summaries.TryGetValue(normalizeDependency capture) with
                                                | true, values -> values
                                                | _ -> Set.empty

                                        if captureValues.IsEmpty then
                                            None
                                        else
                                            Some(Set.union values (Set.map normalizeDisposition captureValues))
                                    | _ -> None))
                            (Some resolved)
                        |> Option.defaultValue Set.empty

                    match summaries.TryGetValue key with
                    | true, known when known = resolved -> ()
                    | _ ->
                        summaries[key] <- resolved

                        match dependents.TryGetValue key with
                        | true, values ->
                            values
                            |> Seq.iter (fun dependent ->
                                if queued.Add dependent then
                                    queue.Enqueue dependent)
                        | _ -> ()

            if not bounded then
                analyses |> Map.iter (fun key _ -> summaries[key] <- Set.empty)

            summaries |> Seq.map (fun (KeyValue(key, value)) -> key, value) |> Map.ofSeq

    let isNoopSafe = ((=) NoDispositionObligation)

    // CE5's value proof for a `must_drop` callable payload: whether a callable value's
    // environment is obligation-free. Borrowed passes and function addresses are; an owned
    // thunk is when each Take capture is, and repeated thunk types on one path are not. Any
    // other value is classified by its type with the environment classifier (CE4,
    // `environmentCaptureObligation` over the caller's shapes), so a storage capture is
    // obligation-free (its owner reclaims it) and an obligation-class one is not. This
    // expression recursion has no separate work/depth counter; the classifier has graph
    // limits.
    let expressionObligationFree (captureObligation: TypeId -> bool) expression =
        let rec free visiting (expression: BoundExpression) =
            match expression.Kind with
            | BoundPass(_, (Look | Change), _, _, _) -> true
            | BoundPass(_, Take, _, _, value)
            | BoundTransfer(_, _, value) -> free visiting value
            | BoundClosedThunk(_, captures, _, _) ->
                not (Set.contains expression.Type visiting)
                && (captures |> List.forall (snd >> free (Set.add expression.Type visiting)))
            | BoundFunctionAddress _ -> true
            | _ -> not (captureObligation expression.Type)

        free Set.empty expression
