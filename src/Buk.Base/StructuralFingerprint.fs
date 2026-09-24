// What this file is:
// StructuralFingerprint, the complete content-identity owner for immutable compiler values.
// What it does:
// Streams a deterministic, prefix-free binary encoding of F# records, unions, tuples, lists,
// arrays, options, maps, sets, strings and primitives into one SHA-256 ContentHash.
// Why and how:
// `sprintf "%A"` prints only a prefix of long collections, so values that differ past its
// print limit shared an identity and a forged CodegenReady body could match its admitted
// fingerprint. This walker encodes every node with an explicit type reference, union case
// tag and collection length. An explicit work stack keeps deep values off the call stack,
// and a node bound fails closed on cyclic or unexpectedly large values instead of hashing
// a partial encoding. Reflection readers are cached per CLR type for the process lifetime;
// the cache holds metadata only, never compilation values.
namespace Buk.Base

open System
open System.Buffers.Binary
open System.Collections
open System.Collections.Concurrent
open System.Collections.Generic
open System.Numerics
open System.Reflection
open System.Security.Cryptography
open Microsoft.FSharp.Reflection

[<RequireQualifiedAccess>]
module StructuralFingerprint =
    /// Maximum nodes encoded for one value. The largest value fingerprinted while building
    /// dogfood/Rift (a CodegenReady MIR body with its authority) encodes about 71 thousand
    /// nodes, so this leaves three orders of magnitude of headroom. Exceeding it means a cyclic
    /// graph or a runaway value, which is an invariant failure, not a hash input.
    [<Literal>]
    let MaximumNodes = 100_000_000L

    // How one CLR runtime type is encoded. `Type` is the canonical type written into the
    // stream: union case subclasses normalize to their declaring union type.
    type private Shape =
        | Boolean
        | Character
        | SignedInteger of (obj -> int64)
        | UnsignedInteger of (obj -> uint64)
        | Single
        | Double
        | DecimalNumber
        | BigInteger
        | Text
        | Bytes
        | Enumeration of Type * signed: bool
        | Sequence of Type
        | Record of Type * (obj -> obj array)
        | Union of Type * (obj -> int) * (obj -> obj array) array
        | Tuple of Type * (obj -> obj array)
        | KeyValue of Type * PropertyInfo * PropertyInfo

    // Stream tags. Every node begins with Null or a type reference; the type's shape then
    // fixes how many bytes/children follow, so concatenated children stay unambiguous.
    [<Literal>]
    let private NullTag = 0uy

    [<Literal>]
    let private NewTypeTag = 1uy

    [<Literal>]
    let private KnownTypeTag = 2uy

    let private shapes = ConcurrentDictionary<Type, Shape>()

    let private isGeneric (definition: Type) (candidate: Type) =
        candidate.IsGenericType && candidate.GetGenericTypeDefinition() = definition

    // F# compiles union cases with fields to nested subclasses of the union type. Walk to the
    // declaring union so every case of one union shares a type reference and a tag reader.
    let rec private declaringUnion (candidate: Type) =
        match candidate.BaseType with
        | null -> candidate
        | parent when FSharpType.IsUnion(parent, true) -> declaringUnion parent
        | _ -> candidate

    let private classify (runtimeType: Type) =
        if runtimeType = typeof<bool> then
            Boolean
        elif runtimeType = typeof<char> then
            Character
        elif runtimeType = typeof<sbyte> then
            SignedInteger(fun value -> int64 (unbox<sbyte> value))
        elif runtimeType = typeof<int16> then
            SignedInteger(fun value -> int64 (unbox<int16> value))
        elif runtimeType = typeof<int> then
            SignedInteger(fun value -> int64 (unbox<int> value))
        elif runtimeType = typeof<int64> then
            SignedInteger unbox<int64>
        elif runtimeType = typeof<nativeint> then
            SignedInteger(fun value -> int64 (unbox<nativeint> value))
        elif runtimeType = typeof<byte> then
            UnsignedInteger(fun value -> uint64 (unbox<byte> value))
        elif runtimeType = typeof<uint16> then
            UnsignedInteger(fun value -> uint64 (unbox<uint16> value))
        elif runtimeType = typeof<uint32> then
            UnsignedInteger(fun value -> uint64 (unbox<uint32> value))
        elif runtimeType = typeof<uint64> then
            UnsignedInteger unbox<uint64>
        elif runtimeType = typeof<unativeint> then
            UnsignedInteger(fun value -> uint64 (unbox<unativeint> value))
        elif runtimeType = typeof<float32> then
            Single
        elif runtimeType = typeof<float> then
            Double
        elif runtimeType = typeof<decimal> then
            DecimalNumber
        elif runtimeType = typeof<bigint> then
            BigInteger
        elif runtimeType = typeof<string> then
            Text
        elif runtimeType = typeof<byte array> then
            Bytes
        elif runtimeType.IsEnum then
            let signed =
                match Type.GetTypeCode(Enum.GetUnderlyingType runtimeType) with
                | TypeCode.SByte
                | TypeCode.Int16
                | TypeCode.Int32
                | TypeCode.Int64 -> true
                | _ -> false

            Enumeration(runtimeType, signed)
        elif runtimeType.IsSZArray then
            Sequence runtimeType
        // Lists are unions structurally; encoding them as sequences keeps long lists flat
        // instead of one nested node per cons cell. Map, Set and ResizeArray enumerate in a
        // deterministic order (key order or insertion order of an immutable snapshot).
        elif
            isGeneric typedefof<list<obj>> runtimeType
            || isGeneric typedefof<Map<int, obj>> runtimeType
            || isGeneric typedefof<Set<int>> runtimeType
            || isGeneric typedefof<ResizeArray<obj>> runtimeType
        then
            Sequence runtimeType
        elif isGeneric typedefof<KeyValuePair<obj, obj>> runtimeType then
            KeyValue(runtimeType, runtimeType.GetProperty "Key", runtimeType.GetProperty "Value")
        elif FSharpType.IsTuple runtimeType then
            Tuple(runtimeType, FSharpValue.PreComputeTupleReader runtimeType)
        elif FSharpType.IsRecord(runtimeType, true) then
            Record(runtimeType, FSharpValue.PreComputeRecordReader(runtimeType, true))
        else
            let union = declaringUnion runtimeType

            if FSharpType.IsUnion(union, true) then
                let readers =
                    FSharpType.GetUnionCases(union, true)
                    |> Array.map (fun case -> FSharpValue.PreComputeUnionReader(case, true))

                Union(union, FSharpValue.PreComputeUnionTagReader(union, true), readers)
            else
                // Unordered collections, functions and arbitrary classes have no deterministic
                // structural identity here. Refuse them rather than hashing reference identity.
                invalidOp $"structural fingerprint does not support values of type '{runtimeType.FullName}'"

    let private shapeOf (runtimeType: Type) =
        shapes.GetOrAdd(runtimeType, Func<Type, Shape>(classify))

    // Assembly-qualified names would tie persisted identities (locks, grants) to assembly
    // versions. Namespace-qualified names with recursively named generic arguments identify
    // the shape without that coupling; nested types keep the CLR '+' separator.
    let rec private stableName (value: Type) : string =
        if value.IsArray then
            stableName (value.GetElementType()) + "[]"
        elif value.IsGenericType then
            let arguments =
                value.GetGenericArguments() |> Array.map stableName |> String.concat ","

            $"{value.GetGenericTypeDefinition().FullName}[{arguments}]"
        else
            value.FullName

    let private names = ConcurrentDictionary<Type, string>()

    // Walk-local encoder state: a buffered SHA-256 stream and the first-use index of each
    // canonical type. Both live for exactly one `ofValue` call.
    type private Encoder =
        { Hash: IncrementalHash
          Buffer: byte array
          mutable Used: int
          Types: Dictionary<Type, int> }

    let private flush encoder =
        if encoder.Used > 0 then
            encoder.Hash.AppendData(encoder.Buffer, 0, encoder.Used)
            encoder.Used <- 0

    let private reserve encoder count =
        if encoder.Used + count > encoder.Buffer.Length then
            flush encoder

    let private writeByte encoder (value: byte) =
        reserve encoder 1
        encoder.Buffer[encoder.Used] <- value
        encoder.Used <- encoder.Used + 1

    // Unsigned LEB128: lengths, tags and type indexes are small, and the encoding is
    // self-delimiting, so adjacent fields cannot be re-split into different values.
    let private writeLength encoder (value: uint64) =
        let mutable remaining = value

        while remaining >= 0x80UL do
            writeByte encoder (byte (remaining &&& 0x7FUL) ||| 0x80uy)
            remaining <- remaining >>> 7

        writeByte encoder (byte remaining)

    let private writeUInt64 encoder (value: uint64) =
        reserve encoder 8
        BinaryPrimitives.WriteUInt64LittleEndian(Span<byte>(encoder.Buffer, encoder.Used, 8), value)
        encoder.Used <- encoder.Used + 8

    let private writeBytes encoder (bytes: byte array) =
        writeLength encoder (uint64 bytes.Length)
        flush encoder
        encoder.Hash.AppendData bytes

    // Strings are UTF-16 code units, not UTF-8: lone surrogates must stay distinct instead
    // of collapsing into the same replacement character.
    let private writeText encoder (value: string) =
        writeLength encoder (uint64 value.Length)

        for character in value do
            reserve encoder 2
            BinaryPrimitives.WriteUInt16LittleEndian(Span<byte>(encoder.Buffer, encoder.Used, 2), uint16 character)
            encoder.Used <- encoder.Used + 2

    let private writeType encoder (canonical: Type) =
        match encoder.Types.TryGetValue canonical with
        | true, index ->
            writeByte encoder KnownTypeTag
            writeLength encoder (uint64 index)
        | false, _ ->
            encoder.Types.Add(canonical, encoder.Types.Count)
            writeByte encoder NewTypeTag
            writeText encoder (names.GetOrAdd(canonical, Func<Type, string>(stableName)))

    let private canonicalType shape (runtimeType: Type) =
        match shape with
        | Record(value, _)
        | Union(value, _, _)
        | Tuple(value, _)
        | KeyValue(value, _, _)
        | Sequence value
        | Enumeration(value, _) -> value
        | _ -> runtimeType

    /// Returns the SHA-256 identity of the complete structural encoding of `value`.
    /// Equal immutable values produce equal fingerprints; any difference in a field,
    /// union case, element or length produces a different encoding.
    let ofValue (value: 'value) =
        use hash = IncrementalHash.CreateHash HashAlgorithmName.SHA256

        let encoder =
            { Hash = hash
              Buffer = Array.zeroCreate 65536
              Used = 0
              Types = Dictionary<Type, int>() }

        // Children are pushed in reverse so they pop, and therefore encode, in field order.
        let pending = Stack<obj>()
        let mutable nodes = 0L

        let pushChildren (children: obj array) =
            for index in children.Length - 1 .. -1 .. 0 do
                pending.Push children[index]

        pending.Push(box value)

        while pending.Count > 0 do
            nodes <- nodes + 1L

            if nodes > MaximumNodes then
                invalidOp $"structural fingerprint exceeded {MaximumNodes} nodes; the value is cyclic or unbounded"

            match pending.Pop() with
            | null -> writeByte encoder NullTag
            | current ->
                let runtimeType = current.GetType()
                let shape = shapeOf runtimeType
                writeType encoder (canonicalType shape runtimeType)

                match shape with
                | Boolean -> writeByte encoder (if unbox<bool> current then 1uy else 0uy)
                | Character -> writeLength encoder (uint64 (unbox<char> current))
                | SignedInteger read -> writeUInt64 encoder (uint64 (read current))
                | UnsignedInteger read -> writeUInt64 encoder (read current)
                | Single -> writeUInt64 encoder (uint64 (BitConverter.SingleToUInt32Bits(unbox<float32> current)))
                | Double -> writeUInt64 encoder (BitConverter.DoubleToUInt64Bits(unbox<float> current))
                | DecimalNumber ->
                    for part in Decimal.GetBits(unbox<decimal> current) do
                        writeUInt64 encoder (uint64 (uint32 part))
                | BigInteger -> writeBytes encoder ((unbox<BigInteger> current).ToByteArray())
                | Text -> writeText encoder (unbox<string> current)
                | Bytes -> writeBytes encoder (unbox<byte array> current)
                | Enumeration(_, true) -> writeUInt64 encoder (uint64 (Convert.ToInt64 current))
                | Enumeration(_, false) -> writeUInt64 encoder (Convert.ToUInt64 current)
                | Sequence _ ->
                    let items = ResizeArray<obj>()

                    for item in current :?> IEnumerable do
                        items.Add item

                    writeLength encoder (uint64 items.Count)
                    pushChildren (items.ToArray())
                | Record(_, read) -> pushChildren (read current)
                | Tuple(_, read) -> pushChildren (read current)
                | Union(_, tag, readers) ->
                    let case = tag current
                    let fields = readers[case]
                    writeLength encoder (uint64 case)
                    pushChildren (fields current)
                | KeyValue(_, key, item) -> pushChildren [| key.GetValue current; item.GetValue current |]

        flush encoder

        hash.GetHashAndReset()
        |> Convert.ToHexString
        |> _.ToLowerInvariant()
        |> ContentHash.tryParse
        |> Option.defaultWith (fun () -> invalidOp "SHA-256 produced a malformed content hash")
