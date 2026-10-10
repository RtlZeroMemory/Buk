// What this file is:
// DenseAnalysis is the one dense-state toolkit of the per-function MIR analyses
// (flow, cleanup and relation verification, and the boundary borrow analyses).
// What it does:
// Gives graph analyses integer-indexed state: strongly connected component order
// for reachability pruning.
// Why and how:
// PERF-VERIFY-001 T3.7/T3.12 replace per-step persistent maps and repeated graph
// walks by state indexed once per analysis. Nothing here selects an order, a
// diagnostic or a fact: callers keep their own visiting order and use these
// structures only to answer the same questions faster. No state outlives the
// analysis that builds it.
namespace Buk.Mir

open System.Collections.Generic

module internal DenseAnalysis =
    // Tarjan's components, iteratively, over `nodes` in the given order. Components are
    // numbered in completion order, so every edge u -> v has index v <= index u: a node
    // reachable from p has an index at most p's. A successor that is not a node is ignored.
    let componentIndex (nodes: 'T seq) (successors: 'T -> 'T list) =
        let index = Dictionary<'T, int>(HashIdentity.Structural)
        let low = Dictionary<'T, int>(HashIdentity.Structural)
        let componentOf = Dictionary<'T, int>(HashIdentity.Structural)
        let known = HashSet<'T>(nodes, HashIdentity.Structural)
        let stack = Stack<'T>()
        let onStack = HashSet<'T>(HashIdentity.Structural)
        let frames = Stack<'T * 'T list>()
        let mutable counter = 0
        let mutable components = 0

        let enter node =
            index[node] <- counter
            low[node] <- counter
            counter <- counter + 1
            stack.Push node
            onStack.Add node |> ignore
            frames.Push(node, successors node |> List.filter known.Contains)

        let close node =
            if low[node] = index[node] then
                let mutable finished = false

                while not finished do
                    let member' = stack.Pop()
                    onStack.Remove member' |> ignore
                    componentOf[member'] <- components
                    finished <- member' = node

                components <- components + 1

        for root in known |> Seq.toList do
            if not (index.ContainsKey root) then
                enter root

                while frames.Count > 0 do
                    match frames.Pop() with
                    | node, next :: rest ->
                        frames.Push(node, rest)

                        if not (index.ContainsKey next) then
                            enter next
                        elif onStack.Contains next then
                            low[node] <- min low[node] index[next]
                    | node, [] ->
                        close node

                        if frames.Count > 0 then
                            let parent, _ = frames.Peek()
                            low[parent] <- min low[parent] low[node]

        componentOf
