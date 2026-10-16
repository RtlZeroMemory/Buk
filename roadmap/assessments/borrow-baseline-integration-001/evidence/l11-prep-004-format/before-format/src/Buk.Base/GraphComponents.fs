// What this file is:
// The one strongly-connected-component algorithm of the compiler, and its one
// whole-reachable-set judgment.
// What it does:
// Splits a finite directed graph, given as its nodes and a successor function, into its
// strongly connected components. Each component comes after every component it reaches,
// and its members are sorted. `allReachable` judges every node reachable from a root once.
// Why and how:
// Iterative Tarjan over an explicit work stack of (node, successors not yet visited), so a
// long chain never recurses once per node (fsharp-code-standards, worklists). Successors
// outside the node set are ignored. The call-graph schedulers (MirSummaryScheduler,
// Execution), the binder's type-graph classification (recursive storage, RS1) and the
// backend cleanup plan share this one owner, so their component membership agrees.
// `allReachable` is the shared walk of the retire and discharge judgments over owned
// storage (binder, HIR and MIR readings): one visited set, so a recursive back edge or a
// shared descendant adds nothing and a storage-recursive type is judged by its finite
// member set (RS1, Step 5) in time linear in its edges.
namespace Buk.Base

open System.Collections.Generic

[<RequireQualifiedAccess>]
module GraphComponents =
    /// The strongly connected components of the graph over `nodes`, each component after
    /// every component it reaches (callees before callers), each one's members sorted.
    /// The order of components that do not reach each other follows the order of `nodes`.
    let components (nodes: 'Node list) (successors: 'Node -> 'Node list) : 'Node list list =
        let index = Dictionary<'Node, int>()
        let lowLink = Dictionary<'Node, int>()
        let onStack = HashSet<'Node>()
        let stack = Stack<'Node>()
        let result = ResizeArray<'Node list>()
        let nodeSet = HashSet<'Node>(nodes)
        let mutable next = 0

        let enter node =
            index[node] <- next
            lowLink[node] <- next
            next <- next + 1
            stack.Push node
            onStack.Add node |> ignore

        let visit root =
            let work = Stack<'Node * 'Node list>()
            enter root
            work.Push(root, successors root)

            while work.Count > 0 do
                match work.Pop() with
                | node, successor :: rest ->
                    work.Push(node, rest)

                    if nodeSet.Contains successor then
                        if not (index.ContainsKey successor) then
                            enter successor
                            work.Push(successor, successors successor)
                        elif onStack.Contains successor then
                            lowLink[node] <- min lowLink[node] index[successor]
                | node, [] ->
                    if work.Count > 0 then
                        let parent = fst (work.Peek())
                        lowLink[parent] <- min lowLink[parent] lowLink[node]

                    if lowLink[node] = index[node] then
                        let members = ResizeArray<'Node>()
                        let mutable popping = true

                        while popping do
                            let member' = stack.Pop()
                            onStack.Remove member' |> ignore
                            members.Add member'
                            popping <- member' <> node

                        result.Add(members |> Seq.sort |> Seq.toList)

        for node in nodes do
            if not (index.ContainsKey node) then
                visit node

        result |> Seq.toList

    /// Whether every node reachable from `root` is admitted. `admit` judges one node: `None`
    /// rejects it, and `Some successors` admits it and names the nodes the walk must also
    /// judge. Each node is judged once: a revisit (a cycle's back edge or a shared
    /// descendant) adds nothing, so the answer is the greatest fixed point over the
    /// reachable set, computed with an explicit work stack.
    let allReachable (admit: 'Node -> 'Node list option) (root: 'Node) : bool =
        let visited = HashSet<'Node>()
        let pending = Stack<'Node>()
        let mutable admitted = true
        pending.Push root

        while admitted && pending.Count > 0 do
            let node = pending.Pop()

            if visited.Add node then
                match admit node with
                | None -> admitted <- false
                | Some successors ->
                    for successor in successors do
                        pending.Push successor

        admitted
