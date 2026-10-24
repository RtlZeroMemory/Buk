// What this file is:
// ProjectionApiDiff compares public semantic contracts.
// What it does:
// Reports declaration and package API differences independently of source spelling.
// Why and how:
// Equality excludes archive IO, live semantic IDs and target presentation.
namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module ProjectionApiDiff =
    let semanticDiff (before: DeclarationContract list) (after: DeclarationContract list) =
        // A failure set is an anonymous structural contract keyed by its
        // canonical members; adding or removing a member changes the failure
        // channel of every signature that spells it, which is where it is
        // reported. Its own key is never a separately added or removed API.
        let index (values: DeclarationContract list) =
            values
            |> List.filter (fun value ->
                match value.Shape with
                | TypeDeclaration { Kind = FailureSetContract _ } -> false
                | _ -> true)
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let before = index before
        let after = index after

        let keys =
            Set.union (before |> Map.keys |> Set.ofSeq) (after |> Map.keys |> Set.ofSeq)

        keys
        |> Seq.choose (fun key ->
            match Map.tryFind key before, Map.tryFind key after with
            | None, Some _ -> Some(Added key)
            | Some _, None -> Some(Removed key)
            | Some(left: DeclarationContract), Some(right: DeclarationContract) ->
                let kind =
                    function
                    | ConstantDeclaration _ -> box "constant"
                    | TypeDeclaration value -> box value.Kind
                    | TypeAliasDeclaration _ -> box "type-alias"
                    | FunctionDeclaration _ -> box "function"
                    | InterfaceDeclaration _ -> box "interface"

                let ownership =
                    function
                    | ConstantDeclaration _ -> box "stage-stable"
                    | TypeDeclaration value ->
                        box (value.MoveOnlyRoot, value.MustDropRoot, value.NoSendRoot, value.NoSuspendRoot)
                    | TypeAliasDeclaration _ -> box "transparent"
                    // A changed Take retention summary changes what a caller's `take` argument proves (C6 B2).
                    | FunctionDeclaration value ->
                        box (value.Parameters |> List.map (fun parameter -> parameter.Mode), value.TakeRetentions)
                    | InterfaceDeclaration _ -> box "nominal-static"

                let failure =
                    function
                    | FunctionDeclaration value -> box (value.FailureType, value.TakeFailureDispositions)
                    | _ -> box None

                let execution =
                    function
                    | FunctionDeclaration value -> Some(value.Execution, value.CompilerPrimitive)
                    | _ -> None

                let concurrency =
                    function
                    | FunctionDeclaration value ->
                        box (value.ConcurrencyPrimitive, value.RuntimeLinkRole, value.LockOrder)
                    | _ -> box (None, None, LockOrderSummary.empty)

                let access =
                    function
                    | FunctionDeclaration value -> box value.Accesses
                    | _ -> box []

                let signature =
                    function
                    | ConstantDeclaration(typeKey, value) -> box (typeKey, value)
                    | TypeDeclaration value ->
                        box (
                            value.GenericParameters,
                            value.Fields,
                            value.Cases,
                            value.IntegerRepresentation,
                            value.Kind,
                            value.Sealed
                        )
                    | TypeAliasDeclaration value -> box (value.GenericParameters, value.TargetTypeKey)
                    | FunctionDeclaration value ->
                        box (
                            value.GenericParameters,
                            value.GenerativeParameter,
                            value.Constraints,
                            value.IsCleanup,
                            value.HasReceiver,
                            value.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.Role, parameter.TypeKey),
                            value.ResultType,
                            value.Pure,
                            value.NoAlloc,
                            value.NonBlocking,
                            value.Effects,
                            value.UnsafeCallerObligation,
                            value.MayPanic,
                            value.MayTrap
                        )
                    | InterfaceDeclaration value -> box value

                let changes =
                    [ if kind left.Shape <> kind right.Shape then
                          "kind"
                      if signature left.Shape <> signature right.Shape then
                          "signature"
                      if ownership left.Shape <> ownership right.Shape then
                          "ownership"
                      if failure left.Shape <> failure right.Shape then
                          "failure"
                      if execution left.Shape <> execution right.Shape then
                          "execution"
                      if concurrency left.Shape <> concurrency right.Shape then
                          "concurrency"
                      if access left.Shape <> access right.Shape then
                          "access"
                      if left.Relations <> right.Relations then
                          "relation" ]

                if changes.IsEmpty then
                    None
                else
                    Some(Changed(key, changes))
            | None, None -> None)
        |> Seq.toList

    let semanticPackageDiff
        beforeDeclarations
        beforeFixedArrays
        beforeConformances
        afterDeclarations
        afterFixedArrays
        afterConformances
        =
        let declarationChanges = semanticDiff beforeDeclarations afterDeclarations

        let fixedArrayIndex (values: FixedArrayContract list) =
            values |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let beforeArrays = fixedArrayIndex beforeFixedArrays
        let afterArrays = fixedArrayIndex afterFixedArrays

        let fixedArrayChanges =
            Set.union (beforeArrays |> Map.keys |> Set.ofSeq) (afterArrays |> Map.keys |> Set.ofSeq)
            |> Seq.choose (fun key ->
                match Map.tryFind key beforeArrays, Map.tryFind key afterArrays with
                | None, Some _ -> Some(Added key)
                | Some _, None -> Some(Removed key)
                | Some left, Some right when left <> right -> Some(Changed(key, [ "native-array" ]))
                | _ -> None)
            |> Seq.toList

        let index (values: ConformanceContract list) =
            values |> List.map (fun value -> value.ConformanceKey, value) |> Map.ofList

        let before = index beforeConformances
        let after = index afterConformances

        let conformanceChanges =
            Set.union (before |> Map.keys |> Set.ofSeq) (after |> Map.keys |> Set.ofSeq)
            |> Seq.choose (fun key ->
                match Map.tryFind key before, Map.tryFind key after with
                | None, Some _ -> Some(Added key)
                | Some _, None -> Some(Removed key)
                | Some left, Some right when left <> right ->
                    let selections =
                        right.MemberBindings
                        |> List.choose (fun selected ->
                            left.MemberBindings
                            |> List.tryFind (fun prior -> prior.Slot = selected.Slot)
                            |> Option.bind (fun prior ->
                                if prior = selected then
                                    None
                                else
                                    Some
                                        $"dispatch-selection:{StableKey.value selected.Slot}:{prior.Kind}/{StableKey.value prior.Target}->{selected.Kind}/{StableKey.value selected.Target}"))

                    Some(Changed(key, "conformance" :: selections))
                | _ -> None)
            |> Seq.toList

        declarationChanges @ fixedArrayChanges @ conformanceChanges
