// What this file is:
// MirDisjointness is the finite affine evidence checker used by place overlap.
// What it does:
// Proves distinct indices or separated half-open ranges and reports proof work.
// Why and how:
// At most 128 admitted facts form a local reachability graph. Cutoff or absent
// evidence returns false so Relations keeps the possible overlap. This checker
// consumes caller-established affine facts; it does not infer arithmetic safety.
namespace Buk.Mir

open Buk.Base

type AffineValue =
    | AffineConstant of uint64
    | AffineLocal of LocalId
    | AffineLocalPlusConstant of LocalId * int64

type AffineFact =
    | AffineEqual of AffineValue * AffineValue
    | AffineNotEqual of AffineValue * AffineValue
    | AffineLessThan of AffineValue * AffineValue
    | AffineLessOrEqual of AffineValue * AffineValue
    | AffineInterval of AffineValue * uint64 * uint64
    | AffineCutoff

type AffineRange =
    { Start: AffineValue
      EndExclusive: AffineValue }

type DisjointnessTelemetry =
    { AffineQueries: int
      ProofDepth: int
      WorklistOperations: int
      CutoffCount: int }

[<RequireQualifiedAccess>]
module MirDisjointness =
    let maximumFacts = 128

    let private normalize =
        function
        | AffineLocal local -> Some(local, 0L)
        | AffineLocalPlusConstant(local, offset) -> Some(local, offset)
        | AffineConstant _ -> None

    let private sameFact left right first second =
        (left = first && right = second) || (left = second && right = first)

    let private directLessOrEqual left right =
        left = right
        || (match left, right with
            | AffineConstant left, AffineConstant right -> left <= right
            | (AffineLocal _ | AffineLocalPlusConstant _), (AffineLocal _ | AffineLocalPlusConstant _) ->
                match normalize left, normalize right with
                | Some(leftLocal, leftOffset), Some(rightLocal, rightOffset) ->
                    leftLocal = rightLocal && leftOffset <= rightOffset
                | _ -> false
            | _ -> false)

    let private edges facts =
        facts
        |> List.collect (function
            | AffineEqual(left, right) -> [ left, right; right, left ]
            | AffineLessThan(left, right)
            | AffineLessOrEqual(left, right) -> [ left, right ]
            | AffineInterval(value, lower, upper) when lower <= upper ->
                [ AffineConstant lower, value; value, AffineConstant upper ]
            | _ -> [])
        |> List.distinct

    // Each endpoint is visited once in the admitted finite graph. Equality edges
    // are bidirectional; strict inequalities also imply non-strict reachability.
    let private reachable facts left right =
        if directLessOrEqual left right then
            true, 0, 0
        else
            let outgoing = edges facts |> List.groupBy fst |> Map.ofList
            let pending = System.Collections.Generic.Queue<AffineValue * int>()
            let visited = System.Collections.Generic.HashSet<AffineValue>()
            pending.Enqueue(left, 0)
            visited.Add left |> ignore
            let mutable found = None
            let mutable operations = 0

            while pending.Count > 0 && found.IsNone do
                let current, depth = pending.Dequeue()
                operations <- operations + 1

                for _, next in Map.tryFind current outgoing |> Option.defaultValue [] do
                    if next = right || directLessOrEqual next right then
                        found <- Some(depth + 1)
                    elif visited.Add next then
                        pending.Enqueue(next, depth + 1)

            found.IsSome, found |> Option.defaultValue 0, operations

    // Charge the supplied list before deduplication: duplicates cannot evade the
    // fact limit, and a sticky upstream cutoff cannot regain proof authority.
    let private admitted (facts: AffineFact list) =
        if facts.Length > maximumFacts || List.contains AffineCutoff facts then
            None
        else
            Some(List.distinct facts)

    let private telemetry proved depth operations cutoff =
        { AffineQueries = 1
          ProofDepth = if proved then max 1 depth else 0
          WorklistOperations = operations
          CutoffCount = cutoff }

    let proveDistinct facts left right =
        match admitted facts with
        | None -> false, telemetry false 0 0 1
        | Some facts ->
            let direct =
                match left, right with
                | AffineConstant left, AffineConstant right -> left <> right
                | _ when
                    facts
                    |> List.exists (function
                        | AffineNotEqual(first, second) -> sameFact left right first second
                        | _ -> false)
                    ->
                    true
                | (AffineLocal _ | AffineLocalPlusConstant _), (AffineLocal _ | AffineLocalPlusConstant _) ->
                    match normalize left, normalize right with
                    | Some(leftLocal, leftOffset), Some(rightLocal, rightOffset) ->
                        leftLocal = rightLocal && leftOffset <> rightOffset
                    | _ -> false
                | _ -> false

            if direct then
                true, telemetry true 1 0 0
            else
                let leftBeforeRight, leftDepth, leftOperations = reachable facts left right
                let rightBeforeLeft, rightDepth, rightOperations = reachable facts right left

                let proved =
                    (leftBeforeRight
                     && facts
                        |> List.exists (function
                            | AffineLessThan(first, second) -> first = left && second = right
                            | _ -> false))
                    || (rightBeforeLeft
                        && facts
                           |> List.exists (function
                               | AffineLessThan(first, second) -> first = right && second = left
                               | _ -> false))

                proved, telemetry proved (max leftDepth rightDepth) (leftOperations + rightOperations) 0

    let proveRanges facts left right =
        match admitted facts with
        | None -> false, telemetry false 0 0 1
        | Some facts ->
            let leftValid, leftDepth, leftOperations =
                reachable facts left.Start left.EndExclusive

            let rightValid, rightDepth, rightOperations =
                reachable facts right.Start right.EndExclusive

            let leftBeforeRight, lrDepth, lrOperations =
                reachable facts left.EndExclusive right.Start

            let rightBeforeLeft, rlDepth, rlOperations =
                reachable facts right.EndExclusive left.Start

            let proved = leftValid && rightValid && (leftBeforeRight || rightBeforeLeft)

            proved,
            telemetry
                proved
                (List.max [ leftDepth; rightDepth; lrDepth; rlDepth ])
                (leftOperations + rightOperations + lrOperations + rlOperations)
                0
