namespace Buk.Semantics

[<RequireQualifiedAccess>]
module Specialization =
    let immediateParents subsumes child candidates =
        let parents = candidates |> List.filter (fun candidate -> subsumes candidate child)

        parents
        |> List.filter (fun candidate ->
            parents
            |> List.forall (fun other -> candidate = other || not (subsumes candidate other)))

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
