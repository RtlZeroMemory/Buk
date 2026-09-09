// What this file is:
// AtomicBinding adapts source atomic calls to the existing AtomicSemantics plan.
// What it does:
// Prepares exact argument and result requirements, authenticates selected order
// and result cases, and constructs bound instance/static atomic operations.
// Why and how:
// The body driver retains expression binding and declaration demand order. These
// concrete facts carry no callbacks, body state or identity allocation authority;
// AtomicSemantics remains the owner of case roles and valid order combinations.
namespace Buk.Semantics

open Buk.Base
open Buk.SourceSyntax
open BindingModel

type internal AtomicResultRequirement =
    | KnownAtomicResult of TypeId
    | AppliedAtomicResult of AuthenticatedTypeIdentity * string

type internal AtomicMethod =
    { Operation: AtomicOperation
      Names: string list
      Roles: ParameterRole list
      Modes: PassingMode list
      Types: TypeId list
      Result: AtomicResultRequirement }

module internal AtomicBinding =
    let prepare (builtins: BuiltinTypes) tree range authenticated (methodName: Token) payload =
        let operation = methodName.Text

        let orderType identity display =
            match Map.tryFind identity authenticated with
            | Some typeId -> Ok typeId
            | None -> Error(diagnostic "SEM302" tree range $"Atomic.{operation} requires Std.Sync.{display}")

        let method' names types atomicOperation result =
            { Operation = atomicOperation
              Names = names
              Roles = List.replicate names.Length Ordinary
              Modes = List.replicate names.Length Look
              Types = types
              Result = result }

        match operation with
        | "Load" ->
            orderType LoadOrderType "LoadOrder"
            |> Result.map (fun order -> method' [ "order" ] [ order ] AtomicLoad (KnownAtomicResult payload))
        | "Store" ->
            orderType StoreOrderType "StoreOrder"
            |> Result.map (fun order ->
                method' [ "value"; "order" ] [ payload; order ] AtomicStore (KnownAtomicResult builtins.Unit))
        | "Exchange" ->
            orderType RmwOrderType "RmwOrder"
            |> Result.map (fun order ->
                method' [ "value"; "order" ] [ payload; order ] AtomicExchange (KnownAtomicResult payload))
        | "FetchAdd" when payload = builtins.Bool ->
            Error(diagnostic "SEM303" tree range "Atomic.FetchAdd requires the sealed AtomicInteger domain")
        | "FetchAdd" ->
            orderType RmwOrderType "RmwOrder"
            |> Result.map (fun order ->
                method' [ "value"; "order" ] [ payload; order ] AtomicFetchAdd (KnownAtomicResult payload))
        | ("CompareExchange" | "CompareExchangeWeak") as comparison ->
            orderType RmwOrderType "RmwOrder"
            |> Result.bind (fun success ->
                orderType CompareFailureOrderType "CompareFailureOrder"
                |> Result.map (fun failure ->
                    let result =
                        if comparison = "CompareExchange" then
                            AppliedAtomicResult(CompareExchangeType, "CompareExchange")
                        else
                            AppliedAtomicResult(WeakCompareExchangeType, "WeakCompareExchange")

                    let atomicOperation =
                        if comparison = "CompareExchange" then
                            AtomicCompareExchange
                        else
                            AtomicCompareExchangeWeak

                    method'
                        [ "expected"; "desired"; "success"; "failure" ]
                        [ payload; payload; success; failure ]
                        atomicOperation
                        result))
        | _ -> Error(diagnostic "SEM039" tree methodName.Range "Atomic has no such function")

    let resultApplication tree range (methodName: Token) display result =
        match result with
        | Some typeId -> Ok typeId
        | None -> Error(diagnostic "SEM302" tree range $"Atomic.{methodName.Text} requires Std.Sync.{display}[T]")

    let orderOperand (value: BoundExpression) =
        match value.Kind with
        | BoundPass(_, _, _, _, passed) -> passed
        | _ -> value

    // The driver demands a definition even for a nonliteral operand before this
    // classification. The first authenticated identity follows Map.toList order.
    let orderValue authenticated (value: BoundExpression) (definition: SemanticTypeDefinition option) =
        match value.Kind, definition with
        | BoundSumCase(_, caseId, []), Some definition ->
            let identity =
                authenticated
                |> Map.toList
                |> List.tryPick (fun (identity, typeId) -> if typeId = value.Type then Some identity else None)

            identity
            |> Option.bind (fun identity ->
                definition.Cases
                |> List.map (fun case' -> case'.Name, case'.CaseId)
                |> AtomicSemantics.authenticateCases identity)
            |> Option.bind (Map.tryFind caseId)
            |> Option.bind (function
                | AtomicOrderRole order -> Some order
                | _ -> None)
        | _ -> None

    let orderArguments operation values =
        match operation, values with
        | (AtomicCompareExchange | AtomicCompareExchangeWeak), [ _; _; success; failure ] -> [ success; failure ]
        | AtomicLoad, [ order ] -> [ order ]
        | (AtomicStore | AtomicExchange | AtomicFetchAdd), [ _; order ] -> [ order ]
        | _ -> []

    // Both comparison operands have already been inspected, success then failure.
    let orders tree range operation interpreted =
        let orders =
            match operation, interpreted with
            | (AtomicCompareExchange | AtomicCompareExchangeWeak), [ Some success; Some failure ] when
                AtomicSemantics.validComparison success failure
                ->
                Some [ success; failure ]
            | _, [ Some order ] -> Some [ order ]
            | _, [] -> Some []
            | _ -> None

        match orders with
        | Some orders -> Ok orders
        | None -> Error(diagnostic "SEM304" tree range "Atomic compare-exchange order pair is invalid")

    // Missing/unauthenticated result cases remain absent plan facts, not a new
    // source diagnostic. The driver demands the result definition for every op.
    let resultCases operation (definition: SemanticTypeDefinition option) =
        let identity =
            match operation with
            | AtomicCompareExchange -> Some CompareExchangeType
            | AtomicCompareExchangeWeak -> Some WeakCompareExchangeType
            | _ -> None

        match identity, definition with
        | Some identity, Some definition ->
            definition.Cases
            |> List.map (fun case' -> case'.Name, case'.CaseId)
            |> AtomicSemantics.authenticateCases identity
            |> Option.bind (fun roles ->
                let role expected =
                    roles
                    |> Map.toList
                    |> List.tryPick (fun (caseId, role) -> if role = expected then Some caseId else None)

                match role AtomicExchangedRole, role AtomicMismatchRole with
                | Some exchanged, Some mismatch ->
                    Some
                        { Exchanged = exchanged
                          Mismatch = mismatch
                          Spurious = role AtomicSpuriousRole }
                | _ -> None)
        | _ -> None

    let instance range operation resultType orders resultCases receiver values =
        { Kind =
            BoundAtomicOperation(
                operation,
                { Orders = orders
                  ResultCases = resultCases },
                receiver :: values
            )
          Type = resultType
          Origin = range }

    let staticPayload (builtins: BuiltinTypes) tree range payload =
        if
            payload <> builtins.Bool
            && payload <> builtins.I32
            && payload <> builtins.I64
            && payload <> builtins.U8
            && payload <> builtins.U16
            && payload <> builtins.U32
            && payload <> builtins.USize
        then
            Error(diagnostic "SEM301" tree range "Atomic payload is outside the sealed AtomicValue domain")
        else
            Ok()

    let create range typeId values =
        { Kind = BoundAtomicOperation(AtomicCreate, { Orders = []; ResultCases = None }, values)
          Type = typeId
          Origin = range }

    let isAlwaysLockFree (builtins: BuiltinTypes) range =
        { Kind = BoundAtomicOperation(AtomicIsAlwaysLockFree, { Orders = []; ResultCases = None }, [])
          Type = builtins.Bool
          Origin = range }
