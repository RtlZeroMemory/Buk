// What this file is:
// MirStoreRecovery owns reaching definitions of MIR places.
// What it does:
// Walks the shared point graph to whole/field stores, entry values and unknown
// mutations, preserving selection paths and exactness for its consumers.
// Why and how:
// The caller supplies current parameter and call/capture mutation facts. One
// traversal owns overwrite cuts; invocation-local callers own their result caches.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base

module internal MirStoreRecovery =
    open BorrowPlaces

    // `followMoves` asks for the storage a moved owner still names: a retiring
    // transfer ends the descriptor's value, not the identity of its stable storage.
    let private reachingCore followMoves (graph: MirFunctionGraph) isParameter changedAt replacedAt at local selection =
        let pending = Stack<PointId * PointId>()
        let visited = HashSet<PointId * PointId>()
        let stores = ResizeArray<PointId * MirValue * PlaceProjection list>()
        let mutations = ResizeArray<PointId * PointId * bool>()
        let mutable unknown = false
        // A path that reaches the local's declaration holds no value of it there.
        let mutable uninitialized = false
        let mutable reachedEntry = false

        let previous at =
            if at = graph.Entry then
                reachedEntry <- true

                if not (isParameter local) then
                    unknown <- true

            match DenseMap.tryFind at graph.Predecessors with
            | Some values -> values |> List.iter (fun previous -> pending.Push(previous, at))
            | None when at <> graph.Entry -> unknown <- true
            | None -> ()

        previous at

        while pending.Count > 0 do
            let at, next = pending.Pop()

            if visited.Add(at, next) then
                let instruction, roots = graph.Entries[at]
                // A retiring passing/transfer form consumes this descriptor on
                // evaluation. A returned failure value is a new carrier; an
                // explicit restoration is a new physical store of this local.
                let rec retires (value: MirValue) =
                    match value.Kind with
                    | MirPass(_, Take, true, _, { Kind = MirLoadLocal source })
                    | MirTransfer(true, _, { Kind = MirLoadLocal source }) when source = local -> true
                    | _ -> MirValue.children value |> List.exists retires

                match instruction with
                | Some(MirSnapshotLocal(target, value))
                | Some((MirInitializeLocal(target, value) | MirStoreLocal(target, value))) when target = local ->
                    // The store occurs after its value has evaluated. Even a call
                    // in that value cannot preserve the descriptor it replaces.
                    stores.Add(at, value, [])
                | Some(MirStorageDead target)
                | Some(MirRetireLocal(target, _)) when target = local -> uninitialized <- true
                | _ when not followMoves && roots |> List.exists retires -> uninitialized <- true
                | _ when changedAt at ->
                    let preservesPrevious = not (replacedAt at next)
                    mutations.Add(at, next, preservesPrevious)
                    // The caller proves replacement on this completed edge.
                    if preservesPrevious then
                        unknown <- true
                        previous at
                | Some(MirStoreField(target, [], _)) when target = local ->
                    // An admitted empty path writes through a MutView; it does
                    // not replace the carrier descriptor or its provenance.
                    previous at
                | Some(MirStoreField(target, path, value)) when target = local ->
                    let path = path |> List.map (snd >> FieldProjection)

                    if selectCarrierPath selection path |> Option.isSome then
                        stores.Add(at, value, path)

                    if not (startsWith path selection) then
                        previous at
                | Some(MirDeclareLocal(target, _, _)) when target = local -> uninitialized <- true
                | _ -> previous at

        // The stores are all the local's values at `at` (`exact`) unless a path
        // reaches no store; `exact` also holds when those paths only reach the
        // local's declaration, where it holds no value.
        let initialized = stores.Count > 0 || mutations.Count > 0 || reachedEntry
        let exact = not unknown && (initialized || uninitialized)

        let result =
            stores |> Seq.toList,
            (unknown || uninitialized || not initialized),
            reachedEntry,
            mutations |> Seq.toList,
            exact

        result

    let reaching graph isParameter changedAt replacedAt at local selection =
        reachingCore false graph isParameter changedAt replacedAt at local selection

    let reachingThroughMoves graph isParameter changedAt replacedAt at local selection =
        reachingCore true graph isParameter changedAt replacedAt at local selection

    // Unknown Change operations may rearrange the root's held fields (WC-15).
    // Preserve an origin when it reaches any part of that root before a mutation;
    // a complete replacement still cuts it. Cycles and work limits keep the ceiling.
    let originReaches reachingAt entered enteredEdge at selection =
        let cache = Dictionary<PointId * PlaceProjection list, bool>()
        let mutable work = 0

        let rec reaches visiting at selection =
            let key = at, selection

            match cache.TryGetValue key with
            | true, found -> found
            | _ ->
                work <- work + 1

                if
                    work > QueryLimits.defaults.MaxMirWork
                    || Set.count visiting >= QueryLimits.defaults.MaxDepth
                    || Set.contains key visiting
                then
                    true
                else
                    let definitions, _, _, mutations, _ = reachingAt at selection

                    let found =
                        (definitions |> List.exists (fun (point, _, _) -> entered point))
                        || (mutations
                            |> List.exists (fun (point, completed, _) -> entered point || enteredEdge point completed))
                        || (mutations
                            |> List.exists (fun (point, _, preservesPrevious) ->
                                preservesPrevious && reaches (Set.add key visiting) point []))

                    cache[key] <- found
                    found

        reaches Set.empty at selection
