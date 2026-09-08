// What this file is:
// FunctionSignatures owns function-signature and extern completion results.
// What it does:
// Caches successful and failed declarations and guards active demand chains.
// Why and how:
// Signatures and externs retain separate tables and independent depth bounds.
// The declaration driver binds their dependencies after begin admits a demand,
// then publishes its result and releases active membership in finally. Refused
// cycle/depth demands are returned without creating an independent cache entry.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

module internal FunctionSignatures =
    open BindingModel

    type State =
        private
            { Results: Dictionary<FunctionId, Result<FunctionHeader, Diagnostic list>>
              Active: HashSet<FunctionId> }

    type ExternState =
        private
            { Results: Dictionary<FunctionId, Result<ImportedFunction, Diagnostic list>>
              Active: HashSet<FunctionId> }

    let create () : State =
        { Results = Dictionary<FunctionId, Result<FunctionHeader, Diagnostic list>>()
          Active = HashSet<FunctionId>() }

    let createExtern () : ExternState =
        { Results = Dictionary<FunctionId, Result<ImportedFunction, Diagnostic list>>()
          Active = HashSet<FunctionId>() }

    let sourceGenericParameters (header: FunctionHeader) =
        header.GenericParameters
        |> List.indexed
        |> List.filter (fun (_, parameter) ->
            not (parameter.Name.StartsWith(capabilityWitnessPrefix, StringComparison.Ordinal)))

    let beginSignature (state: State) tree (declaration: FunctionDeclaration) =
        match state.Results.TryGetValue declaration.FunctionId with
        | true, result -> Some result
        | _ when state.Active.Contains declaration.FunctionId ->
            Some(Error [ diagnostic "SEM325" tree declaration.Syntax.Range "cyclic function signature completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          declaration.Syntax.Range
                          "function signature completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add declaration.FunctionId |> ignore
            None

    let finishSignature (state: State) functionId result =
        state.Results.Add(functionId, result)
        result

    let leaveSignature (state: State) functionId =
        state.Active.Remove functionId |> ignore

    let beginExtern (state: ExternState) tree (header: FunctionHeader) =
        match state.Results.TryGetValue header.FunctionId with
        | true, result -> Some result
        | _ when state.Active.Contains header.FunctionId ->
            Some(Error [ diagnostic "SEM325" tree header.Syntax.Range "cyclic extern declaration completion" ])
        | _ when state.Active.Count >= 128 ->
            Some(
                Error
                    [ diagnostic
                          "SEM324"
                          tree
                          header.Syntax.Range
                          "extern declaration completion depth exceeds its finite limit" ]
            )
        | _ ->
            state.Active.Add header.FunctionId |> ignore
            None

    let finishExtern (state: ExternState) functionId result =
        state.Results.Add(functionId, result)
        result

    let leaveExtern (state: ExternState) functionId =
        state.Active.Remove functionId |> ignore
