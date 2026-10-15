// What this file is:
// C ABI shapes, unsafe-site identities and Ffi authority/treaty contracts.
// What it does:
// Classifies supported C values and constructs checked authority and treaty wrappers.
// Why and how:
// Receipt authentication is supplied by the caller; local checks scope grants to exact
// packages/modules/declarations. ABI classification describes the admitted target subset.

namespace Buk.Semantics

open System
open Buk.Base
open Buk.Project

type CScalar =
    | CVoid
    | CChar
    | CSChar
    | CUChar
    | CShort
    | CUShort
    | CInt
    | CUInt
    | CLong
    | CULong
    | CLongLong
    | CULongLong
    | CSize
    | CSSize
    | CFloat
    | CDouble
    | CWChar
    | CBool

type CPointerKind =
    | ReadPointer
    | MutablePointer
    | NullableReadPointer
    | NullableMutablePointer
    | OutValue
    | OutPointer
    | Uninitialized

type CCallingConvention =
    | C
    | WinApi

type CRepresentation =
    | CRepresentation
    | TransparentRepresentation
    | PackedCRepresentation of int

type CValueLayout = { CSize: int; CAlignment: int }

type CAbiValue =
    | CScalarValue of CScalar
    | CPointerValue of CPointerKind * CAbiValue
    | CFunctionPointerValue of CCallingConvention * CAbiValue list * CAbiValue
    | CFixedArrayValue of CAbiValue * uint64
    | CStructValue of string * CRepresentation * (string * CAbiValue) list
    | CUnionValue of string * CRepresentation * (string * CAbiValue) list
    | CUnsafeValue of string * CAbiValue list

type CAbiPassing =
    | CAbiIgnore
    | CAbiDirect of string list
    | CAbiIndirect of alignment: int

type CAbiClassification =
    { Layout: CValueLayout
      Passing: CAbiPassing
      Convention: CCallingConvention }

type UnsafeCategory =
    | FfiCall
    | UnsafeCall
    | RawPointerDeref
    | RawPointerArithmetic
    | PointerReinterpret
    | RawViewReconstruction
    | AssumeNonNull
    | OutPointerTake
    | UncheckedIndex
    | ReprCast
    | CallbackRegistration
    | ExternCallback
    | TrustedIntrinsic
    | UninitAssume
    | PackedUnalignedAccess
    | AssumeAlignment
    | UncheckedSimdIndex

type UnsafeSiteId =
    private | UnsafeSiteId of moduleName: string * declarationName: string * category: UnsafeCategory * range: TextRange

// UnsafeSiteId binds evidence to the full module/declaration/category/range tuple;
// equality requires the same site, so a reason cannot be silently moved to another use.
[<RequireQualifiedAccess>]
module UnsafeSiteId =
    let create moduleName declarationName category range =
        UnsafeSiteId(moduleName, declarationName, category, range)

    let moduleName (UnsafeSiteId(moduleName, _, _, _)) = moduleName
    let declarationName (UnsafeSiteId(_, declarationName, _, _)) = declarationName
    let category (UnsafeSiteId(_, _, category, _)) = category
    let range (UnsafeSiteId(_, _, _, range)) = range

    /// The same site with its range moved (a body product replayed after its body moved).
    let mapRange mapping (UnsafeSiteId(moduleName, declarationName, category, range)) =
        UnsafeSiteId(moduleName, declarationName, category, mapping range)

    let matches moduleName declarationName category range site =
        site = UnsafeSiteId(moduleName, declarationName, category, range)

type UnsafeProofClass =
    | ProvenanceProof
    | AlignmentProof
    | ExtentProof
    | InitializationProof

type UnsafeReconstructionEvidence =
    { Site: UnsafeSiteId
      Reason: string
      AssertedProofClasses: Set<UnsafeProofClass> }

type UnsafeReason = private UnsafeReason of string

type RawFfiAuthority = private RawFfiAuthority of package: string * modules: Set<string> * receipt: string

type CanonicalStdAuthority =
    private
        { Package: string
          Semantics: Set<string>
          Receipt: string }

type TrustedPrimitive =
    | TrustedSuspendExecution
    | TrustedProcessArgumentCount
    | TrustedProcessArgument
    | TrustedRuntimeHostEntry
    | TrustedRuntimeScopeSpawn
    | TrustedMutexAcquire
    | TrustedMutexScopedAcquire
    | TrustedRwLockReadAcquire
    | TrustedRwLockWriteAcquire
    | TrustedRwLockScopedReadAcquire
    | TrustedRwLockScopedWriteAcquire
    | TrustedLockGuardRelease
    | TrustedRetainedCallbackStart
    | TrustedRetainedCallbackFinish
    | TrustedForeignThreadStartSupport
    | TrustedForeignThreadJoinSupport
    | TrustedStructuredCallbackScope
    | TrustedStructuredChildStart

// TrustedPrimitive owns stable primitive spellings/keys for exact declaration grants;
// recognition supplies a role name and does not itself authorize a declaration.
[<RequireQualifiedAccess>]
module TrustedPrimitive =
    let all =
        [ TrustedSuspendExecution, "suspend-execution"
          TrustedProcessArgumentCount, "process-argument-count"
          TrustedProcessArgument, "process-argument"
          TrustedRuntimeHostEntry, "runtime-host-entry"
          TrustedRuntimeScopeSpawn, "runtime-scope-spawn"
          TrustedMutexAcquire, "mutex-acquire"
          TrustedMutexScopedAcquire, "mutex-scoped-acquire"
          TrustedRwLockReadAcquire, "rwlock-read-acquire"
          TrustedRwLockWriteAcquire, "rwlock-write-acquire"
          TrustedRwLockScopedReadAcquire, "rwlock-scoped-read-acquire"
          TrustedRwLockScopedWriteAcquire, "rwlock-scoped-write-acquire"
          TrustedLockGuardRelease, "lock-guard-release"
          TrustedRetainedCallbackStart, "retained-callback-start"
          TrustedRetainedCallbackFinish, "retained-callback-finish"
          TrustedForeignThreadStartSupport, "foreign-thread-start-support"
          TrustedForeignThreadJoinSupport, "foreign-thread-join-support"
          TrustedStructuredCallbackScope, "structured-callback-scope"
          TrustedStructuredChildStart, "structured-child-start" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity = "buk.trusted/" + name identity

type TrustedAuthority =
    private | TrustedAuthority of package: string * primitives: Map<string, TrustedPrimitive> * receipt: string

type InitializationState =
    | UninitializedState
    | InitializedState
    | TakenState

type OutState<'value> =
    private
        { State: InitializationState
          Value: 'value option }

type Nullability =
    | NonNull
    | Nullable

type OwnershipDisposition =
    | FfiBorrowed
    | FfiReturned
    | FfiTransferred
    | FfiDischarged
    | FfiCommitted

type ForeignErrorConvention =
    | StatusCode
    | NullSentinel
    | ValueSentinel of string
    | Errno
    | GetLastError

type CallbackCardinality =
    | Once
    | Many

type CallbackConcurrency =
    | Serialized
    | Concurrent

type CallbackReentrancy =
    | NonReentrant
    | Reentrant

type CallbackThread =
    | RegisteringContext
    | AnyForeignThread
    | NamedAffinity of string

type PanicContainment =
    | MapPanicTo of int64
    | TerminateDomain of string

type TreatyEvidence =
    { Kind: string
      Anchor: string
      Authority: string
      Identity: string }

type TreatyFact =
    | ParameterNullability of int * Nullability
    | ResultNullability of Nullability
    | ParameterDisposition of int * string * OwnershipDisposition
    | ResultOwnership of OwnershipDisposition
    | InitializesOut of int * string
    | BufferLength of int * int
    | ResultPointerProvenance of backingParameter: int * lengthParameter: int
    | BorrowedBacking of string
    | TreatyInvalidatedBy of string
    | TreatyRetainedUntil of string
    | CleanupWith of string
    | ErrorConvention of string
    | Blocking of BlockingPolicy
    | Affinity of string
    | CallbackPolicy of CallbackCardinality * CallbackConcurrency * CallbackReentrancy * CallbackThread
    | CallbackUnregister of string * string
    | CallbackPanic of PanicContainment

type EvidencedTreatyFact =
    { Fact: TreatyFact
      Evidence: TreatyEvidence }

type FfiTreaty =
    { SchemaVersion: string
      Symbol: string
      Target: string option
      Facts: EvidencedTreatyFact list }

type TreatyRequirement =
    | NeedsParameterNullability of int
    | NeedsResultNullability
    | NeedsParameterDisposition of int * string
    | NeedsResultOwnership
    | NeedsOutInitialization of int * string
    | NeedsBufferLength of int
    | NeedsBorrowedBacking
    | NeedsRetention
    | NeedsCleanup
    | NeedsErrorConvention
    | NeedsBlocking
    | NeedsAffinity
    | NeedsCallbackPolicy
    | NeedsCallbackUnregister
    | NeedsCallbackPanicContainment

type VerifiedFfiTreaty = private VerifiedFfiTreaty of FfiTreaty

// Ffi performs local ABI, authority, out-state and treaty checks over these models.
// It relies on upstream receipt authentication rather than reading or signing receipts.
[<RequireQualifiedAccess>]
module Ffi =
    let tryErrorConvention value =
        match value with
        | "status" -> Some StatusCode
        | "null" -> Some NullSentinel
        | "errno" -> Some Errno
        | "get-last-error" -> Some GetLastError
        | value when value.StartsWith("sentinel:", StringComparison.Ordinal) && value.Length > 9 ->
            Some(ValueSentinel(value.Substring 9))
        | _ -> None

    let immediateErrorCapture =
        function
        | Errno -> Some "errno"
        | GetLastError -> Some "GetLastError"
        | StatusCode
        | NullSentinel
        | ValueSentinel _ -> None

    let unsafeCategoryName =
        function
        | FfiCall -> "ffi_call"
        | UnsafeCall -> "unsafe_call"
        | RawPointerDeref -> "raw_pointer_deref"
        | RawPointerArithmetic -> "raw_pointer_arithmetic"
        | PointerReinterpret -> "pointer_reinterpret"
        | RawViewReconstruction -> "raw_view_reconstruction"
        | AssumeNonNull -> "assume_nonnull"
        | OutPointerTake -> "out_pointer_take"
        | UncheckedIndex -> "unchecked_index"
        | ReprCast -> "repr_cast"
        | CallbackRegistration -> "callback_registration"
        | ExternCallback -> "extern_callback"
        | TrustedIntrinsic -> "trusted_intrinsic"
        | UninitAssume -> "uninit_assume"
        | PackedUnalignedAccess -> "packed_unaligned_access"
        | AssumeAlignment -> "assume_alignment"
        | UncheckedSimdIndex -> "unchecked_simd_index"

    let scalarName =
        function
        | CVoid -> "C.Void"
        | CChar -> "C.Char"
        | CSChar -> "C.SChar"
        | CUChar -> "C.UChar"
        | CShort -> "C.Short"
        | CUShort -> "C.UShort"
        | CInt -> "C.Int"
        | CUInt -> "C.UInt"
        | CLong -> "C.Long"
        | CULong -> "C.ULong"
        | CLongLong -> "C.LongLong"
        | CULongLong -> "C.ULongLong"
        | CSize -> "C.Size"
        | CSSize -> "C.SSize"
        | CFloat -> "C.Float"
        | CDouble -> "C.Double"
        | CWChar -> "C.WChar"
        | CBool -> "C.Bool"

    let tryScalar name =
        [ CVoid
          CChar
          CSChar
          CUChar
          CShort
          CUShort
          CInt
          CUInt
          CLong
          CULong
          CLongLong
          CULongLong
          CSize
          CSSize
          CFloat
          CDouble
          CWChar
          CBool ]
        |> List.tryFind (scalarName >> (=) name)

    let private targetFamily (target: TargetIdentity) =
        match target.Triple with
        | "x86_64-pc-windows-msvc" -> Ok "windows-x64"
        | "x86_64-unknown-linux-gnu" -> Ok "sysv-x64"
        | "aarch64-apple-darwin" -> Ok "aarch64"
        | value -> Error $"FFI001 unsupported C ABI target '{value}'"

    let scalarLayout target scalar : Result<CValueLayout, string> =
        targetFamily target
        |> Result.bind (fun family ->
            match scalar with
            | CVoid -> Error "FFI002 C.Void has no value layout"
            | CChar
            | CSChar
            | CUChar
            | CBool -> Ok { CSize = 1; CAlignment = 1 }
            | CShort
            | CUShort -> Ok { CSize = 2; CAlignment = 2 }
            | CInt
            | CUInt
            | CFloat -> Ok { CSize = 4; CAlignment = 4 }
            | CLong
            | CULong ->
                if family = "windows-x64" then
                    Ok { CSize = 4; CAlignment = 4 }
                else
                    Ok { CSize = 8; CAlignment = 8 }
            | CLongLong
            | CULongLong
            | CSize
            | CSSize
            | CDouble -> Ok { CSize = 8; CAlignment = 8 }
            | CWChar ->
                if family = "windows-x64" then
                    Ok { CSize = 2; CAlignment = 2 }
                else
                    Ok { CSize = 4; CAlignment = 4 })

    let private alignUp value alignment =
        let remainder = value % alignment

        if remainder = 0 then
            value
        else
            value + alignment - remainder

    // Layout supports the three target triples selected above. Arrays check length/size
    // against Int32; aggregate offset/alignment arithmetic has no separate overflow or
    // recursion budget here. Pointer layout stops at the pointer rather than its pointee.
    let rec layout target value : Result<CValueLayout, string> =
        let aggregate representation members isUnion =
            let pack =
                match representation with
                | PackedCRepresentation value when value > 0 && value <= 16 && (value &&& (value - 1)) = 0 ->
                    Ok(Some value)
                | PackedCRepresentation _ -> Error "FFI003 unsupported C packing"
                | CRepresentation
                | TransparentRepresentation -> Ok None

            pack
            |> Result.bind (fun pack ->
                members
                |> List.fold
                    (fun state (_, member') ->
                        state
                        |> Result.bind (fun layouts ->
                            layout target member' |> Result.map (fun item -> item :: layouts)))
                    (Ok [])
                |> Result.bind (fun reversed ->
                    let layouts = List.rev reversed

                    if representation = TransparentRepresentation && layouts.Length <> 1 then
                        Error "FFI004 transparent representation requires one field"
                    elif layouts.IsEmpty then
                        Error "FFI005 empty C aggregates are unsupported"
                    else
                        let memberAlignment item =
                            match pack with
                            | Some limit -> min limit item.CAlignment
                            | None -> item.CAlignment

                        let alignment = layouts |> List.map memberAlignment |> List.max

                        let size =
                            if isUnion then
                                layouts
                                |> List.map _.CSize
                                |> List.max
                                |> (fun value -> alignUp value alignment)
                            else
                                layouts
                                |> List.fold (fun offset item -> alignUp offset (memberAlignment item) + item.CSize) 0
                                |> fun value -> alignUp value alignment

                        Ok { CSize = size; CAlignment = alignment }))

        match value with
        | CScalarValue scalar -> scalarLayout target scalar
        | CPointerValue _
        | CFunctionPointerValue _ -> targetFamily target |> Result.map (fun _ -> { CSize = 8; CAlignment = 8 })
        | CFixedArrayValue(element, length) ->
            layout target element
            |> Result.bind (fun item ->
                if
                    length > uint64 Int32.MaxValue
                    || uint64 item.CSize * length > uint64 Int32.MaxValue
                then
                    Error "FFI006 C array layout is unrepresentable"
                else
                    Ok
                        { CSize = item.CSize * int length
                          CAlignment = item.CAlignment })
        | CStructValue(_, representation, fields) -> aggregate representation fields false
        | CUnionValue(_, representation, fields) -> aggregate representation fields true
        | CUnsafeValue(name, _) -> Error $"FFI007 C ABI unsafe at '{name}'"

    let firstUnsafePath value =
        let rec visit path =
            function
            | CScalarValue CVoid -> Some(String.concat "." path + ": C.Void is not a value")
            | CScalarValue _
            | CPointerValue _
            | CFunctionPointerValue _ -> None
            | CFixedArrayValue(element, _) -> visit (path @ [ "[]" ]) element
            | CStructValue(name, CRepresentation, fields)
            | CStructValue(name, TransparentRepresentation, fields)
            | CStructValue(name, PackedCRepresentation _, fields)
            | CUnionValue(name, CRepresentation, fields)
            | CUnionValue(name, PackedCRepresentation _, fields) ->
                fields
                |> List.tryPick (fun (field, value) -> visit (path @ [ name; field ]) value)
            | CUnionValue(name, TransparentRepresentation, _) ->
                let namePath = String.concat "." (path @ [ name ])
                Some $"{namePath}: union cannot be transparent"
            | CUnsafeValue(name, _) -> Some(String.concat "." (path @ [ name ]))

        visit [] value

    let classify target convention value =
        if convention = WinApi && target.Triple <> "x86_64-pc-windows-msvc" then
            Error "FFI008 WinApi is supported only on Windows x64"
        else
            match firstUnsafePath value with
            | _ when value = CScalarValue CVoid ->
                Ok
                    { Layout = { CSize = 0; CAlignment = 1 }
                      Passing = CAbiIgnore
                      Convention = convention }
            | Some path -> Error $"FFI009 type is not CAbiSafe: {path}"
            | None ->
                layout target value
                |> Result.map (fun valueLayout ->
                    let rec homogeneousFloating =
                        function
                        | CScalarValue CFloat -> Some(4, 1UL)
                        | CScalarValue CDouble -> Some(8, 1UL)
                        | CFixedArrayValue(element, length) when length > 0UL ->
                            homogeneousFloating element
                            |> Option.map (fun (size, count) -> size, count * length)
                        | CStructValue(_, _, fields) when not fields.IsEmpty ->
                            fields
                            |> List.map (snd >> homogeneousFloating)
                            |> List.fold
                                (fun state item ->
                                    match state, item with
                                    | Some(0, 0UL), Some(nextSize, nextCount) -> Some(nextSize, nextCount)
                                    | Some(size, count), Some(nextSize, nextCount) when size = nextSize ->
                                        Some(size, count + nextCount)
                                    | _ -> None)
                                (Some(0, 0UL))
                            |> Option.bind (fun (size, count) -> if size = 0 then None else Some(size, count))
                        | _ -> None

                    let allFloating = homogeneousFloating value |> Option.isSome

                    let hasUnalignedPackedField =
                        match value with
                        | CStructValue(_, PackedCRepresentation pack, fields) ->
                            let mutable offset = 0

                            fields
                            |> List.exists (fun (_, field) ->
                                let fieldLayout = layout target field |> Result.defaultWith invalidOp
                                offset <- alignUp offset (min pack fieldLayout.CAlignment)
                                let unaligned = offset % fieldLayout.CAlignment <> 0
                                offset <- offset + fieldLayout.CSize
                                unaligned)
                        | _ -> false

                    let family = targetFamily target |> Result.defaultWith invalidOp

                    // These finite target-family rules choose lanes or indirect passing;
                    // they are the implemented classification subset, not a complete C ABI model.
                    let passing =
                        match value with
                        | CScalarValue(CFloat | CDouble) -> CAbiDirect [ "floating" ]
                        | CScalarValue _
                        | CPointerValue _
                        | CFunctionPointerValue _ -> CAbiDirect [ "integer" ]
                        | _ when family = "windows-x64" ->
                            if Set.contains valueLayout.CSize (Set.ofList [ 1; 2; 4; 8 ]) then
                                CAbiDirect [ "integer" ]
                            else
                                CAbiIndirect valueLayout.CAlignment
                        | _ when family = "aarch64" && allFloating ->
                            let _, lanes = homogeneousFloating value |> Option.get

                            if lanes <= 4UL then
                                CAbiDirect(List.replicate (int lanes) "floating")
                            else
                                CAbiIndirect valueLayout.CAlignment
                        | _ when family = "sysv-x64" && hasUnalignedPackedField -> CAbiIndirect valueLayout.CAlignment
                        | _ when valueLayout.CSize <= 16 ->
                            CAbiDirect(
                                List.replicate
                                    ((valueLayout.CSize + 7) / 8)
                                    (if allFloating then "floating" else "integer")
                            )
                        | _ -> CAbiIndirect valueLayout.CAlignment

                    { Layout = valueLayout
                      Passing = passing
                      Convention = convention })

    let unsafeReason strictMode (reason: string) =
        let normalized = reason.Trim().ToLowerInvariant()

        if String.IsNullOrWhiteSpace reason then
            Error "FFI010 unsafe reason is required"
        elif
            strictMode
            && Set.contains normalized (Set.ofList [ "unsafe"; "needed"; "ffi"; "fast"; "todo"; "trust me" ])
        then
            Error "FFI011 unsafe reason is not reviewable"
        else
            Ok(UnsafeReason reason)

    // authenticated is a caller-supplied result, not a signature check in this module.
    // Nonempty evidence and exact scope are retained in an opaque value for later checks.
    let grantRawFfi authenticated package modules receipt =
        if not authenticated || String.IsNullOrWhiteSpace receipt || Set.isEmpty modules then
            Error "FFI012 RawFfi authority requires an authenticated exact-module receipt"
        else
            Ok(RawFfiAuthority(package, modules, receipt))

    let authorizeModule package moduleName (RawFfiAuthority(owner, modules, _)) =
        owner = package && Set.contains moduleName modules

    let grantCanonicalStd authenticated package semantics receipt =
        if
            authenticated
            && not (Set.isEmpty semantics)
            && not (String.IsNullOrWhiteSpace receipt)
        then
            Some
                { Package = package
                  Semantics = semantics
                  Receipt = receipt }
        else
            None

    let authorizeCanonicalStd package semantic authority =
        authority.Package = package && Set.contains semantic authority.Semantics

    let canonicalSemantics package authority =
        if authority.Package = package then
            Some authority.Semantics
        else
            None

    let trustedFunctionKey package moduleName functionName =
        $"{package}/{moduleName}/function/{functionName}"

    let trustedMemberKey package moduleName ownerName functionName =
        $"{package}/{moduleName}/type/{ownerName}/member/{functionName}"

    let grantTrusted authenticated package primitives receipt =
        if not authenticated || String.IsNullOrWhiteSpace receipt || Map.isEmpty primitives then
            Error "FFI020 trusted authority requires an authenticated exact-declaration primitive receipt"
        else
            Ok(TrustedAuthority(package, primitives, receipt))

    let trustedPrimitive package declaration (TrustedAuthority(owner, primitives, _)) =
        if owner = package then
            Map.tryFind declaration primitives
        else
            None

    let trustedEvidence package declaration (TrustedAuthority(owner, primitives, receipt)) =
        if owner = package && Map.containsKey declaration primitives then
            Some receipt
        else
            None

    // Scope text names exactly what a grant authorizes: the owner package plus its
    // ordered modules, declaration roles or canonical semantics. The evidence receipt is
    // omitted because two grants of one scope authorize the same declarations; callers
    // that need the evidence itself (unsafe-map reporting) use trustedEvidence instead.
    let rawFfiScope (RawFfiAuthority(package, modules, _)) =
        package + "|" + String.concat "," modules

    let trustedScope (TrustedAuthority(package, primitives, _)) =
        primitives
        |> Map.toList
        |> List.map (fun (declaration, primitive) -> declaration + "=" + TrustedPrimitive.name primitive)
        |> String.concat ","
        |> fun roles -> package + "|" + roles

    let canonicalStdScope authority =
        authority.Package + "|" + String.concat "," authority.Semantics

    // Immutable transitions model Uninitialized -> Initialized -> Taken. Callers must
    // thread the returned state; these values do not enforce linear use in host F#.
    let emptyOut<'value> =
        { State = UninitializedState
          Value = None }

    let initializeOut value output =
        match output.State with
        | UninitializedState ->
            Ok
                { State = InitializedState
                  Value = Some value }
        | InitializedState -> Error "FFI013 out value is already initialized"
        | TakenState -> Error "FFI014 out value was already taken"

    let takeOut output =
        match output.State, output.Value with
        | InitializedState, Some value -> Ok(value, { State = TakenState; Value = None })
        | UninitializedState, _ -> Error "FFI015 cannot read an uninitialized out value"
        | TakenState, _ -> Error "FFI016 out value was already taken"
        | InitializedState, None -> Error "FFI017 invalid initialized out state"

    // This lower check verifies schema, nonempty evidence labels and required fact
    // presence only. TreatyVerifier adds declaration matching and native-evidence identity
    // checks; construction here does not authenticate bytes or prove all fact consistency.
    let verifyTreaty requirements treaty =
        if treaty.SchemaVersion <> "buk.ffi-treaty.v1" then
            Error [ "FFI018 unsupported treaty schema" ]
        elif
            treaty.Facts
            |> List.exists (fun fact ->
                String.IsNullOrWhiteSpace fact.Evidence.Identity
                || String.IsNullOrWhiteSpace fact.Evidence.Authority)
        then
            Error [ "FFI019 treaty fact lacks authenticated evidence identity" ]
        else
            let has predicate =
                treaty.Facts |> List.exists (fun item -> predicate item.Fact)

            let missing =
                requirements
                |> List.choose (fun requirement ->
                    let satisfied =
                        match requirement with
                        | NeedsParameterNullability index ->
                            has (function
                                | ParameterNullability(value, _) -> value = index
                                | _ -> false)
                        | NeedsResultNullability ->
                            has (function
                                | ResultNullability _ -> true
                                | _ -> false)
                        | NeedsParameterDisposition(index, outcome) ->
                            has (function
                                | ParameterDisposition(value, edge, _) -> value = index && edge = outcome
                                | _ -> false)
                        | NeedsResultOwnership ->
                            has (function
                                | ResultOwnership _ -> true
                                | _ -> false)
                        | NeedsOutInitialization(index, outcome) ->
                            has (function
                                | InitializesOut(value, edge) -> value = index && edge = outcome
                                | _ -> false)
                        | NeedsBufferLength index ->
                            has (function
                                | BufferLength(buffer, _) -> buffer = index
                                | _ -> false)
                        | NeedsBorrowedBacking ->
                            has (function
                                | BorrowedBacking _ -> true
                                | _ -> false)
                        | NeedsRetention ->
                            has (function
                                | TreatyRetainedUntil _ -> true
                                | _ -> false)
                        | NeedsCleanup ->
                            has (function
                                | CleanupWith _ -> true
                                | _ -> false)
                        | NeedsErrorConvention ->
                            has (function
                                | ErrorConvention _ -> true
                                | _ -> false)
                        | NeedsBlocking ->
                            has (function
                                | Blocking _ -> true
                                | _ -> false)
                        | NeedsAffinity ->
                            has (function
                                | Affinity _ -> true
                                | _ -> false)
                        | NeedsCallbackPolicy ->
                            has (function
                                | CallbackPolicy _ -> true
                                | _ -> false)
                        | NeedsCallbackUnregister ->
                            has (function
                                | CallbackUnregister _ -> true
                                | _ -> false)
                        | NeedsCallbackPanicContainment ->
                            has (function
                                | CallbackPanic _ -> true
                                | _ -> false)

                    if satisfied then None else Some(sprintf "%A" requirement))

            if missing.IsEmpty then
                Ok(VerifiedFfiTreaty treaty)
            else
                Error missing

    let treaty (VerifiedFfiTreaty treaty) = treaty
