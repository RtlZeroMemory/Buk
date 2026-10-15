// What this file is:
// Crossing-fact state, lock findings and the Concurrency analysis module.
// What it does:
// Queries type crossing facts and derives boundary lock summaries and cycle findings.
// Why and how:
// Crossing queries share an explicit state; lock analysis starts fresh per bound module.
// Both record dependencies and requeue affected owners, with explicit capacity failures.

namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type CrossingShape<'typeId> =
    | CrossingPayload of noSendRoot: bool * noSuspendRoot: bool * payload: 'typeId
    | CrossingSharePayload of noSendRoot: bool * noSuspendRoot: bool * payload: 'typeId
    | CrossingAtomicPayload of noSendRoot: bool * noSuspendRoot: bool * payload: 'typeId
    | CrossingAggregate of noSendRoot: bool * noSuspendRoot: bool * members: 'typeId list
    | CrossingNone of noSendRoot: bool * noSuspendRoot: bool

type CrossingState<'typeId when 'typeId: equality> =
    private
        { Shapes: Dictionary<'typeId, CrossingShape<'typeId>>
          Parents: Dictionary<'typeId, ResizeArray<'typeId>>
          Results: Dictionary<'typeId, Set<CrossingFact>>
          mutable Edges: int
          mutable Work: int }

type LockOrderClassification =
    | DefiniteRecursion
    | ProvenCycle
    | PotentialDynamicIdentityCycle
    | UnknownLockOrder

type LockOrderFinding =
    { Classification: LockOrderClassification
      FunctionId: FunctionId
      Before: string option
      After: string option
      Origin: TextRange }

type LockOrderAnalysis =
    { Findings: LockOrderFinding list
      EdgeCount: int
      Summaries: Map<FunctionId, LockOrderSummary> }

[<RequireQualifiedAccess>]
module Concurrency =
    // The caller owns this cache's lifetime and must keep shape/builtin answers stable.
    // Node/edge totals and fixed-point work accumulate across queries using this state.
    let createCrossingState () =
        { Shapes = Dictionary<_, _>()
          Parents = Dictionary<_, _>()
          Results = Dictionary<_, _>()
          Edges = 0
          Work = 0 }

    /// The worker-private crossing state (T5.2): copies of the shape/parent/result
    /// caches and the cumulative edge/work counters seeded with the canonical totals.
    let forkCrossingState (state: CrossingState<'typeId>) : CrossingState<'typeId> =
        { Shapes = Dictionary(state.Shapes)
          Parents =
            let parents = Dictionary<'typeId, ResizeArray<'typeId>>()

            for KeyValue(typeId, rows) in state.Parents do
                parents[typeId] <- ResizeArray(rows)

            parents
          Results = Dictionary(state.Results)
          Edges = state.Edges
          Work = state.Work }

    let queryCrossingFacts state isBuiltin resolveShape root =
        let shapes = state.Shapes
        let parents = state.Parents
        let results = state.Results

        let applyRoots noSend noSuspend facts =
            let facts =
                if noSend then
                    facts |> Set.remove SendRequired |> Set.add NoSendRequired
                else
                    facts

            if noSuspend then Set.add NoSuspendRequired facts else facts

        let shapeMembers =
            function
            | CrossingPayload(_, _, payload)
            | CrossingSharePayload(_, _, payload)
            | CrossingAtomicPayload(_, _, payload) -> [ payload ]
            | CrossingAggregate(_, _, members) -> members |> List.distinct
            | CrossingNone _ -> []

        let optimistic =
            function
            | CrossingPayload(noSend, noSuspend, _) ->
                Set.ofList [ SendRequired; ShareRequired ] |> applyRoots noSend noSuspend
            | CrossingSharePayload(noSend, noSuspend, _) -> Set.singleton ShareRequired |> applyRoots noSend noSuspend
            | CrossingAtomicPayload(noSend, noSuspend, _) ->
                Set.ofList [ SendRequired; ShareRequired; SyncRequired ]
                |> applyRoots noSend noSuspend
            | CrossingAggregate(noSend, noSuspend, _) ->
                Set.ofList [ SendRequired; ShareRequired ] |> applyRoots noSend noSuspend
            | CrossingNone(noSend, noSuspend) -> Set.empty |> applyRoots noSend noSuspend

        let evaluate typeId =
            if isBuiltin typeId then
                Set.ofList [ SendRequired; ShareRequired ]
            else
                let nested memberType =
                    results.GetValueOrDefault(memberType, Set.empty)

                match shapes[typeId] with
                | CrossingPayload(noSend, noSuspend, payload) -> nested payload |> applyRoots noSend noSuspend
                | CrossingSharePayload(noSend, noSuspend, payload) ->
                    let payloadFacts = nested payload

                    [ if payloadFacts.Contains ShareRequired then
                          ShareRequired
                      if payloadFacts.Contains NoSuspendRequired then
                          NoSuspendRequired ]
                    |> Set.ofList
                    |> applyRoots noSend noSuspend
                | CrossingAtomicPayload(noSend, noSuspend, payload) ->
                    let payloadFacts = nested payload

                    [ if payloadFacts.Contains SendRequired then
                          yield! [ SendRequired; ShareRequired; SyncRequired ]
                      if payloadFacts.Contains NoSendRequired then
                          NoSendRequired
                      if payloadFacts.Contains NoSuspendRequired then
                          NoSuspendRequired ]
                    |> Set.ofList
                    |> applyRoots noSend noSuspend
                | CrossingAggregate(noSend, noSuspend, members) ->
                    let facts = members |> List.map nested

                    [ if facts |> List.forall (Set.contains SendRequired) then
                          SendRequired
                      if facts |> List.forall (Set.contains ShareRequired) then
                          ShareRequired
                      if facts |> List.exists (Set.contains NoSendRequired) then
                          NoSendRequired
                      if facts |> List.exists (Set.contains NoSuspendRequired) then
                          NoSuspendRequired ]
                    |> Set.ofList
                    |> applyRoots noSend noSuspend
                | CrossingNone(noSend, noSuspend) -> Set.empty |> applyRoots noSend noSuspend

        if results.ContainsKey root then
            Ok results[root]
        else
            // Stage this discovery until all its shapes resolve. A resolver may re-enter
            // the shared state and commit nodes; reconcile those nodes before committing
            // this batch. A resolver Error drops this batch, not nested committed work.
            let staged = Dictionary<_, CrossingShape<_> * _ list>()
            let discovered = ResizeArray<_>()
            let pending = Queue<_>()
            let mutable stagedEdges = 0
            let mutable failure = None
            pending.Enqueue root

            while pending.Count > 0 && failure.IsNone do
                let typeId = pending.Dequeue()

                if not (shapes.ContainsKey typeId) && not (staged.ContainsKey typeId) then
                    if shapes.Count + staged.Count >= 16384 then
                        invalidOp "BND001 crossing-fact graph exceeds the admitted node budget"

                    let priorCommittedCount = shapes.Count
                    let resolved = if isBuiltin typeId then Ok None else resolveShape typeId

                    // A nested query may have committed shared nodes while resolving this shape.
                    if shapes.Count <> priorCommittedCount then
                        for stagedType in staged.Keys |> Seq.toArray do
                            if shapes.ContainsKey stagedType then
                                let _, members = staged[stagedType]
                                stagedEdges <- stagedEdges - members.Length
                                staged.Remove stagedType |> ignore

                    match resolved with
                    | Error problem -> failure <- Some problem
                    | Ok _ when shapes.ContainsKey typeId -> ()
                    | Ok definition ->
                        let shape = definition |> Option.defaultValue (CrossingNone(false, false))
                        let members = if isBuiltin typeId then [] else shapeMembers shape
                        stagedEdges <- stagedEdges + members.Length

                        if state.Edges + stagedEdges > 65536 then
                            invalidOp "BND001 crossing-fact graph exceeds the admitted edge budget"

                        staged.Add(typeId, (shape, members))
                        discovered.Add typeId

                        for memberType in members do
                            if not (shapes.ContainsKey memberType) && not (staged.ContainsKey memberType) then
                                pending.Enqueue memberType

            match failure with
            | Some problem -> Error problem
            | None ->
                if shapes.Count + staged.Count > 16384 then
                    invalidOp "BND001 crossing-fact graph exceeds the admitted node budget"

                if state.Edges + stagedEdges > 65536 then
                    invalidOp "BND001 crossing-fact graph exceeds the admitted edge budget"

                let discovered = discovered |> Seq.filter staged.ContainsKey |> Seq.toList
                state.Edges <- state.Edges + stagedEdges

                for typeId in discovered do
                    let shape, members = staged[typeId]
                    shapes.Add(typeId, shape)

                    for memberType in members do
                        match parents.TryGetValue memberType with
                        | true, values when not (values.Contains typeId) -> values.Add typeId
                        | true, _ -> ()
                        | false, _ -> parents[memberType] <- ResizeArray([ typeId ])

                // Seed optimistic shape facts before evaluating recursive dependencies.
                // Roots can remove Send or add prohibitions; recompute from current
                // children and notify parents whenever the whole fact set changes.
                for typeId in discovered do
                    results[typeId] <-
                        if isBuiltin typeId then
                            Set.ofList [ SendRequired; ShareRequired ]
                        else
                            optimistic shapes[typeId]

                let queued = HashSet<_>(discovered)
                let pending = Queue<_>(discovered)

                // Limits are 16,384 committed/staged nodes, 65,536 member edges and
                // 1,048,576 cumulative dequeues. These raise BND001 via invalidOp;
                // they are not cancellation checks or a claimed convergence rate.
                while pending.Count > 0 do
                    state.Work <- state.Work + 1

                    if state.Work > 1048576 then
                        invalidOp "BND001 crossing-fact fixed point exceeds the admitted work budget"

                    let typeId = pending.Dequeue()
                    queued.Remove typeId |> ignore
                    let facts = evaluate typeId

                    if facts <> results[typeId] then
                        results[typeId] <- facts

                        match parents.TryGetValue typeId with
                        | true, values ->
                            for parent in values do
                                if queued.Add parent then
                                    pending.Enqueue parent
                        | false, _ -> ()

                Ok(results.GetValueOrDefault(root, Set.empty))

    let crossingFacts isBuiltin tryShape =
        let state = createCrossingState ()

        fun root ->
            match queryCrossingFacts state isBuiltin (tryShape >> Ok) root with
            | Ok facts -> facts
            | Error() -> invalidOp "infallible crossing shape resolver returned a failure"

    type private LockRoot =
        | ParameterLock of int
        | LocalLock of LocalId

    type private LockPlace = { Root: LockRoot; Path: string list }

    type private Edge =
        { Before: LockPlace
          After: LockPlace
          Origin: TextRange }

    let private renderPlace =
        function
        | { Root = ParameterLock index
            Path = path } -> $"parameter[{index}]" + (path |> List.map ((+) ".") |> String.concat "")
        | { Root = LocalLock local; Path = path } ->
            $"local#{LocalId.value local}"
            + (path |> List.map ((+) ".") |> String.concat "")

    let private primitiveAcquires =
        function
        | MutexAcquire
        | MutexScopedAcquire
        | RwLockReadAcquire
        | RwLockWriteAcquire
        | RwLockScopedReadAcquire
        | RwLockScopedWriteAcquire -> true
        | RuntimeHostEntry
        | RuntimeScopeSpawn
        | LockGuardRelease
        | RetainedCallbackStart
        | RetainedCallbackFinish
        | StructuredCallbackScope
        | StructuredChildStart -> false

    let private scopedAcquire =
        function
        | MutexScopedAcquire
        | RwLockScopedReadAcquire
        | RwLockScopedWriteAcquire -> true
        | _ -> false

    let analyze (bound: BoundModule) =
        let fieldNames =
            [ yield! bound.Types; yield! bound.TypeTemplates |> List.map _.Definition ]
            |> List.collect (fun type' ->
                (type'.Fields |> List.map (fun field -> field.FieldId, field.Name))
                @ (type'.Cases
                   |> List.collect (fun case' -> case'.Fields |> List.map (fun field -> field.FieldId, field.Name))))
            |> Map.ofList

        let primitiveDefinitions =
            [ yield!
                  bound.ImportedFunctions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.ImportedFunctionTemplates
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.Functions
                  |> List.choose (fun function' ->
                      function'.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> function'.FunctionId, primitive))
              yield!
                  bound.FunctionTemplates
                  |> List.choose (fun template ->
                      template.Function.ConcurrencyPrimitive
                      |> Option.map (fun primitive -> template.Function.FunctionId, primitive)) ]
            |> Map.ofList

        let primitives =
            [ yield! primitiveDefinitions |> Map.toList
              yield!
                  bound.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId primitiveDefinitions
                      |> Option.map (fun primitive -> application.FunctionId, primitive)) ]
            |> Map.ofList


        let summaryDefinitions =
            bound.ImportedFunctions @ bound.ImportedFunctionTemplates
            |> List.map (fun function' -> function'.FunctionId, function'.LockOrder)
            |> Map.ofList

        let importedSummaries =
            [ yield! summaryDefinitions |> Map.toList
              yield!
                  bound.FunctionApplications
                  |> List.choose (fun application ->
                      Map.tryFind application.TemplateFunctionId summaryDefinitions
                      |> Option.map (fun summary -> application.FunctionId, summary)) ]
            |> Map.ofList

        let functions =
            bound.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let mutable localSummaries: Map<FunctionId, LockOrderSummary> = Map.empty
        let edges = System.Collections.Generic.Dictionary<FunctionId, ResizeArray<Edge>>()

        let acquisitions =
            System.Collections.Generic.Dictionary<FunctionId, ResizeArray<LockPlace>>()

        let unknown =
            System.Collections.Generic.Dictionary<FunctionId, ResizeArray<LockOrderFinding>>()

        let callers =
            System.Collections.Generic.Dictionary<FunctionId, System.Collections.Generic.HashSet<FunctionId>>()

        // Facts count the currently retained per-function buckets, including duplicates.
        // Reanalysis subtracts its old buckets; work never resets within this analysis.
        // Work is charged for visits, facts, dequeues and reachability pops, not every
        // host operation. Recursive expression/statement walks have no depth counter.
        let maxFacts = 1048576
        let maxWork = 8388608
        let mutable factCount = 0
        let mutable work = 0

        let charge amount =
            work <- work + amount

            if work > maxWork then
                invalidOp "BND001 lock-order analysis exceeds the admitted work budget"

        let bucket (table: System.Collections.Generic.Dictionary<_, ResizeArray<_>>) key =
            match table.TryGetValue key with
            | true, values -> values
            | _ ->
                let values = ResizeArray()
                table[key] <- values
                values

        let addFact (values: ResizeArray<_>) value =
            charge 1
            values.Add value
            factCount <- factCount + 1

            if factCount > maxFacts then
                invalidOp "BND001 lock-order analysis exceeds the admitted fact budget"

        // Rebuild this function from current callee summaries, replacing its old facts.
        // The caller dependency table persists so later callee changes trigger reanalysis.
        let analyzeFunction (function': BoundFunction) =
            let functionEdges = bucket edges function'.FunctionId
            let functionAcquisitions = bucket acquisitions function'.FunctionId
            let functionUnknown = bucket unknown function'.FunctionId

            factCount <-
                factCount
                - functionEdges.Count
                - functionAcquisitions.Count
                - functionUnknown.Count

            functionEdges.Clear()
            functionAcquisitions.Clear()
            functionUnknown.Clear()

            let parameters =
                function'.Parameters
                |> List.indexed
                |> List.map (fun (index, parameter) -> parameter.LocalId, index)
                |> Map.ofList

            let rec place (value: BoundExpression) =
                match value.Kind with
                | BoundPass(_, _, _, _, nested)
                | BoundTransfer(_, _, nested) -> place nested
                | BoundField(receiver, field) ->
                    place receiver
                    |> Option.bind (fun (value: LockPlace) ->
                        Map.tryFind field fieldNames
                        |> Option.map (fun name ->
                            { value with
                                Path = value.Path @ [ name ] }))
                | BoundLocal local ->
                    Some
                        { Root =
                            Map.tryFind local parameters
                            |> Option.map ParameterLock
                            |> Option.defaultValue (LocalLock local)
                          Path = [] }
                | _ -> None

            let addAcquire (held: LockPlace list) (acquired: LockPlace) origin =
                addFact functionAcquisitions acquired

                for owner in held do
                    addFact
                        functionEdges
                        { Before = owner
                          After = acquired
                          Origin = origin }

            let callPrimitive (value: BoundExpression) =
                match value.Kind with
                | BoundCall(target, _, _, arguments) ->
                    Map.tryFind target primitives
                    |> Option.bind (fun primitive ->
                        arguments
                        |> List.tryHead
                        |> Option.bind place
                        |> Option.map (fun lock -> primitive, lock))
                | _ -> None

            let instantiate arguments (boundary: BoundaryPlace) =
                match boundary.Root with
                | ParameterRoot index ->
                    arguments
                    |> List.tryItem index
                    |> Option.bind place
                    |> Option.map (fun value ->
                        { value with
                            Path = value.Path @ boundary.Path })
                | ReceiverRoot ->
                    arguments
                    |> List.tryHead
                    |> Option.bind place
                    |> Option.map (fun value ->
                        { value with
                            Path = value.Path @ boundary.Path })
                | EnvironmentRoot -> None
                | ResultRoot -> None

            let summary target =
                Map.tryFind target localSummaries
                |> Option.orElseWith (fun () -> Map.tryFind target importedSummaries)

            let applySummary target arguments held origin =
                if functions.ContainsKey target then
                    let dependents =
                        match callers.TryGetValue target with
                        | true, values -> values
                        | _ ->
                            let values = System.Collections.Generic.HashSet<FunctionId>()
                            callers[target] <- values
                            values

                    dependents.Add function'.FunctionId |> ignore

                match summary target with
                | Some value ->
                    for acquired in value.Acquisitions |> List.choose (instantiate arguments) do
                        addAcquire held acquired origin

                    for edge in value.Edges do
                        match instantiate arguments edge.Before, instantiate arguments edge.After with
                        | Some before, Some after ->
                            addFact
                                functionEdges
                                { Before = before
                                  After = after
                                  Origin = origin }
                        | _ -> ()

                    if value.Unknown then
                        addFact
                            functionUnknown
                            { Classification = UnknownLockOrder
                              FunctionId = function'.FunctionId
                              Before = held |> List.tryHead |> Option.map renderPlace
                              After = None
                              Origin = origin }

                    true
                | None -> false

            let callableTarget (value: BoundExpression) =
                match value.Kind with
                | BoundFunctionAddress target -> Some(target, [])
                | BoundClosedThunk(target, captures, _, _) -> Some(target, captures |> List.map snd)
                | _ -> None

            let guards = System.Collections.Generic.Dictionary<LocalId, LockPlace>()

            let rec expression held (value: BoundExpression) =
                charge 1
                let nested values = values |> List.iter (expression held)

                match value.Kind with
                | BoundCall(target, _, _, arguments) ->
                    nested arguments

                    match Map.tryFind target primitives, arguments |> List.tryHead |> Option.bind place with
                    | Some primitive, Some acquired when primitiveAcquires primitive ->
                        addAcquire held acquired value.Origin

                        if scopedAcquire primitive then
                            arguments
                            |> List.tryItem 1
                            |> Option.bind callableTarget
                            |> Option.iter (fun (target, captures) ->
                                applySummary target captures (held @ [ acquired ]) value.Origin |> ignore)
                    | None, _ ->
                        if
                            not (applySummary target arguments held value.Origin)
                            && not held.IsEmpty
                            && not (functions.ContainsKey target)
                        then
                            addFact
                                functionUnknown
                                { Classification = UnknownLockOrder
                                  FunctionId = function'.FunctionId
                                  Before = held |> List.tryHead |> Option.map renderPlace
                                  After = None
                                  Origin = value.Origin }
                    | _ -> ()
                | BoundCallableCall(callable, _, _, arguments) ->
                    expression held callable
                    nested arguments

                    let resolved =
                        callableTarget callable
                        |> Option.exists (fun (target, captures) ->
                            applySummary target (captures @ arguments) held value.Origin)

                    if not resolved && not held.IsEmpty then
                        addFact
                            functionUnknown
                            { Classification = UnknownLockOrder
                              FunctionId = function'.FunctionId
                              Before = held |> List.tryHead |> Option.map renderPlace
                              After = None
                              Origin = value.Origin }
                | BoundClosedThunk(_, captures, _, _) -> captures |> List.map snd |> nested
                | BoundBoxCreate(_, _, values)
                | BoundAtomicOperation(_, _, values)
                | BoundFloatOperation(_, values)
                | BoundIntegerNamed(_, values)
                | BoundSumCase(_, _, values) -> nested values
                | BoundProduct(_, fields) -> fields |> List.map snd |> nested
                | BoundInterfaceCall(_, _, _, _, _, values, _)
                | BoundFixedArray values -> nested values
                | BoundListReserve(left, right, _)
                | BoundBinary(left, _, right)
                | BoundCatch(left, _, right, _) -> nested [ left; right ]
                | BoundListAdd(_, first, second, _, _, _, _) -> nested [ first; second ]
                | BoundSmallListSet(first, second, third, _, _, _, _) -> nested [ first; second; third ]
                | BoundOpaquePack(_, nested')
                | BoundErasedPack(_, _, nested')
                | BoundUnary(_, nested')
                | BoundField(nested', _)
                | BoundIs(nested', _, _, _, _)
                | BoundFail(_, nested', _, _)
                | BoundAttempt(nested', _, _, _, _)
                | BoundTryResult(nested', _, _, _, _, _, _, _)
                | BoundAwait(_, nested')
                | BoundFixedArrayRepeat(nested', _) -> expression held nested'
                | BoundMatch(subject, _, arms, _) ->
                    expression held subject

                    arms
                    |> List.iter (fun arm ->
                        arm.Condition |> Option.iter (expression held)
                        expression held arm.Value)
                // A value block's guards are scoped to the block; its tail runs with them held.
                | BoundBlockValue(body, tail) ->
                    statements held (body @ [ BoundExpressionStatement(tail, tail.Origin) ])
                    |> ignore
                | _ -> ()

            // Held locks are path-sensitive within this walk: if/while merge possible
            // held sets, and guards created by this statement list are removed on exit.
            // Explicit guard release removes its lock. This is a lock-order model, not
            // the cleanup verifier: defer/break/continue do not simulate cleanup here.
            and statements (inherited: LockPlace list) (values: BoundStatement list) =
                let mutable held = inherited
                let scopedGuards = ResizeArray<LocalId>()

                for statement in values do
                    charge 1

                    match statement with
                    | BoundUse(_, local, _, value, _) ->
                        expression held value

                        match callPrimitive value with
                        | Some(primitive, acquired) when primitiveAcquires primitive && not (scopedAcquire primitive) ->
                            guards[local] <- acquired
                            scopedGuards.Add local
                            held <- held @ [ acquired ]
                        | _ -> ()
                    | BoundExpressionStatement(value, _) ->
                        match value.Kind with
                        | BoundCall(target, _, _, arguments) when Map.tryFind target primitives = Some LockGuardRelease ->
                            match arguments |> List.tryHead |> Option.bind place with
                            | Some { Root = LocalLock guard; Path = [] } when guards.ContainsKey guard ->
                                held <- held |> List.filter ((<>) guards[guard])
                            | _ -> ()
                        | _ -> expression held value
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundAssignment(_, value, _)
                    | BoundReturn(_, value, _) -> expression held value
                    | BoundFieldAssignment(target, value, _) ->
                        expression held target
                        expression held value
                    | BoundIf(condition, yes, no, _) ->
                        expression held condition
                        let yesHeld = statements held yes
                        let noHeld = statements held no
                        held <- yesHeld @ noHeld |> List.distinct
                    | BoundWhile(condition, body, _) ->
                        expression held condition
                        held <- held @ statements held body |> List.distinct
                    | BoundLoop(body, _)
                    | BoundAwaitFor(body, _)
                    | BoundBlock(body, _) -> held <- statements held body
                    | BoundDefer _
                    | BoundBreak _
                    | BoundContinue _ -> ()

                for guard in scopedGuards do
                    held <- held |> List.filter ((<>) guards[guard])
                    guards.Remove guard |> ignore

                held

            statements [] function'.Body.Statements |> ignore

        // Only parameter-rooted facts can cross a callable boundary; local lock identities
        // remain in findings. Convert the receiver slot back to its distinct boundary root.
        let boundaryPlace (function': BoundFunction) (place: LockPlace) : BoundaryPlace option =
            match place with
            | { Root = ParameterLock index
                Path = path } ->
                Some(
                    { Root =
                        if function'.HasReceiver && index = 0 then
                            ReceiverRoot
                        else
                            ParameterRoot(index - if function'.HasReceiver then 1 else 0)
                      Path = path }
                    : BoundaryPlace
                )
            | _ -> None

        let summarizeFunction (function': BoundFunction) =
            let functionEdges =
                bucket edges function'.FunctionId
                |> Seq.choose (fun edge ->
                    match boundaryPlace function' edge.Before, boundaryPlace function' edge.After with
                    | Some before, Some after -> Some({ Before = before; After = after }: LockOrderEdge)
                    | _ -> None)
                |> Seq.toList

            let functionAcquisitions =
                bucket acquisitions function'.FunctionId
                |> Seq.choose (boundaryPlace function')
                |> Seq.toList

            LockOrderSummary.create functionAcquisitions functionEdges ((bucket unknown function'.FunctionId).Count > 0)

        let pending = System.Collections.Generic.Queue<FunctionId>()
        let queued = System.Collections.Generic.HashSet<FunctionId>()

        let enqueue functionId =
            if queued.Add functionId then
                pending.Enqueue functionId

        // Start in bound-function order. Changed canonical summaries requeue registered
        // callers; expanding substituted paths are limited by the shared fact/work budgets.
        bound.Functions |> List.iter (_.FunctionId >> enqueue)

        while pending.Count > 0 do
            charge 1
            let functionId = pending.Dequeue()
            queued.Remove functionId |> ignore
            let function' = functions[functionId]
            analyzeFunction function'
            let next = summarizeFunction function'

            if Map.tryFind functionId localSummaries <> Some next then
                localSummaries <- Map.add functionId next localSummaries

                match callers.TryGetValue functionId with
                | true, dependents -> dependents |> Seq.iter enqueue
                | _ -> ()

        let edgeFacts =
            edges
            |> Seq.collect (fun pair -> pair.Value |> Seq.map (fun edge -> pair.Key, edge))
            |> Seq.toList

        let unknownFacts = unknown |> Seq.collect _.Value |> Seq.toList

        let findings = ResizeArray<LockOrderFinding>()

        for functionId, edge in edgeFacts do
            if edge.Before = edge.After then
                findings.Add
                    { Classification = DefiniteRecursion
                      FunctionId = functionId
                      Before = Some(renderPlace edge.Before)
                      After = Some(renderPlace edge.After)
                      Origin = edge.Origin }

        for functionId, functionEdges in edgeFacts |> Seq.groupBy fst do
            let edgeValues =
                functionEdges
                |> Seq.map snd
                |> Seq.distinctBy (fun edge -> edge.Before, edge.After)
                |> Seq.toList

            let adjacency =
                System.Collections.Generic.Dictionary<LockPlace, ResizeArray<LockPlace>>()

            for edge in edgeValues do
                (bucket adjacency edge.Before).Add edge.After

            // Check each distinct edge for a return path using an explicit stack/visited
            // set. Repeated searches charge the same analysis budget; this is not a
            // single SCC pass. Parameter-rooted cycles retain the dynamic-identity label.
            let reaches start target =
                let pending = System.Collections.Generic.Stack<LockPlace>()
                let visited = System.Collections.Generic.HashSet<LockPlace>()
                pending.Push start
                let mutable found = false

                while pending.Count > 0 && not found do
                    charge 1
                    let current = pending.Pop()

                    if current = target then
                        found <- true
                    elif visited.Add current then
                        match adjacency.TryGetValue current with
                        | true, next -> next |> Seq.iter pending.Push
                        | _ -> ()

                found

            for edge in edgeValues do
                if edge.Before <> edge.After && reaches edge.After edge.Before then
                    let dynamic =
                        match edge.Before.Root, edge.After.Root with
                        | LocalLock _, LocalLock _ -> false
                        | _ -> true

                    findings.Add
                        { Classification =
                            if dynamic then
                                PotentialDynamicIdentityCycle
                            else
                                ProvenCycle
                          FunctionId = functionId
                          Before = Some(renderPlace edge.Before)
                          After = Some(renderPlace edge.After)
                          Origin = edge.Origin }

        { Findings = (findings |> Seq.toList) @ unknownFacts |> List.distinct
          EdgeCount = edgeFacts.Length
          Summaries = localSummaries }
