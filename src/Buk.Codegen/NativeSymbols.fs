// What this file is:
// The one owner of native symbol names (decision CS-NATIVE2 symbol half, PERF-IDENTITY-001
// rulings R5, R6, R41).
// What it does:
// Names private functions `__buk_<pkg8>_<fn64>` from the package key and the function's
// stable key, content-names literals `__buk_lit_<64 hex>`, names generated helpers
// `__buk_helper_<64 hex>` from their owner and role, chooses the literal COMDAT selection per
// target, and builds a module's function symbol table, rejecting two functions with one symbol.
// Why and how:
// A symbol must not move when an unrelated function is inserted, renumbered or bound in
// another order, so no name is derived from a dense ID, a counter or an offset: every name is a
// SHA-256 over stable keys or content. Projection-owned public symbols and C export names are
// the caller's and never renamed here. Two distinct functions with one stable key are a
// compiler invariant failure, reported here deterministically before LLVM could silently
// rename one of them.
namespace Buk.Codegen

open System
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Project
open Buk.Semantics

/// The COMDAT selection of content-named literals: `exactmatch` where the object format has it
/// (COFF), `any` on ELF, which supports no other.
type LiteralComdatSelection =
    | ExactMatchSelection
    | AnySelection

[<RequireQualifiedAccess>]
module NativeSymbols =
    let private sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    // Each part is length-prefixed, so no two part lists hash the same text.
    let private framed (parts: string list) =
        parts |> List.map (fun part -> $"{part.Length}:{part}") |> String.concat ""

    /// The first 8 hex digits of SHA-256 of the package stable key.
    let packageKey (package: string) = (sha256 package).Substring(0, 8)

    /// A private function's symbol: `__buk_<pkg8>_<fn64>`.
    let privateFunction (package: string) (key: FunctionKey) =
        $"__buk_{packageKey package}_{FunctionKeys.digest key}"

    /// A content-named literal: the hash covers its kind, LLVM type, alignment, bytes and the
    /// codegen policy identity (profile, target, toolchain), so one name means one content.
    let literal (policyIdentity: string) (kind: string) (llvmType: string) (alignment: uint32) (bytes: byte array) =
        "__buk_lit_"
        + sha256 (framed [ kind; llvmType; string alignment; Convert.ToHexString bytes; policyIdentity ])

    /// A generated helper's symbol from its package, its owner (a symbol or a stable key), its
    /// role and the discriminator that makes it unique under that owner and role.
    let helper (package: string) (owner: string) (role: string) (discriminator: string) =
        "__buk_helper_" + sha256 (framed [ package; owner; role; discriminator ])

    /// A module-cached helper's symbol from its role and its cache identity in stable keys under
    /// the codegen policy (no owner symbol): runtime programs, allocator providers, shared
    /// reclaim routines. Every partition that needs one names it identically.
    let keyedHelper (package: string) (policyIdentity: string) (role: string) (identity: string list) =
        helper package "" role (framed (policyIdentity :: identity))

    /// The literal COMDAT selection of an admitted target (the target owner classifies it).
    let literalComdatSelection (target: TargetIdentity) =
        match Target.classifyCodegen target with
        | Some WindowsX64 -> ExactMatchSelection
        | Some LinuxX64Llvm -> AnySelection
        | None -> invalidOp $"no literal COMDAT selection for unadmitted target '{target.Triple}'"

    /// The symbol of every local function: the caller's exported name where it has one, else its
    /// private symbol. Two distinct functions with one symbol fail with the same message whatever
    /// their order (the pair sorted by stable key text).
    let functionTable
        (package: string)
        (exported: Map<FunctionId, string>)
        (functions: (FunctionId * FunctionKey) list)
        =
        let entries =
            functions
            |> List.map (fun (functionId, key) ->
                let symbol =
                    Map.tryFind functionId exported
                    |> Option.defaultWith (fun () -> privateFunction package key)

                symbol, FunctionKeys.text key, functionId)

        let duplicate =
            entries
            |> List.groupBy (fun (symbol, _, _) -> symbol)
            |> List.choose (fun (symbol, owners) ->
                match
                    owners
                    |> List.map (fun (_, text, _) -> text)
                    |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))
                with
                | first :: second :: _ -> Some(symbol, first, second)
                | _ -> None)
            |> List.sortWith (fun (left, _, _) (right, _, _) -> String.CompareOrdinal(left, right))
            |> List.tryHead

        match duplicate with
        | Some(symbol, first, second) ->
            Error $"CGN010 functions '{first}' and '{second}' share the native symbol '{symbol}'"
        | None ->
            entries
            |> List.map (fun (symbol, _, functionId) -> functionId, symbol)
            |> Map.ofList
            |> Ok
