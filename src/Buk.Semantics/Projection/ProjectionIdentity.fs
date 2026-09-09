// What this file is:
// ProjectionIdentity defines canonical semantic keys.
// What it does:
// Hashes structural type and function application shapes and names code symbols.
// Why and how:
// These byte-stable identities do not depend on archive or JSON encoding.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionIdentity =

    let fixedArrayKey (elementTypeKey: StableKey) (length: uint64) =
        let identity =
            $"buk.native-fixed-array|{StableKey.value elementTypeKey}|{length.ToString(CultureInfo.InvariantCulture)}"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/native-array/{identity}"
        |> Result.defaultWith invalidOp

    let typeApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys |> List.map StableKey.value |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-application/{identity}"
        |> Result.defaultWith invalidOp

    let typeConstructorKey (templateKey: StableKey) (argumentKeys: StableKey option list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys
               |> List.map (Option.map StableKey.value >> Option.defaultValue "_")
               |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-constructor/{identity}"
        |> Result.defaultWith invalidOp

    let tryParseFixedArrayLength (value: string) =
        let mutable parsed = 0UL

        if
            String.IsNullOrEmpty value
            || (value.Length > 1 && value[0] = '0')
            || not (value |> Seq.forall Char.IsAsciiDigit)
            || not (UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, &parsed))
            || parsed.ToString(CultureInfo.InvariantCulture) <> value
        then
            None
        else
            Some parsed

    let codeSymbol declarationKey =
        "buk_"
        + (StableKey.value declarationKey |> ContentHash.ofString |> ContentHash.value).Substring(0, 32)

    let genericFunctionApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let shape = argumentKeys |> List.map StableKey.value |> String.concat ","

        StableKey.create $"{StableKey.value templateKey}/application/{ContentHash.value (ContentHash.ofString shape)}"
        |> Result.defaultWith invalidOp

    let cFunctionPointerTypeKey convention parameters result =
        let convention = if convention = C then "c" else "winapi"

        let identity =
            convention
            + "|"
            + String.concat "," (parameters |> List.map StableKey.value)
            + "|"
            + StableKey.value result
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type/c-function/{identity}"
        |> Result.defaultWith invalidOp

    let tupleTypeKey elements =
        elements
        |> List.map StableKey.value
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value
        |> fun identity -> StableKey.create $"buk.structural/type/tuple/{identity}"
        |> Result.defaultWith invalidOp
