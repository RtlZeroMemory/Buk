namespace Buk.Base

type PassingMode =
    | Look
    | Change
    | Take

type ParameterRole =
    | Ordinary
    | UsingCapability
    | StorageDestination

open System
open System.Security.Cryptography
open System.Text

type TextRange = { Start: int; Length: int }

[<RequireQualifiedAccess>]
module TextRange =
    let create start length = { Start = start; Length = length }
    let finish range = range.Start + range.Length

type ContentHash = private ContentHash of string

[<RequireQualifiedAccess>]
module ContentHash =
    let ofBytes (bytes: byte array) =
        ContentHash(Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant())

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

[<RequireQualifiedAccess>]
module SourceFileId =
    let create value = SourceFileId value
    let value (SourceFileId value) = value

[<RequireQualifiedAccess>]
module ModuleId =
    let create value = ModuleId value
    let value (ModuleId value) = value

[<RequireQualifiedAccess>]
module BodyId =
    let create value = BodyId value
    let value (BodyId value) = value

[<RequireQualifiedAccess>]
module TypeId =
    let create value = TypeId value
    let value (TypeId value) = value
    let isValid (TypeId value) = value > 0

[<RequireQualifiedAccess>]
module FunctionId =
    let create value = FunctionId value
    let value (FunctionId value) = value

[<RequireQualifiedAccess>]
module LocalId =
    let create value = LocalId value
    let value (LocalId value) = value

[<RequireQualifiedAccess>]
module CleanupId =
    let create value = CleanupId value
    let value (CleanupId value) = value

[<RequireQualifiedAccess>]
module FieldId =
    let create value = FieldId value
    let value (FieldId value) = value

[<RequireQualifiedAccess>]
module CaseId =
    let create value = CaseId value
    let value (CaseId value) = value

[<RequireQualifiedAccess>]
module InterfaceId =
    let create value = InterfaceId value
    let value (InterfaceId value) = value

[<RequireQualifiedAccess>]
module ConformanceId =
    let create value = ConformanceId value
    let value (ConformanceId value) = value
