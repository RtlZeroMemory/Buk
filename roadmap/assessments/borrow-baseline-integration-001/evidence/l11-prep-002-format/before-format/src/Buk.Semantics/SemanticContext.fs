// What this file is:
// BuiltinTypes and the SemanticContext identity allocator.
// What it does:
// Allocates distinct semantic ID domains and carries their next-unused counters.
// Why and how:
// Contexts are immutable values threaded through callers; reservation and maximum-counter
// merge preserve allocation frontiers but do not rename IDs from independently used forks.

namespace Buk.Semantics

open Buk.Base

type BuiltinTypes =
    { I8: TypeId
      I16: TypeId
      I32: TypeId
      I64: TypeId
      ISize: TypeId
      U8: TypeId
      U16: TypeId
      U32: TypeId
      U64: TypeId
      USize: TypeId
      F32: TypeId
      F64: TypeId
      Bool: TypeId
      Rune: TypeId
      Unit: TypeId
      Allocator: TypeId
      Box: TypeId
      AllocError: TypeId
      View: TypeId
      MutView: TypeId
      Span: TypeId
      MutableSpan: TypeId
      List: TypeId
      SmallList: TypeId
      SmallListIterator: TypeId
      OwnedArray: TypeId
      Shared: TypeId
      Weak: TypeId
      Atomic: TypeId
      StringView: TypeId
      CVoid: TypeId
      CChar: TypeId
      CSChar: TypeId
      CUChar: TypeId
      CShort: TypeId
      CUShort: TypeId
      CInt: TypeId
      CUInt: TypeId
      CLong: TypeId
      CULong: TypeId
      CLongLong: TypeId
      CULongLong: TypeId
      CSize: TypeId
      CSSize: TypeId
      CFloat: TypeId
      CDouble: TypeId
      CWChar: TypeId
      CBool: TypeId
      Ptr: TypeId
      MutPtr: TypeId
      NullablePtr: TypeId
      NullableMutPtr: TypeId
      Out: TypeId
      OutPtr: TypeId
      Uninit: TypeId }

// BuiltinTypes translates named identities to this context's IDs and back; consumers use
// these facts rather than duplicating the bootstrap integer assignments.
[<RequireQualifiedAccess>]
module BuiltinTypes =
    let id builtins =
        function
        | BuiltinTypeIdentity.I8 -> builtins.I8
        | BuiltinTypeIdentity.I16 -> builtins.I16
        | BuiltinTypeIdentity.I32 -> builtins.I32
        | BuiltinTypeIdentity.I64 -> builtins.I64
        | BuiltinTypeIdentity.ISize -> builtins.ISize
        | BuiltinTypeIdentity.U8 -> builtins.U8
        | BuiltinTypeIdentity.U16 -> builtins.U16
        | BuiltinTypeIdentity.U32 -> builtins.U32
        | BuiltinTypeIdentity.U64 -> builtins.U64
        | BuiltinTypeIdentity.USize -> builtins.USize
        | BuiltinTypeIdentity.F32 -> builtins.F32
        | BuiltinTypeIdentity.F64 -> builtins.F64
        | BuiltinTypeIdentity.Bool -> builtins.Bool
        | BuiltinTypeIdentity.Rune -> builtins.Rune
        | BuiltinTypeIdentity.Unit -> builtins.Unit
        | BuiltinTypeIdentity.StringView -> builtins.StringView
        | BuiltinTypeIdentity.Allocator -> builtins.Allocator
        | BuiltinTypeIdentity.AllocError -> builtins.AllocError
        | BuiltinTypeIdentity.Box -> builtins.Box
        | BuiltinTypeIdentity.View -> builtins.View
        | BuiltinTypeIdentity.MutView -> builtins.MutView
        | BuiltinTypeIdentity.Span -> builtins.Span
        | BuiltinTypeIdentity.MutableSpan -> builtins.MutableSpan
        | BuiltinTypeIdentity.List -> builtins.List
        | BuiltinTypeIdentity.SmallList -> builtins.SmallList
        | BuiltinTypeIdentity.SmallListIterator -> builtins.SmallListIterator
        | BuiltinTypeIdentity.OwnedArray -> builtins.OwnedArray
        | BuiltinTypeIdentity.Shared -> builtins.Shared
        | BuiltinTypeIdentity.Weak -> builtins.Weak
        | BuiltinTypeIdentity.Atomic -> builtins.Atomic
        | BuiltinTypeIdentity.CVoid -> builtins.CVoid
        | BuiltinTypeIdentity.CChar -> builtins.CChar
        | BuiltinTypeIdentity.CSChar -> builtins.CSChar
        | BuiltinTypeIdentity.CUChar -> builtins.CUChar
        | BuiltinTypeIdentity.CShort -> builtins.CShort
        | BuiltinTypeIdentity.CUShort -> builtins.CUShort
        | BuiltinTypeIdentity.CInt -> builtins.CInt
        | BuiltinTypeIdentity.CUInt -> builtins.CUInt
        | BuiltinTypeIdentity.CLong -> builtins.CLong
        | BuiltinTypeIdentity.CULong -> builtins.CULong
        | BuiltinTypeIdentity.CLongLong -> builtins.CLongLong
        | BuiltinTypeIdentity.CULongLong -> builtins.CULongLong
        | BuiltinTypeIdentity.CSize -> builtins.CSize
        | BuiltinTypeIdentity.CSSize -> builtins.CSSize
        | BuiltinTypeIdentity.CFloat -> builtins.CFloat
        | BuiltinTypeIdentity.CDouble -> builtins.CDouble
        | BuiltinTypeIdentity.CWChar -> builtins.CWChar
        | BuiltinTypeIdentity.CBool -> builtins.CBool
        | BuiltinTypeIdentity.Ptr -> builtins.Ptr
        | BuiltinTypeIdentity.MutPtr -> builtins.MutPtr
        | BuiltinTypeIdentity.NullablePtr -> builtins.NullablePtr
        | BuiltinTypeIdentity.NullableMutPtr -> builtins.NullableMutPtr
        | BuiltinTypeIdentity.Out -> builtins.Out
        | BuiltinTypeIdentity.OutPtr -> builtins.OutPtr
        | BuiltinTypeIdentity.Uninit -> builtins.Uninit

    /// Whether a type is a builtin Copy scalar: passed by value, its storage cannot back
    /// a borrow, so a relation cannot name it as a source.
    let isCopyScalar builtins typeId =
        [ builtins.I8
          builtins.I16
          builtins.I32
          builtins.I64
          builtins.ISize
          builtins.U8
          builtins.U16
          builtins.U32
          builtins.U64
          builtins.USize
          builtins.F32
          builtins.F64
          builtins.Bool
          builtins.Rune
          builtins.Unit ]
        |> List.contains typeId

    let tryIdentity builtins typeId =
        BuiltinTypeIdentity.all
        |> List.tryPick (fun (identity, _) ->
            if id builtins identity = typeId then
                Some identity
            else
                None)

/// One dense identity domain of a SemanticContext. Module identities are allocated by
/// registration only and never by a body, so they have no domain here.
type IdentityDomain =
    | TypeDomain
    | FunctionDomain
    | BodyDomain
    | FieldDomain
    | CaseDomain
    | InterfaceDomain
    | ConformanceDomain
    | LocalDomain
    | CleanupDomain

/// One identity in its domain: what a keyed overlay entry claims (PERF-IDENTITY-001 T4.7).
[<Struct>]
type IdentityClaim = { Domain: IdentityDomain; Value: int }

[<RequireQualifiedAccess>]
module IdentityClaim =
    let ofType typeId =
        { Domain = TypeDomain
          Value = TypeId.value typeId }

    let ofFunction functionId =
        { Domain = FunctionDomain
          Value = FunctionId.value functionId }

    let ofBody bodyId =
        { Domain = BodyDomain
          Value = BodyId.value bodyId }

    let ofField fieldId =
        { Domain = FieldDomain
          Value = FieldId.value fieldId }

    let ofCase caseId =
        { Domain = CaseDomain
          Value = CaseId.value caseId }

    let ofInterface interfaceId =
        { Domain = InterfaceDomain
          Value = InterfaceId.value interfaceId }

    let ofConformance conformanceId =
        { Domain = ConformanceDomain
          Value = ConformanceId.value conformanceId }

    let ofLocal localId =
        { Domain = LocalDomain
          Value = LocalId.value localId }

    let ofCleanup cleanupId =
        { Domain = CleanupDomain
          Value = CleanupId.value cleanupId }

    // Rehydration belongs to the ID owner. A replay map may translate ordinals, but may
    // never silently turn a claim from one domain into an ID of another.
    let private read domain (create: int -> 'T) (claim: IdentityClaim) =
        if claim.Domain <> domain then
            invalidOp "BND003 an identity was read from a claim of another domain"

        create claim.Value

    let typeId claim = read TypeDomain TypeId.create claim
    let fieldId claim = read FieldDomain FieldId.create claim
    let caseId claim = read CaseDomain CaseId.create claim

    let functionId claim =
        read FunctionDomain FunctionId.create claim

    let bodyId claim = read BodyDomain BodyId.create claim
    let localId claim = read LocalDomain LocalId.create claim

    let cleanupId claim =
        read CleanupDomain CleanupId.create claim

    let interfaceId claim =
        read InterfaceDomain InterfaceId.create claim

    let conformanceId claim =
        read ConformanceDomain ConformanceId.create claim

    let domainName =
        function
        | TypeDomain -> "type"
        | FunctionDomain -> "function"
        | BodyDomain -> "body"
        | FieldDomain -> "field"
        | CaseDomain -> "case"
        | InterfaceDomain -> "interface"
        | ConformanceDomain -> "conformance"
        | LocalDomain -> "local"
        | CleanupDomain -> "cleanup"

type SemanticContext =
    private
        { NextModule: int
          NextFunction: int
          NextBody: int
          NextLocal: int
          NextCleanup: int
          NextType: int
          NextField: int
          NextCase: int
          NextInterface: int
          NextConformance: int
          Builtins: BuiltinTypes }

// SemanticContext owns bootstrap IDs and next-unused counters. Allocation returns a new
// context; callers must retain it before the next allocation in the same identity domain.
[<RequireQualifiedAccess>]
module SemanticContext =
    let create () =
        { NextModule = 1
          NextFunction = 1
          NextBody = 1
          NextLocal = 1
          NextCleanup = 1
          NextType = 56
          NextField = 1
          NextCase = 1
          NextInterface = BuiltinBoundIdentity.firstDeclared
          NextConformance = 1
          Builtins =
            { I32 = TypeId.create 1
              Bool = TypeId.create 2
              Unit = TypeId.create 3
              Allocator = TypeId.create 4
              Box = TypeId.create 5
              AllocError = TypeId.create 6
              U8 = TypeId.create 7
              USize = TypeId.create 8
              View = TypeId.create 9
              MutView = TypeId.create 10
              Span = TypeId.create 11
              MutableSpan = TypeId.create 12
              List = TypeId.create 13
              StringView = TypeId.create 14
              I64 = TypeId.create 15
              U16 = TypeId.create 16
              U32 = TypeId.create 17
              SmallList = TypeId.create 18
              OwnedArray = TypeId.create 19
              SmallListIterator = TypeId.create 20
              CVoid = TypeId.create 21
              CChar = TypeId.create 22
              CSChar = TypeId.create 23
              CUChar = TypeId.create 24
              CShort = TypeId.create 25
              CUShort = TypeId.create 26
              CInt = TypeId.create 27
              CUInt = TypeId.create 28
              CLong = TypeId.create 29
              CULong = TypeId.create 30
              CLongLong = TypeId.create 31
              CULongLong = TypeId.create 32
              CSize = TypeId.create 33
              CSSize = TypeId.create 34
              CFloat = TypeId.create 35
              CDouble = TypeId.create 36
              CWChar = TypeId.create 37
              CBool = TypeId.create 38
              Ptr = TypeId.create 39
              MutPtr = TypeId.create 40
              NullablePtr = TypeId.create 41
              NullableMutPtr = TypeId.create 42
              Out = TypeId.create 43
              OutPtr = TypeId.create 44
              Uninit = TypeId.create 45
              Shared = TypeId.create 46
              Weak = TypeId.create 47
              Atomic = TypeId.create 48
              I8 = TypeId.create 49
              I16 = TypeId.create 50
              ISize = TypeId.create 51
              U64 = TypeId.create 52
              Rune = TypeId.create 53
              F32 = TypeId.create 54
              F64 = TypeId.create 55 } }

    let builtins context = context.Builtins

    let reserveTypesThrough typeId context =
        { context with
            NextType = max context.NextType (TypeId.value typeId + 1) }

    /// The next unused identity of one domain: a frame's frontier in that domain.
    let next domain context =
        match domain with
        | TypeDomain -> context.NextType
        | FunctionDomain -> context.NextFunction
        | BodyDomain -> context.NextBody
        | FieldDomain -> context.NextField
        | CaseDomain -> context.NextCase
        | InterfaceDomain -> context.NextInterface
        | ConformanceDomain -> context.NextConformance
        | LocalDomain -> context.NextLocal
        | CleanupDomain -> context.NextCleanup

    /// Allocates the next identity of one domain.
    let allocate domain context =
        let value = next domain context

        let advanced =
            match domain with
            | TypeDomain -> { context with NextType = value + 1 }
            | FunctionDomain ->
                { context with
                    NextFunction = value + 1 }
            | BodyDomain -> { context with NextBody = value + 1 }
            | FieldDomain -> { context with NextField = value + 1 }
            | CaseDomain -> { context with NextCase = value + 1 }
            | InterfaceDomain ->
                { context with
                    NextInterface = value + 1 }
            | ConformanceDomain ->
                { context with
                    NextConformance = value + 1 }
            | LocalDomain -> { context with NextLocal = value + 1 }
            | CleanupDomain -> { context with NextCleanup = value + 1 }

        { Domain = domain; Value = value }, advanced

    /// The same frontier advanced by `offset` in every body-allocated domain: the shifted
    /// commit target of the re-commit oracle (R67 iii).
    let shifted offset context =
        { context with
            NextFunction = context.NextFunction + offset
            NextBody = context.NextBody + offset
            NextLocal = context.NextLocal + offset
            NextCleanup = context.NextCleanup + offset
            NextType = context.NextType + offset
            NextField = context.NextField + offset
            NextCase = context.NextCase + offset
            NextInterface = context.NextInterface + offset
            NextConformance = context.NextConformance + offset }

    // Merge allocation high-water marks, retaining left.Builtins. This does not merge
    // semantic tables or repair collisions from two forks allocating the same integers;
    // callers coordinate allocation frontiers and compatible builtin identities.
    let merge left right =
        { left with
            NextModule = max left.NextModule right.NextModule
            NextFunction = max left.NextFunction right.NextFunction
            NextBody = max left.NextBody right.NextBody
            NextLocal = max left.NextLocal right.NextLocal
            NextCleanup = max left.NextCleanup right.NextCleanup
            NextType = max left.NextType right.NextType
            NextField = max left.NextField right.NextField
            NextCase = max left.NextCase right.NextCase
            NextInterface = max left.NextInterface right.NextInterface
            NextConformance = max left.NextConformance right.NextConformance }

    let addModule context =
        ModuleId.create context.NextModule,
        { context with
            NextModule = context.NextModule + 1 }


    let addFunction context =
        FunctionId.create context.NextFunction,
        { context with
            NextFunction = context.NextFunction + 1 }

    let addBody context =
        BodyId.create context.NextBody,
        { context with
            NextBody = context.NextBody + 1 }

    let addLocal context =
        LocalId.create context.NextLocal,
        { context with
            NextLocal = context.NextLocal + 1 }

    let addCleanup context =
        CleanupId.create context.NextCleanup,
        { context with
            NextCleanup = context.NextCleanup + 1 }

    let addType context =
        TypeId.create context.NextType,
        { context with
            NextType = context.NextType + 1 }

    let addField context =
        FieldId.create context.NextField,
        { context with
            NextField = context.NextField + 1 }

    let addCase context =
        CaseId.create context.NextCase,
        { context with
            NextCase = context.NextCase + 1 }

    let addInterface context =
        InterfaceId.create context.NextInterface,
        { context with
            NextInterface = context.NextInterface + 1 }

    let addConformance context =
        ConformanceId.create context.NextConformance,
        { context with
            NextConformance = context.NextConformance + 1 }
