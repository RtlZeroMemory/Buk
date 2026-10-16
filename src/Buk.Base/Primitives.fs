// What this file is:
// Shared compiler limits, source coordinates, content hashes, distinct identity types and absolute
// path normalization.
// What it does:
// Gives compiler stages a common vocabulary without importing syntax or semantic owners.
// Why and how:
// IDs wrap integers but allocate no storage: the owning table determines their lifetime.
// Content hashes identify bytes, while source ranges use offsets into decoded text. Paths below
// the request entry are absolute (BuildRequest resolves arguments against the request directory);
// AbsolutePath normalizes one without ever reading the process directory, which in a compile host
// is not the client's.

namespace Buk.Base

/// Where in the program a capacity limit was crossed, when a single function owns the crossing
/// (the relation solve of one function, BORROW-CORE-001 T2.6): the function's stable key text
/// and the start offset of its source in the package text, when it has one.
type CapacityLocation =
    { Function: string
      SourceOffset: int option }

type QueryCapacity =
    {
        Key: string
        Limit: string
        Maximum: int
        Observed: int64
        /// The function that crossed the limit; None for request-wide limits.
        Location: CapacityLocation option
    }

// QueryCapacity renders a capacity outcome for every route (CLI, session, explain, host) with
// one text: the limit, its maximum, the key that crossed it and, when one function owns the
// crossing, that function and its source offset.
[<RequireQualifiedAccess>]
module QueryCapacity =
    let describe (capacity: QueryCapacity) =
        let located =
            match capacity.Location with
            | Some location ->
                let offset =
                    location.SourceOffset
                    |> Option.map (fun offset -> $" (source offset {offset})")
                    |> Option.defaultValue ""

                $" in function {location.Function}{offset}"
            | None -> ""

        $"{capacity.Limit} limit {capacity.Maximum} exceeded at {capacity.Key}{located}"

type QueryLimits =
    { MaxEvaluations: int
      MaxDepth: int
      MaxRetainedQueries: int
      MaxSyntaxCharacters: int
      MaxSourceBytes: int
      MaxManifestBytes: int
      MaxTotalSourceBytes: int
      MaxSourceEntries: int
      MaxSourceDepth: int
      MaxImportedBytes: int
      MaxNativeBytes: int
      MaxTotalNativeBytes: int
      MaxNativeEntries: int
      MaxNativeDepth: int
      MaxMirWork: int
      MaxInferenceWork: int
      MaxPackages: int
      MaxLoadDepth: int
      MaxRequestGenerations: int }

// QueryLimits supplies default resource ceilings to request owners; it stores policy values without
// performing or counting work.
[<RequireQualifiedAccess>]
module QueryLimits =
    let defaults =
        { MaxEvaluations = 1000000
          MaxDepth = 256
          MaxRetainedQueries = 4096
          MaxSyntaxCharacters = 4 * 1024 * 1024
          MaxSourceBytes = 16 * 1024 * 1024
          MaxManifestBytes = 1024 * 1024
          MaxTotalSourceBytes = 128 * 1024 * 1024
          MaxSourceEntries = 65536
          MaxSourceDepth = 128
          MaxImportedBytes = 128 * 1024 * 1024
          MaxNativeBytes = 256 * 1024 * 1024
          MaxTotalNativeBytes = 1024 * 1024 * 1024
          MaxNativeEntries = 65536
          MaxNativeDepth = 128
          // Strict Std policy qualifies every root/target in one aggregate request; retain bounded headroom above its measured 2.8M work.
          MaxMirWork = 10000000
          MaxInferenceWork = 1000000
          MaxPackages = 256
          MaxLoadDepth = 128
          MaxRequestGenerations = 2 }

type PassingMode =
    | Look
    | Change
    | Take

type ParameterRole =
    | Ordinary
    | UsingCapability
    | StorageDestination

open System
open System.IO
open System.Security.Cryptography
open System.Text

type TextRange = { Start: int; Length: int }

// TextRange constructs source spans and their exclusive end; callers supply offsets and lengths in the
// coordinate system of their text.
[<RequireQualifiedAccess>]
module TextRange =
    let create start length = { Start = start; Length = length }
    let finish range = range.Start + range.Length

/// Literal bytes frozen once at their producer. The private array preserves F# content
/// equality and ordering; views expose only read access or a copy.
[<StructuredFormatDisplay("{DisplayBytes}")>]
type ImmutableBytes =
    private
    | ImmutableBytes of byte array

    member this.Length = let (ImmutableBytes bytes) = this in bytes.Length

    member this.Item
        with get index = let (ImmutableBytes bytes) = this in bytes[index]

    member this.AsSpan() =
        let (ImmutableBytes bytes) = this in ReadOnlySpan<byte>(bytes)

    member this.ToArray() =
        let (ImmutableBytes bytes) = this in Array.copy bytes

    member private this.DisplayBytes = this.ToArray()

// ImmutableBytes owns freezing literal payloads; later compiler phases share their contents
// without exposing a mutable alias from a verified semantic or physical product.
[<RequireQualifiedAccess>]
module ImmutableBytes =
    let ofArray bytes = ImmutableBytes(Array.copy bytes)
    let isValid (bytes: ImmutableBytes) = not (obj.ReferenceEquals(bytes, null))

type ContentHash = private ContentHash of string

// ContentHash creates and reads canonical SHA-256 identities; UTF-8 encoding and lowercase hexadecimal
// keep string and byte producers consistent.
[<RequireQualifiedAccess>]
module ContentHash =
    let ofBytes (bytes: byte array) =
        ContentHash(Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant())

    let ofStream (stream: Stream) =
        ContentHash(Convert.ToHexString(SHA256.HashData stream).ToLowerInvariant())

    let ofString (value: string) =
        value |> Encoding.UTF8.GetBytes |> ofBytes

    let value (ContentHash value) = value

    let tryParse (value: string) =
        if
            not (isNull value)
            && value.Length = 64
            && value
               |> Seq.forall (fun character -> Char.IsAsciiHexDigit character && not (Char.IsUpper character))
        then
            Some(ContentHash value)
        else
            None

type SourceFileId = private SourceFileId of int
type ModuleId = private ModuleId of int
type BodyId = private BodyId of int
type TypeId = private TypeId of int
type FunctionId = private FunctionId of int
type LocalId = private LocalId of int
type CleanupId = private CleanupId of int
type FieldId = private FieldId of int
type CaseId = private CaseId of int
type InterfaceId = private InterfaceId of int
type ConformanceId = private ConformanceId of int

// SourceFileId converts raw keys at table boundaries while keeping this identity domain distinct; its
// owner supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module SourceFileId =
    let create value = SourceFileId value
    let value (SourceFileId value) = value

// ModuleId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module ModuleId =
    let create value = ModuleId value
    let value (ModuleId value) = value

// BodyId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module BodyId =
    let create value = BodyId value
    let value (BodyId value) = value

// TypeId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module TypeId =
    let create value = TypeId value
    let value (TypeId value) = value
    // Positivity is representational validity only; a semantic-context lookup proves that the type exists.
    let isValid (TypeId value) = value > 0

// FunctionId converts raw keys at table boundaries while keeping this identity domain distinct; its
// owner supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module FunctionId =
    let create value = FunctionId value
    let value (FunctionId value) = value

// LocalId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module LocalId =
    let create value = LocalId value
    let value (LocalId value) = value

// CleanupId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module CleanupId =
    let create value = CleanupId value
    let value (CleanupId value) = value

// FieldId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module FieldId =
    let create value = FieldId value
    let value (FieldId value) = value

// CaseId converts raw keys at table boundaries while keeping this identity domain distinct; its owner
// supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module CaseId =
    let create value = CaseId value
    let value (CaseId value) = value

// InterfaceId converts raw keys at table boundaries while keeping this identity domain distinct; its
// owner supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module InterfaceId =
    let create value = InterfaceId value
    let value (InterfaceId value) = value

// ConformanceId converts raw keys at table boundaries while keeping this identity domain distinct; its
// owner supplies allocation and lifetime.
[<RequireQualifiedAccess>]
module ConformanceId =
    let create value = ConformanceId value
    let value (ConformanceId value) = value

// AbsolutePath normalizes paths that are already absolute. A relative path here would resolve
// against the process directory, which a compile host does not share with its clients: it fails.
[<RequireQualifiedAccess>]
module AbsolutePath =
    /// `path` normalized (`.`/`..` segments and separators); fails unless it is fully qualified.
    let normalize (path: string) =
        if isNull path || not (System.IO.Path.IsPathFullyQualified path) then
            invalidArg (nameof path) $"'{path}' is not a fully qualified path"

        System.IO.Path.GetFullPath(path, System.IO.Path.GetPathRoot path)
