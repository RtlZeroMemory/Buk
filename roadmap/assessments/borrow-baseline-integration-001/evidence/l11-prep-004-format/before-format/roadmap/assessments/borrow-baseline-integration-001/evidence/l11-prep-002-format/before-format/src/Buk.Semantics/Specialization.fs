// What this file is:
// The Specialization prerequisite and parent-selection algorithms.
// What it does:
// Expands assumptions, chooses unique most-specific candidates and proves prerequisites.
// Why and how:
// Callers supply matching and parent relations; this module does no type unification.
// Per-call visited state detects cycles, while explicit work checks bound proof attempts.

namespace Buk.Semantics

[<RequireQualifiedAccess>]
module Specialization =
    // Breadth-first discovery preserves first-admission order. Charge every attempted
    // admission, including duplicates; exceed 1,048,576 attempts by raising BND001.
    let expandPrerequisites prerequisites assumptions =
        let found = System.Collections.Generic.HashSet<_>()
        let pending = System.Collections.Generic.Queue<_>()
        let ordered = ResizeArray<_>()
        let mutable work = 0

        let admit assumption =
            work <- work + 1

            if work > 1048576 then
                invalidOp "BND001 interface prerequisite expansion exceeds the admitted work budget"

            if found.Add assumption then
                ordered.Add assumption
                pending.Enqueue assumption

        assumptions |> Seq.iter admit

        while pending.Count > 0 do
            prerequisites (pending.Dequeue()) |> Seq.iter admit

        ordered |> Seq.toList

    // Keep subsuming candidates with no intervening parent in this supplied set.
    // This pairwise filter has no separate work limit; the caller owns candidate admission.
    let immediateParents subsumes child candidates =
        let parents = candidates |> List.filter (fun candidate -> subsumes candidate child)

        parents
        |> List.filter (fun candidate ->
            parents
            |> List.forall (fun other -> candidate = other || not (subsumes candidate other)))

    // Remove candidates that are ancestors of another candidate; ambiguity and absence
    // both return None. The visited set cuts parent cycles, but this recursive walk
    // has no numeric depth/work limit and assumes a finite caller-supplied parent graph.
    let selectMostSpecific parentOf candidates =
        let rec isAncestor visiting ancestor candidate =
            if Set.contains candidate visiting then
                false
            else
                match parentOf candidate with
                | Some parent when parent = ancestor -> true
                | Some parent -> isAncestor (Set.add candidate visiting) ancestor parent
                | None -> false

        candidates
        |> List.filter (fun candidate ->
            candidates
            |> List.exists (fun other -> candidate <> other && isAncestor Set.empty candidate other)
            |> not)
        |> function
            | [ selected ] -> Some selected
            | _ -> None

    // An available assumption succeeds before cycle rejection. Otherwise prove all
    // prerequisites of each matching candidate, then require one most-specific survivor.
    // Charge proof calls plus candidate counts (limit 1,048,576); reject a visiting set
    // above 1,024 on entry. These checks do not budget work inside caller callbacks
    // or the separate recursive parent walk, and no cross-branch proof cache is retained.
    let provesPrerequisites available candidates requirements =
        let mutable work = 0

        let rec prove visiting requirement =
            work <- work + 1

            if work > 1048576 || Set.count visiting > 1024 then
                invalidOp "BND001 conformance prerequisite proof exceeds the admitted work budget"

            if available requirement then
                true
            elif Set.contains requirement visiting then
                false
            else
                let matches = candidates requirement
                work <- work + List.length matches

                if work > 1048576 then
                    invalidOp "BND001 conformance prerequisite proof exceeds the admitted work budget"

                let admitted =
                    matches
                    |> List.filter (fun (_, _, prerequisites) ->
                        prerequisites |> List.forall (prove (Set.add requirement visiting)))

                let parents = admitted |> List.map (fun (id, parent, _) -> id, parent) |> Map.ofList

                selectMostSpecific
                    (fun id -> Map.tryFind id parents |> Option.flatten)
                    (admitted |> List.map (fun (id, _, _) -> id))
                |> Option.isSome

        requirements |> List.forall (prove Set.empty)
