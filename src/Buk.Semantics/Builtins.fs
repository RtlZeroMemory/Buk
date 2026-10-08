// What this file is:
// Builtin identities and canonical source type/protocol role contracts.
// What it does:
// Maps stable spellings and keys to identities, arities, primitive layouts and named roles.
// Why and how:
// Owner/shape tables describe expected declarations; callers authenticate their provenance
// before using extracted field/case IDs. Local numeric IDs are not stable external keys.

namespace Buk.Semantics

open Buk.Base

type BuiltinTypeIdentity =
    | I8
    | I16
    | I32
    | I64
    | ISize
    | U8
    | U16
    | U32
    | U64
    | USize
    | F32
    | F64
    | Bool
    | Rune
    | Unit
    | StringView
    | Allocator
    | AllocError
    | Box
    | View
    | MutView
    | Span
    | MutableSpan
    | List
    | SmallList
    | SmallListIterator
    | OwnedArray
    | Shared
    | Weak
    | Atomic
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
    | Ptr
    | MutPtr
    | NullablePtr
    | NullableMutPtr
    | Out
    | OutPtr
    | Uninit

// BuiltinTypeIdentity is the shared name/key/arity and primitive-layout table; it returns
// identities rather than allocating TypeIds, and nonprimitive layouts stay with their owners.
[<RequireQualifiedAccess>]
module BuiltinTypeIdentity =
    let all =
        [ I8, "i8"
          I16, "i16"
          I32, "i32"
          I64, "i64"
          ISize, "isize"
          U8, "u8"
          U16, "u16"
          U32, "u32"
          U64, "u64"
          USize, "usize"
          F32, "f32"
          F64, "f64"
          Bool, "bool"
          Rune, "Rune"
          Unit, "Unit"
          StringView, "StringView"
          Allocator, "Allocator"
          AllocError, "AllocError"
          Box, "Box"
          View, "View"
          MutView, "MutView"
          Span, "Span"
          MutableSpan, "MutableSpan"
          List, "List"
          SmallList, "SmallList"
          SmallListIterator, "SmallListIterator"
          OwnedArray, "OwnedArray"
          Shared, "Shared"
          Weak, "Weak"
          Atomic, "Atomic"
          CVoid, "C.Void"
          CChar, "C.Char"
          CSChar, "C.SChar"
          CUChar, "C.UChar"
          CShort, "C.Short"
          CUShort, "C.UShort"
          CInt, "C.Int"
          CUInt, "C.UInt"
          CLong, "C.Long"
          CULong, "C.ULong"
          CLongLong, "C.LongLong"
          CULongLong, "C.ULongLong"
          CSize, "C.Size"
          CSSize, "C.SSize"
          CFloat, "C.Float"
          CDouble, "C.Double"
          CWChar, "C.WChar"
          CBool, "C.Bool"
          Ptr, "Ptr"
          MutPtr, "MutPtr"
          NullablePtr, "NullablePtr"
          NullableMutPtr, "NullableMutPtr"
          Out, "Out"
          OutPtr, "OutPtr"
          Uninit, "Uninit" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    /// The namespace qualifiers of dotted builtin spellings: `C` in `C.Size`. A qualifier is
    /// no type itself, but the compiler owns every identity under it, so declaring the bare
    /// qualifier would give `C.Size` two meanings.
    let qualifiers =
        all
        |> List.choose (fun (_, spelling) ->
            match spelling.IndexOf '.' with
            | -1 -> None
            | dot -> Some(spelling.Substring(0, dot)))
        |> List.distinct

    let isQualifier name = List.contains name qualifiers

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity = "buk.builtin/" + name identity

    // Index canonical spellings once; a negative projected key must not construct
    // every builtin key and rescan the identity table for each candidate.
    let private identitiesByStableKey =
        all
        |> List.map (fun (identity, _) -> stableKey identity, identity)
        |> Map.ofList

    let tryParseStableKey key = Map.tryFind key identitiesByStableKey

    let arity =
        function
        | Box
        | View
        | MutView
        | Span
        | MutableSpan
        | List
        | SmallListIterator
        | OwnedArray
        | Shared
        | Weak
        | Atomic
        | Ptr
        | MutPtr
        | NullablePtr
        | NullableMutPtr
        | Out
        | OutPtr
        | Uninit -> 1
        | SmallList -> 2
        | _ -> 0

    /// The ordinary integer set with its width in bits and signedness. `isize` and `usize`
    /// have the target pointer width; the admitted targets are 64-bit.
    let integerShape pointerBits =
        function
        | I8 -> Some(8, true)
        | I16 -> Some(16, true)
        | I32 -> Some(32, true)
        | I64 -> Some(64, true)
        | ISize -> Some(pointerBits, true)
        | U8 -> Some(8, false)
        | U16 -> Some(16, false)
        | U32 -> Some(32, false)
        | U64 -> Some(64, false)
        | USize -> Some(pointerBits, false)
        | _ -> None

    /// A Rune is one Unicode scalar value: at most U+10FFFF and outside the surrogates.
    let maximumRuneScalar = 0x10FFFFUL
    let firstSurrogate = 0xD800UL
    let lastSurrogate = 0xDFFFUL

    let isRuneScalar (value: uint64) =
        value <= maximumRuneScalar && (value < firstSurrogate || value > lastSurrogate)

    /// The pointer width of every admitted target; isize and usize take this width.
    let admittedPointerBits = 64

    // Constant forms: an i32 constant is only i32; every other signed width carries an
    // in-range i64 constant; unsigned widths and Rune carry an in-range u64 constant.
    let private constantPointerBits = admittedPointerBits

    let signedConstantFits identity (value: int64) =
        identity <> I32
        && match integerShape constantPointerBits identity with
           | Some(64, true) -> true
           | Some(bits, true) -> value >= -(1L <<< (bits - 1)) && value < (1L <<< (bits - 1))
           | _ -> false

    let unsignedConstantFits identity (value: uint64) =
        match integerShape constantPointerBits identity with
        | Some(64, false) -> true
        | Some(bits, false) -> value < (1UL <<< bits)
        | Some _ -> false
        | None -> identity = Rune && isRuneScalar value

    let primitiveLayout pointerBits =
        function
        | F32 -> Some(4UL, 4)
        | F64 -> Some(8UL, 8)
        | I32
        | U32
        | Rune
        | AllocError -> Some(4UL, 4)
        | I64
        | U64 -> Some(8UL, 8)
        | I8
        | U8
        | Bool -> Some(1UL, 1)
        | I16
        | U16 -> Some(2UL, 2)
        | ISize
        | USize -> Some(uint64 (pointerBits / 8), pointerBits / 8)
        | Unit -> Some(0UL, 1)
        | StringView
        | Allocator -> Some(uint64 (pointerBits / 4), pointerBits / 8)
        | _ -> None

type BuiltinProtocolIdentity =
    | Allocator
    | Iterator
    | From
    | Result
    | Never
    | Rejected
    | Option

// BuiltinProtocolIdentity maps the finite builtin protocol names and reserves the allocator
// interface ID; stable protocol keys avoid exporting that local numeric convention.
[<RequireQualifiedAccess>]
module BuiltinProtocolIdentity =
    let all =
        [ Allocator, "Allocator"
          Iterator, "Iterator"
          From, "From"
          Result, "Result"
          Never, "Never"
          Rejected, "Rejected"
          Option, "Option" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity = "buk.protocol/" + name identity

    let is identity spelling = tryParse spelling = Some identity
    let allocatorInterfaceId = InterfaceId.create 0

type BuiltinPredicateIdentity =
    | Copy
    | MustDrop

// BuiltinPredicateIdentity names the structural predicates a generic bound may state
// (decisions GC4, BF-G3). A predicate is no declaration and no interface: nothing conforms to
// it and nothing derives it. It reserves one interface ID so a bound is an ordinary constraint
// row, and its namespaced stable key (`buk.builtin/predicate/<name>`) is what a projected row
// carries. `Copy` is a proof the argument must satisfy; `MustDrop` is a permission every
// argument satisfies: without it a parameter admits only arguments with no cleanup obligation.
[<RequireQualifiedAccess>]
module BuiltinPredicateIdentity =
    let all = [ Copy, "Copy"; MustDrop, "MustDrop" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity =
        "buk.builtin/predicate/" + name identity

    let tryParseStableKey key =
        all
        |> List.tryPick (fun (identity, _) -> if stableKey identity = key then Some identity else None)

    let isPredicateKey key = tryParseStableKey key |> Option.isSome

    /// The reserved interface ID of the Copy predicate; declared interfaces start after the
    /// reserved predicate IDs.
    let copyInterfaceId = InterfaceId.create 1

    /// The reserved interface ID of the MustDrop permission (decision BF-G3).
    let mustDropInterfaceId = InterfaceId.create 2

    let interfaceId =
        function
        | Copy -> copyInterfaceId
        | MustDrop -> mustDropInterfaceId

    let tryInterface interfaceId' =
        all
        |> List.tryPick (fun (identity, _) ->
            if interfaceId identity = interfaceId' then
                Some identity
            else
                None)

    let isPredicate interfaceId' =
        tryInterface interfaceId' |> Option.isSome

/// The interface IDs the compiler reserves for builtin bounds (the Allocator protocol and the
/// structural predicates) with the stable key a projected constraint row names them by.
[<RequireQualifiedAccess>]
module BuiltinBoundIdentity =
    let all =
        (BuiltinProtocolIdentity.allocatorInterfaceId, BuiltinTypeIdentity.stableKey BuiltinTypeIdentity.Allocator)
        :: (BuiltinPredicateIdentity.all
            |> List.map (fun (identity, _) ->
                BuiltinPredicateIdentity.interfaceId identity, BuiltinPredicateIdentity.stableKey identity))

    let tryInterface key =
        all
        |> List.tryPick (fun (id, candidate) -> if candidate = key then Some id else None)

    let tryKey interfaceId =
        all
        |> List.tryPick (fun (id, key) -> if id = interfaceId then Some key else None)

    /// The first interface ID a declared interface may take.
    let firstDeclared = 1 + (all |> List.map (fst >> InterfaceId.value) |> List.max)

type AuthenticatedTypeIdentity =
    | OptionType
    | ResultType
    | NeverType
    | RejectedType
    | CapacityErrorType
    | BoundsErrorType
    | DisjointIndexErrorType
    | OrderingType
    | NumericConversionErrorType
    | LoadOrderType
    | StoreOrderType
    | RmwOrderType
    | CompareFailureOrderType
    | CompareExchangeType
    | WeakCompareExchangeType
    | HashStateType
    | RangeType
    | RangeInclusiveType
    | RangeIterType
    | ErrorOutputType
    | FormatValueType
    | FormatPairType
    | FormatSpecValueType

type AuthenticatedTypeKind =
    | AuthenticatedStruct
    | AuthenticatedUnion
    | AuthenticatedEnum
    | AuthenticatedOpaque

type AuthenticatedFieldType =
    | GenericArgument of int
    | BuiltinField of BuiltinTypeIdentity

type AuthenticatedTypeShape =
    { GenericParameters: string list
      Kind: AuthenticatedTypeKind
      Fields: (string * AuthenticatedFieldType) list
      Cases: (string * int list) list }

// AuthenticatedTypeIdentity describes canonical owner keys and expected shapes; lookup
// matches ownership spelling but does not verify a package receipt or a supplied shape.
[<RequireQualifiedAccess>]
module AuthenticatedTypeIdentity =
    let private owners =
        [ OptionType, "Buk.Std.Kernel", "Std.Kernel", "Option"
          ResultType, "Buk.Std.Kernel", "Std.Kernel", "Result"
          NeverType, "Buk.Std.Kernel", "Std.Kernel", "Never"
          RejectedType, "Buk.Std.Kernel", "Std.Kernel", "Rejected"
          CapacityErrorType, "Buk.Std.Kernel", "Std.Kernel", "CapacityError"
          BoundsErrorType, "Buk.Std.Memory", "Std.Memory", "BoundsError"
          DisjointIndexErrorType, "Buk.Std.Kernel", "Std.Kernel", "DisjointIndexError"
          OrderingType, "Buk.Std.Kernel", "Std.Kernel", "Ordering"
          NumericConversionErrorType, "Buk.Std.Kernel", "Std.Kernel", "NumericConversionError"
          LoadOrderType, "Buk.Std.Sync", "Std.Sync", "LoadOrder"
          StoreOrderType, "Buk.Std.Sync", "Std.Sync", "StoreOrder"
          RmwOrderType, "Buk.Std.Sync", "Std.Sync", "RmwOrder"
          CompareFailureOrderType, "Buk.Std.Sync", "Std.Sync", "CompareFailureOrder"
          CompareExchangeType, "Buk.Std.Sync", "Std.Sync", "CompareExchange"
          WeakCompareExchangeType, "Buk.Std.Sync", "Std.Sync", "WeakCompareExchange"
          HashStateType, "Buk.Std.Kernel", "Std.Kernel", "HashState"
          RangeType, "Buk.Std.Kernel", "Std.Kernel", "Range"
          RangeInclusiveType, "Buk.Std.Kernel", "Std.Kernel", "RangeInclusive"
          RangeIterType, "Buk.Std.Kernel", "Std.Kernel", "RangeIter"
          ErrorOutputType, "Buk.Std.Platform", "Std.Platform", "ErrorOutput"
          FormatValueType, "Buk.Std.Kernel", "Std.Kernel.Format", "FormatValue"
          FormatPairType, "Buk.Std.Kernel", "Std.Kernel.Format", "FormatPair"
          FormatSpecValueType, "Buk.Std.Kernel", "Std.Kernel.Format", "FormatSpecValue" ]

    let tryLocal package moduleName name =
        owners
        |> List.tryPick (fun (identity, expectedPackage, expectedModule, expectedName) ->
            if package = expectedPackage && moduleName = expectedModule && name = expectedName then
                Some identity
            else
                None)

    let tryStableKey key =
        owners
        |> List.tryPick (fun (identity, package, moduleName, name) ->
            if key = $"{package}/{moduleName}/type/{name}" then
                Some identity
            else
                None)

    let all = owners |> List.map (fun (identity, _, _, _) -> identity)

    let stableKey identity =
        owners
        |> List.pick (fun (candidate, package, moduleName, name) ->
            if candidate = identity then
                Some $"{package}/{moduleName}/type/{name}"
            else
                None)

    let fieldSourceType (shape: AuthenticatedTypeShape) =
        function
        | GenericArgument index -> shape.GenericParameters[index]
        | BuiltinField identity -> BuiltinTypeIdentity.name identity

    let shape =
        function
        | FormatValueType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedStruct
              Fields = [ "Value", GenericArgument 0 ]
              Cases = [] }
        | FormatSpecValueType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedStruct
              Fields =
                [ "Value", GenericArgument 0
                  "Width", BuiltinField USize
                  "Alignment", BuiltinField U8
                  "Style", BuiltinField U8
                  "Precision", BuiltinField USize
                  "Radix", BuiltinField U64 ]
              Cases = [] }
        | FormatPairType ->
            { GenericParameters = [ "A"; "B" ]
              Kind = AuthenticatedStruct
              Fields = [ "First", GenericArgument 0; "Second", GenericArgument 1 ]
              Cases = [] }
        | OptionType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedUnion
              Fields = []
              Cases = [ "None", []; "Some", [ 0 ] ] }
        | ResultType ->
            { GenericParameters = [ "T"; "E" ]
              Kind = AuthenticatedUnion
              Fields = []
              Cases = [ "Ok", [ 0 ]; "Err", [ 1 ] ] }
        | ErrorOutputType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Standard", [] ] }
        | NeverType ->
            { GenericParameters = []
              Kind = AuthenticatedUnion
              Fields = []
              Cases = [] }
        | RejectedType ->
            { GenericParameters = [ "T"; "E" ]
              Kind = AuthenticatedStruct
              Fields = [ "Value", GenericArgument 0; "Error", GenericArgument 1 ]
              Cases = [] }
        | CapacityErrorType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Full", [] ] }
        | BoundsErrorType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "OutOfBounds", [] ] }
        | DisjointIndexErrorType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "OutOfBounds", []; "Duplicate", [] ] }
        | OrderingType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Less", []; "Equal", []; "Greater", [] ] }
        | NumericConversionErrorType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "OutOfRange", []; "InvalidDiscriminant", []; "UndeclaredBits", [] ] }
        | LoadOrderType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Relaxed", []; "Acquire", []; "SeqCst", [] ] }
        | StoreOrderType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Relaxed", []; "Release", []; "SeqCst", [] ] }
        | RmwOrderType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Relaxed", []; "Acquire", []; "Release", []; "AcqRel", []; "SeqCst", [] ] }
        | CompareFailureOrderType ->
            { GenericParameters = []
              Kind = AuthenticatedEnum
              Fields = []
              Cases = [ "Relaxed", []; "Acquire", []; "SeqCst", [] ] }
        | CompareExchangeType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedUnion
              Fields = []
              Cases = [ "Exchanged", [ 0 ]; "Mismatch", [ 0 ] ] }
        | WeakCompareExchangeType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedUnion
              Fields = []
              Cases = [ "Exchanged", [ 0 ]; "Mismatch", [ 0 ]; "Spurious", [ 0 ] ] }
        | HashStateType ->
            { GenericParameters = []
              Kind = AuthenticatedOpaque
              Fields = []
              Cases = [] }
        | RangeType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedStruct
              Fields = [ "Start", GenericArgument 0; "End", GenericArgument 0 ]
              Cases = [] }
        | RangeInclusiveType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedStruct
              Fields = [ "Start", GenericArgument 0; "Last", GenericArgument 0 ]
              Cases = [] }
        | RangeIterType ->
            { GenericParameters = [ "T" ]
              Kind = AuthenticatedStruct
              Fields =
                [ "NextValue", GenericArgument 0
                  "Stop", GenericArgument 0
                  "Step", BuiltinField USize
                  "Ascending", BuiltinField Bool
                  "Exhausted", BuiltinField Bool ]
              Cases = [] }

type AuthenticatedProtocolIdentity =
    | FromProtocol
    | TryFromProtocol
    | IteratorProtocol
    | DischargeProtocol
    | EqProtocol
    | HashProtocol
    | OrdProtocol
    | DisplayFormatProtocol
    | TextWriterProtocol

type OptionSemanticRoles =
    { TypeId: TypeId
      NoneCase: CaseId
      SomeCase: CaseId
      SomeField: FieldId }

type RuntimeHostSemanticRoles =
    { ConfigType: TypeId
      ConfigRepresentationType: TypeId
      ConfigRepresentationField: FieldId
      WorkerCountField: FieldId
      QueueCapacityField: FieldId
      FrameCapacityField: FieldId
      FrameBytesField: FieldId
      RunErrorType: TypeId
      StartErrorCase: CaseId
      StartErrorField: FieldId
      BodyErrorCase: CaseId
      BodyErrorField: FieldId
      CapacityErrorCase: CaseId
      CapacityErrorField: FieldId
      PanicErrorCase: CaseId
      PanicErrorField: FieldId
      CapacityErrorType: TypeId
      FrameSlotsExhaustedCase: CaseId
      FrameTooLargeCase: CaseId }

// OptionSemanticRoles extracts exact None/Some case and payload IDs from checked rows;
// rejecting duplicate or malformed rows keeps downstream code independent of case order.
[<RequireQualifiedAccess>]
module OptionSemanticRoles =
    let payloadPath =
        (AuthenticatedTypeIdentity.shape OptionType).Cases
        |> List.choose (fun (name, fields) -> if fields.Length = 1 then Some name else None)

    let tryCreate typeId cases =
        match cases |> List.groupBy (fun (name, _, _) -> name) |> Map.ofList with
        | roles when roles.Count = 2 && roles.ContainsKey "None" && roles.ContainsKey "Some" ->
            match roles["None"], roles["Some"] with
            | [ _, noneCase, None ], [ _, someCase, Some someField ] ->
                Some
                    { TypeId = typeId
                      NoneCase = noneCase
                      SomeCase = someCase
                      SomeField = someField }
            | _ -> None
        | _ -> None

// RuntimeHostSemanticRoles extracts exact named config/error slots; each expected row must
// occur once with the required payload form, while upstream owners verify semantic types.
[<RequireQualifiedAccess>]
module RuntimeHostSemanticRoles =
    let private exact key expected rows =
        let grouped = rows |> List.groupBy key |> Map.ofList

        if
            grouped.Count = List.length expected
            && expected |> List.forall grouped.ContainsKey
        then
            expected
            |> List.map (fun name -> grouped[name] |> List.tryExactlyOne)
            |> List.fold
                (fun state value ->
                    state
                    |> Option.bind (fun values -> value |> Option.map (fun row -> row :: values)))
                (Some [])
            |> Option.map List.rev
        else
            None

    let tryCreate
        configType
        representationType
        representationField
        configFields
        runErrorType
        runErrorCases
        capacityCases
        =
        match
            exact fst [ "Workers"; "QueueCapacity"; "FrameCapacity"; "FrameBytes" ] configFields,
            exact (fun (name, _, _) -> name) [ "Start"; "Body"; "Capacity"; "Panicked" ] runErrorCases,
            exact (fun (name, _, _) -> name) [ "FrameSlotsExhausted"; "FrameTooLarge" ] capacityCases
        with
        | Some [ (_, workers); (_, queue); (_, frameCapacity); (_, frameBytes) ],
          Some [ (_, startCase, Some(startField, _))
                 (_, bodyCase, Some(bodyField, _))
                 (_, capacityCase, Some(capacityField, capacityType))
                 (_, panicCase, Some(panicField, _)) ],
          Some [ (_, slotsCase, true); (_, tooLargeCase, true) ] ->
            Some
                { ConfigType = configType
                  ConfigRepresentationType = representationType
                  ConfigRepresentationField = representationField
                  WorkerCountField = workers
                  QueueCapacityField = queue
                  FrameCapacityField = frameCapacity
                  FrameBytesField = frameBytes
                  RunErrorType = runErrorType
                  StartErrorCase = startCase
                  StartErrorField = startField
                  BodyErrorCase = bodyCase
                  BodyErrorField = bodyField
                  CapacityErrorCase = capacityCase
                  CapacityErrorField = capacityField
                  PanicErrorCase = panicCase
                  PanicErrorField = panicField
                  CapacityErrorType = capacityType
                  FrameSlotsExhaustedCase = slotsCase
                  FrameTooLargeCase = tooLargeCase }
        | _ -> None

// AuthenticatedProtocolIdentity maps canonical protocol owners to stable keys so consumers
// share identity rules; package authentication and signature validation remain upstream.
[<RequireQualifiedAccess>]
module AuthenticatedProtocolIdentity =
    // IEEE equality is not reflexive for NaNs; order operators are partial.
    let admitsFloatTarget =
        function
        | EqProtocol
        | OrdProtocol -> false
        | _ -> true

    let private owners =
        [ FromProtocol, "Buk.Std.Kernel", "Std.Kernel", "From"
          TryFromProtocol, "Buk.Std.Kernel", "Std.Kernel", "TryFrom"
          IteratorProtocol, "Buk.Std.Kernel", "Std.Kernel", "Iterator"
          DischargeProtocol, "Buk.Std.Kernel", "Std.Kernel", "Discharge"
          EqProtocol, "Buk.Std.Kernel", "Std.Kernel", "Eq"
          HashProtocol, "Buk.Std.Kernel", "Std.Kernel", "Hash"
          OrdProtocol, "Buk.Std.Kernel", "Std.Kernel", "Ord"
          DisplayFormatProtocol, "Buk.Std.Kernel", "Std.Kernel.Format", "DisplayFormat"
          TextWriterProtocol, "Buk.Std.Kernel", "Std.Kernel.Format", "TextWriter" ]

    let tryLocal package moduleName name =
        owners
        |> List.tryPick (fun (identity, expectedPackage, expectedModule, expectedName) ->
            if package = expectedPackage && moduleName = expectedModule && name = expectedName then
                Some identity
            else
                None)

    let tryStableKey key =
        owners
        |> List.tryPick (fun (identity, package, moduleName, name) ->
            if key = $"{package}/{moduleName}/interface/{name}" then
                Some identity
            else
                None)

    let all = owners |> List.map (fun (identity, _, _, _) -> identity)

    let stableKey identity =
        owners
        |> List.pick (fun (candidate, package, moduleName, name) ->
            if candidate = identity then
                Some $"{package}/{moduleName}/interface/{name}"
            else
                None)
