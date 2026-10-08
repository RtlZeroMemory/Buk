// What this file is:
// The one strongly-connected-component algorithm of the compiler.
// What it does:
// Splits a finite directed graph, given as its nodes and a successor function, into its
// strongly connected components. Each component comes after every component it reaches,
// and its members are sorted.
// Why and how:
// Iterative Tarjan over an explicit work stack of (node, successors not yet visited), so a
// long chain never recurses once per node (fsharp-code-standards, worklists). Successors
// outside the node set are ignored. The call-graph schedulers (MirSummaryScheduler,
// Execution), the binder's type-graph classification (recursive storage, RS1) and the
// backend cleanup plan share this one owner, so their component membership agrees.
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
