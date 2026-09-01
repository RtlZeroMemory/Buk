namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type ExecutionKind =
    | Direct
    | Selectable
    | Suspending

type ExecutionCeiling =
    | Inferred
    | AdmitsSelectable
    | RequiresSuspending

type AwaitViability =
    | AwaitRequired
    | AwaitRetained
    | AwaitImpossible

type AwaitSite =
    | ExplicitAwait
    | AwaitForProtocol of FunctionId

type ExecutionEquation =
    { FunctionId: FunctionId
      Ceiling: ExecutionCeiling
      Calls: FunctionId list
      Intrinsic: ExecutionKind }

[<RequireQualifiedAccess>]
module Execution =
    let join left right =
        match left, right with
        | Suspending, _
        | _, Suspending -> Suspending
        | Selectable, _
        | _, Selectable -> Selectable
        | Direct, Direct -> Direct

    let satisfies ceiling actual =
        match ceiling, actual with
        | Inferred, _
        | AdmitsSelectable, _
        | RequiresSuspending, Suspending -> true
        | RequiresSuspending, _ -> false

    let published ceiling actual =
        match ceiling with
        | Inferred -> actual
        | AdmitsSelectable -> Selectable
        | RequiresSuspending -> Suspending

    let awaitViability execution =
        match execution with
        | Direct -> AwaitImpossible
        | Selectable -> AwaitRetained
        | Suspending -> AwaitRequired

    let crossingRequired execution = execution <> Direct

    let infer (imports: IReadOnlyDictionary<FunctionId, ExecutionKind>) equations =
        let ordered =
            equations |> List.sortBy (fun equation -> FunctionId.value equation.FunctionId)

        let actual = Dictionary<FunctionId, ExecutionKind>()

        for equation in ordered do
            actual[equation.FunctionId] <- equation.Intrinsic

        let executionOf functionId =
            match actual.TryGetValue functionId with
            | true, execution -> execution
            | _ ->
                match imports.TryGetValue functionId with
                | true, execution -> execution
                | _ -> Direct

        let mutable changed = true

        while changed do
            changed <- false

            for equation in ordered do
                let inferred =
                    equation.Calls
                    |> List.fold (fun state target -> join state (executionOf target)) equation.Intrinsic

                if inferred <> actual[equation.FunctionId] then
                    actual[equation.FunctionId] <- inferred
                    changed <- true

        ordered
        |> List.map (fun equation -> equation.FunctionId, actual[equation.FunctionId], equation.Ceiling)
