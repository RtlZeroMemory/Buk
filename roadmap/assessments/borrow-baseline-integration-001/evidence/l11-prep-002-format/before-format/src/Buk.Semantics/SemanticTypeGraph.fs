// What this file is:
// SemanticTypeGraph owns shared bounded graph walks over caller-supplied identities.
// What it does:
// Computes reachability, containment, value cycles and structural pair matches.
// Why and how:
// Callers supply roots and edges; queues/stacks and visited sets make cycle handling
// explicit. Containment owns one reverse graph, per-needle closures and cumulative
// work for its lifetime. Other walks keep traversal state local and use the
// caller's work callback where supplied.
// These walks never allocate semantic identities or complete declarations.
namespace Buk.Semantics

open System.Collections.Generic

[<RequireQualifiedAccess>]
module SemanticTypeGraph =
    let private maxNodes = 16384
    let private maxEdges = 65536
    let private maxWork = 1048576L

    let private reverseGraph checkWork roots children =
        let roots =
            roots
            |> Seq.map (fun root ->
                checkWork ()
                root)
            |> Set.ofSeq

        if roots.Count > maxNodes then
            invalidOp "BND001 semantic type graph exceeds the admitted node budget"

        let parents = Dictionary<_, ResizeArray<_>>()
        let mutable edges = 0

        for root in roots do
            checkWork ()

            let dependencies =
                children root
                |> Seq.filter (fun child ->
                    checkWork ()
                    roots.Contains child)
                |> Seq.distinct
                |> Seq.toArray

            edges <- edges + dependencies.Length

            if edges > maxEdges then
                invalidOp "BND001 semantic type graph exceeds the admitted edge budget"

            for dependency in dependencies do
                checkWork ()

                match parents.TryGetValue dependency with
                | true, values -> values.Add root
                | false, _ -> parents[dependency] <- ResizeArray([ root ])

        roots, parents, edges

    let typesReachingWithWork checkWork roots children seeds =
        let roots, parents, _ = reverseGraph checkWork roots children

        let reached =
            HashSet<_>(
                seeds
                |> Seq.filter (fun seed ->
                    checkWork ()
                    roots.Contains seed)
            )

        let pending = Queue<_>(reached)

        while pending.Count > 0 do
            checkWork ()

            match parents.TryGetValue(pending.Dequeue()) with
            | true, values ->
                for parent in values do
                    checkWork ()

                    if reached.Add parent then
                        pending.Enqueue parent
            | false, _ -> ()

        reached
        |> Seq.map (fun item ->
            checkWork ()
            item)
        |> Set.ofSeq

    let typesReaching roots children seeds =
        typesReachingWithWork ignore roots children seeds

    let containsWithWork checkWork tryCached children needle root =
        let visited = HashSet<_>()
        let parents = Dictionary<_, ResizeArray<_>>()
        let reached = HashSet<_>()
        let pending = Stack<_>()
        let mutable edges = 0
        pending.Push root

        while pending.Count > 0 do
            checkWork ()
            let current = pending.Pop()

            if visited.Add current then
                if visited.Count > maxNodes then
                    invalidOp "BND001 semantic type graph exceeds the admitted node budget"

                match if current = needle then Some true else tryCached current with
                | Some true -> reached.Add current |> ignore
                | Some false -> ()
                | None ->
                    let dependencies =
                        children current
                        |> Seq.map (fun child ->
                            checkWork ()
                            child)
                        |> Seq.distinct

                    for child in dependencies do
                        checkWork ()
                        edges <- edges + 1

                        if edges > maxEdges then
                            invalidOp "BND001 semantic type graph exceeds the admitted edge budget"

                        match parents.TryGetValue child with
                        | true, values -> values.Add current
                        | _ -> parents[child] <- ResizeArray([ current ])

                        if not (visited.Contains child) then
                            pending.Push child

        let propagation = Queue<_>(reached)

        while propagation.Count > 0 do
            checkWork ()

            match parents.TryGetValue(propagation.Dequeue()) with
            | true, values ->
                for parent in values do
                    checkWork ()

                    if reached.Add parent then
                        propagation.Enqueue parent
            | _ -> ()

        let results =
            visited
            |> Seq.map (fun current ->
                checkWork ()
                current, reached.Contains current)
            |> Seq.toList

        reached.Contains root, results

    // The reverse graph is built once. All queries share cached ancestor sets and
    // one cumulative work counter; equality does not consume work. A failed query
    // retains its charged work and never publishes an incomplete closure.
    type Containment<'Node when 'Node: comparison> =
        private
            { Roots: Set<'Node>
              Parents: Dictionary<'Node, ResizeArray<'Node>>
              Closures: Dictionary<'Node, HashSet<'Node>>
              mutable Work: int64 }

    let containment roots children =
        let roots, parents, edges = reverseGraph ignore roots children

        { Roots = roots
          Parents = parents
          Closures = Dictionary<_, HashSet<_>>()
          Work = int64 edges }

    let contains state needle typeId =
        if needle = typeId then
            true
        else
            let closure =
                match state.Closures.TryGetValue needle with
                | true, values -> values
                | false, _ ->
                    let values = HashSet<_>()
                    let pending = Queue<_>()

                    if state.Roots.Contains needle then
                        values.Add needle |> ignore
                        pending.Enqueue needle

                    while pending.Count > 0 do
                        state.Work <- state.Work + 1L

                        if state.Work > maxWork then
                            invalidOp "BND001 semantic type containment exceeds the admitted work budget"

                        match state.Parents.TryGetValue(pending.Dequeue()) with
                        | true, values' ->
                            for parent in values' do
                                state.Work <- state.Work + 1L

                                if state.Work > maxWork then
                                    invalidOp "BND001 semantic type containment exceeds the admitted work budget"

                                if values.Add parent then
                                    pending.Enqueue parent
                        | false, _ -> ()

                    state.Closures[needle] <- values
                    values

            closure.Contains typeId

    let typesReachingCycles roots children =
        let roots = roots |> Set.ofSeq

        if roots.Count > maxNodes then
            invalidOp "BND001 semantic type graph exceeds the admitted node budget"
        else
            let outgoing = Dictionary<_, int>()
            let parents = Dictionary<_, ResizeArray<_>>()
            let mutable edges = 0
            let mutable bounded = true

            for root in roots do
                let dependencies =
                    children root |> Seq.filter roots.Contains |> Seq.distinct |> Seq.toArray

                edges <- edges + dependencies.Length
                bounded <- bounded && edges <= maxEdges
                outgoing[root] <- dependencies.Length

                for dependency in dependencies do
                    match parents.TryGetValue dependency with
                    | true, values -> values.Add root
                    | false, _ -> parents[dependency] <- ResizeArray([ root ])

            if not bounded then
                invalidOp "BND001 semantic type graph exceeds the admitted edge budget"
            else
                let remaining = HashSet<_>(roots)

                let pending =
                    Queue<_>(
                        outgoing
                        |> Seq.choose (fun entry -> if entry.Value = 0 then Some entry.Key else None)
                    )

                while pending.Count > 0 do
                    let completed = pending.Dequeue()

                    if remaining.Remove completed then
                        match parents.TryGetValue completed with
                        | true, values ->
                            for parent in values do
                                outgoing[parent] <- outgoing[parent] - 1

                                if outgoing[parent] = 0 then
                                    pending.Enqueue parent
                        | false, _ -> ()

                remaining |> Set.ofSeq

    // An identical pair matches whatever its children are, and it still binds
    // each parameter it contains to itself: a pattern matched against a type
    // written in the pattern's own parameters (a generic conformance's target
    // selected for that same target) binds every parameter, not none.
    let tryMatchPairs
        (charge: unit -> unit)
        (parameters: Set<'Type>)
        (children: 'Type -> 'Type -> ('Type * 'Type) list option)
        (pairs: ('Type * 'Type) list)
        =
        let pending = Stack<'Type * 'Type>(pairs)
        let visited = HashSet<'Type * 'Type>()
        let mutable bindings = Map.empty<'Type, 'Type>
        let mutable matched = true

        while matched && pending.Count > 0 do
            charge ()
            let expected, found = pending.Pop()

            if parameters.Contains expected then
                match Map.tryFind expected bindings with
                | Some bound -> matched <- bound = found
                | None -> bindings <- Map.add expected found bindings
            elif not (visited.Add((expected, found))) then
                ()
            else
                match children expected found with
                | Some nested ->
                    for pair in List.rev nested do
                        pending.Push pair
                | None when expected = found -> ()
                | None -> matched <- false

        if matched then Some bindings else None
