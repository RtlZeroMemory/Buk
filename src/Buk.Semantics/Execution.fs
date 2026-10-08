// What this file is:
// Execution kinds, equations and the Execution inference module.
// What it does:
// Infers actual execution and RuntimeHost reachability from local calls and imported facts.
// Why and how:
// Local recursion is condensed into SCCs before propagating summaries to callers;
// declaration ceilings are returned separately for the caller to validate and publish.

namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type ExecutionKind =
    | Direct
    | Selectable
    | Suspending

type ExecutionCeiling =
    | Inferred
    | AdmitsSelectable
    | RequiresSuspending

type AwaitViability =
    | AwaitRequired
    | AwaitRetained
    | AwaitImpossible

type AwaitSite =
    | ExplicitAwait
    | AwaitForProtocol of FunctionId

type ExecutionEquation =
    { FunctionId: FunctionId
      Ceiling: ExecutionCeiling
      Calls: FunctionId list
      Intrinsic: ExecutionKind
      EntersRuntimeHost: bool }

type ExecutionTelemetry =
    { NodesVisited: int
      EdgesVisited: int
      SccCount: int
      WorklistOperations: int }

[<RequireQualifiedAccess>]
module Execution =
    let redundantAwaitFix range =
        if Buk.SourceSyntax.SyntheticOrigin.isSynthetic range then
            None
        else
            Some
                { Id = "CAN021"
                  Range = TextRange.create range.Start "await".Length
                  Replacement = ""
                  Message = "await selects a Direct operation that cannot suspend"
                  Facts = [ "proof", "selected-execution-direct" ] }

    let join left right =
        match left, right with
        | Suspending, _
        | _, Suspending -> Suspending
        | Selectable, _
        | _, Selectable -> Selectable
        | Direct, Direct -> Direct

    let satisfies ceiling actual =
        match ceiling, actual with
        | Inferred, _
        | AdmitsSelectable, _
        | RequiresSuspending, Suspending -> true
        | RequiresSuspending, _ -> false

    // Publication follows the declared boundary even when the body infers another kind.
    // Callers validate satisfies separately; published itself emits no diagnostic.
    let published ceiling actual =
        match ceiling with
        | Inferred -> actual
        | AdmitsSelectable -> Selectable
        | RequiresSuspending -> Suspending

    let awaitViability execution =
        match execution with
        | Direct -> AwaitImpossible
        | Selectable -> AwaitRetained
        | Suspending -> AwaitRequired

    let crossingRequired execution = execution <> Direct

    let private inferSummaries
        (imports: IReadOnlyDictionary<FunctionId, ExecutionKind>)
        (runtimeHostImports: IReadOnlyDictionary<FunctionId, bool>)
        equations
        =
        // Equation IDs are supplied by the owning semantic context. Local edges use
        // the dense sorted index; targets outside it contribute only supplied import facts.
        let ordered =
            equations |> List.sortBy (fun equation -> FunctionId.value equation.FunctionId)

        let nodeByFunction =
            ordered
            |> List.mapi (fun index equation -> equation.FunctionId, index)
            |> Map.ofList

        let graph =
            ordered
            |> List.map (fun equation ->
                equation.Calls
                |> List.choose (fun target -> Map.tryFind target nodeByFunction)
                |> List.distinct
                |> List.toArray)
            |> List.toArray

        let reverse = Array.init ordered.Length (fun _ -> ResizeArray<int>())

        for source = 0 to graph.Length - 1 do
            for target in graph[source] do
                reverse[target].Add source

        // Iterative Kosaraju traverses local call edges without recursive DFS frames.
        let visited = Array.create ordered.Length false
        let finish = ResizeArray<int>()

        for root = 0 to ordered.Length - 1 do
            if not visited[root] then
                let stack = Stack<int * bool>()
                stack.Push(root, false)

                while stack.Count > 0 do
                    let node, expanded = stack.Pop()

                    if expanded then
                        finish.Add node
                    elif not visited[node] then
                        visited[node] <- true
                        stack.Push(node, true)

                        for target in graph[node] do
                            if not visited[target] then
                                stack.Push(target, false)

        let componentOf = Array.create ordered.Length -1
        let mutable componentCount = 0

        for finishIndex = finish.Count - 1 downto 0 do
            let root = finish[finishIndex]

            if componentOf[root] = -1 then
                let stack = Stack<int>()
                stack.Push root
                componentOf[root] <- componentCount

                while stack.Count > 0 do
                    let node = stack.Pop()

                    for source in reverse[node] do
                        if componentOf[source] = -1 then
                            componentOf[source] <- componentCount
                            stack.Push source

                componentCount <- componentCount + 1

        // Every function in a recursive component receives its component summary.
        // Import/intrinsic seeds precede propagation; unknown targets add no fact here.
        let componentValues = Array.create componentCount Direct
        let componentRuntimeHosts = Array.create componentCount false
        let componentDependencies = Array.init componentCount (fun _ -> HashSet<int>())
        let componentDependents = Array.init componentCount (fun _ -> HashSet<int>())

        for node = 0 to ordered.Length - 1 do
            let scc = componentOf[node]
            let equation = ordered[node]
            componentValues[scc] <- join componentValues[scc] equation.Intrinsic
            componentRuntimeHosts[scc] <- componentRuntimeHosts[scc] || equation.EntersRuntimeHost

            for target in equation.Calls do
                match Map.tryFind target nodeByFunction with
                | Some targetNode ->
                    let dependency = componentOf[targetNode]

                    if dependency <> scc && componentDependencies[scc].Add dependency then
                        componentDependents[dependency].Add scc |> ignore
                | None ->
                    match imports.TryGetValue target with
                    | true, execution -> componentValues[scc] <- join componentValues[scc] execution
                    | _ -> ()

                    match runtimeHostImports.TryGetValue target with
                    | true, enters -> componentRuntimeHosts[scc] <- componentRuntimeHosts[scc] || enters
                    | _ -> ()

        // Values only rise through Direct/Selectable/Suspending and false/true.
        // Requeue callers only on change and suppress duplicate pending entries.
        // This solver has no numeric work cutoff or cancellation check; telemetry
        // records processed components rather than enforcing a request budget.
        let worklist = Queue<int>()
        let queued = Array.create componentCount true

        for scc = 0 to componentCount - 1 do
            worklist.Enqueue scc

        let mutable worklistOperations = 0

        while worklist.Count > 0 do
            let scc = worklist.Dequeue()
            queued[scc] <- false
            worklistOperations <- worklistOperations + 1

            let inferred =
                componentDependencies[scc]
                |> Seq.fold (fun state dependency -> join state componentValues[dependency]) componentValues[scc]

            let entersRuntimeHost =
                componentDependencies[scc]
                |> Seq.exists (fun dependency -> componentRuntimeHosts[dependency])
                || componentRuntimeHosts[scc]

            if
                inferred <> componentValues[scc]
                || entersRuntimeHost <> componentRuntimeHosts[scc]
            then
                componentValues[scc] <- inferred
                componentRuntimeHosts[scc] <- entersRuntimeHost

                for dependent in componentDependents[scc] do
                    if not queued[dependent] then
                        queued[dependent] <- true
                        worklist.Enqueue dependent

        let result =
            ordered
            |> List.mapi (fun index equation ->
                equation.FunctionId,
                componentValues[componentOf[index]],
                equation.Ceiling,
                componentRuntimeHosts[componentOf[index]])

        result,
        { NodesVisited = ordered.Length
          EdgesVisited =
            ordered
            |> List.sumBy (fun equation -> equation.Calls |> List.distinct |> List.length)
          SccCount = componentCount
          WorklistOperations = worklistOperations }

    let inferWithTelemetry (imports: IReadOnlyDictionary<FunctionId, ExecutionKind>) equations =
        let runtimeHosts = Dictionary<FunctionId, bool>()
        let summaries, telemetry = inferSummaries imports runtimeHosts equations

        summaries
        |> List.map (fun (id, execution, ceiling, _) -> id, execution, ceiling),
        telemetry

    let inferRuntimeHostEntries imports runtimeHostImports equations =
        inferSummaries imports runtimeHostImports equations
        |> fst
        |> List.map (fun (id, _, _, enters) -> id, enters)

    let infer imports equations =
        inferWithTelemetry imports equations |> fst
