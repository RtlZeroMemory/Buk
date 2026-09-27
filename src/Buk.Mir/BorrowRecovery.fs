// What this file is:
// BorrowRecovery owns loan-origin recovery: indexing, program points, store graphs, reaching stores and stable owners.
// What it does:
// Indexes a function's blocks, numbers its points, builds per-local store graphs, finds the stores that reach a use, expands loan sources along forwarded relations, recovers stable owner paths and recovers the borrow values a stored value carries.
// Why and how:
// Loan issue, forwarding, exports and accesses all start from the values a local's reaching stores recover (D3 module 5). The work is bounded by the recovery problem, and caches live in the per-function fact records.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowRecovery =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine

    let internal indexFunction (mutableLocals: Set<LocalId>) (function': MirFunction) =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let storeCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirSnapshotLocal(local, _)
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableStorage local =
            not (mutableLocals.Contains local) || Map.tryFind local storeCounts = Some 1

        let immutableInitializers =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirSnapshotLocal(local, value)
                | MirStoreLocal(local, value) when stableStorage local && Map.tryFind local storeCounts = Some 1 ->
                    Some(local, value)
                | _ -> None)
            |> Map.ofList

        blocks, localTypes, storeCounts, immutableInitializers

    // Recover original sources with a cache scoped to this forwarding pass. Cache hits
    // are valid only when their dependencies avoid the caller's active loan path.
    // Incomplete cycle answers are never cached; limits and error precedence match
    // the original traversal. Reissued loans consume IDs only after each source resolves.
    // A loan of a place that owns storage (a collection, owner or claim that carries
    // the loans of what it holds, CARRIED-LOAN-CONTAINERS-001) borrows that storage
    // as well as inheriting what it carries; a loan of a view carrier only reborrows
    // what the view carries (`ownsStorage`).
    let internal expandLoanSources
        (ownsStorage: Place -> bool)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (imported: (LoanIssue * ResizeArray<Place>) list)
        (guards: (LoanIssue * ResizeArray<Place>) list)
        initialNextLoan
        initialProblem
        =
        let state =
            { Cache = Dictionary<LoanId * Place, Place list * Set<LoanId>>()
              Work = 0L
              NextLoan = initialNextLoan
              Problem = initialProblem }

        let rec originalSources visiting (current: LoanIssue) currentCarriers source =
            let key = current.Loan, source

            match state.Cache.TryGetValue key with
            | true, (sources, dependencies) when
                Set.intersect dependencies (Set.remove current.Loan visiting) |> Set.isEmpty
                ->
                sources, dependencies, true
            | _ ->
                state.Work <- state.Work + int64 imported.Length * 2L + 1L

                if
                    state.Work > int64 QueryLimits.defaults.MaxMirWork
                    || Set.count visiting > QueryLimits.defaults.MaxDepth
                then
                    state.Problem <- Some "MIR061 forwarded relation recovery exceeds the bounded work limit"
                    [ source ], Set.singleton current.Loan, false
                else
                    let sources, dependencies, complete =
                        originalSourcesCore visiting current currentCarriers source

                    if complete then
                        state.Cache[key] <- sources, dependencies

                    sources, dependencies, complete

        and originalSourcesCore visiting (current: LoanIssue) currentCarriers source =
            let candidates =
                imported
                |> List.filter (fun (_, carriers) ->
                    carriers
                    |> Seq.exists (fun carrier -> carries source carrier || carries carrier source))

            let complete =
                candidates
                |> List.forall (fun (issue, _) -> not (Set.contains issue.Loan visiting))

            let upstream =
                candidates
                |> List.filter (fun (issue, _) -> not (Set.contains issue.Loan visiting))

            if upstream.IsEmpty then
                [ source ], Set.singleton current.Loan, complete
            elif ownsStorage source then
                // A loan of storage keeps that storage borrowed and inherits only the
                // loans its own authority preserves; it weakens nothing.
                let inherited, dependencies, complete =
                    upstream
                    |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)
                    |> List.fold
                        (fun (sources, dependencies, complete) (issue, carriers) ->
                            let nested, nestedDependencies, nestedComplete =
                                originalSources
                                    (Set.add issue.Loan visiting)
                                    issue
                                    (carriers |> Seq.toList)
                                    issue.Place

                            List.distinct (sources @ nested),
                            Set.union dependencies nestedDependencies,
                            complete && nestedComplete)
                        ([], Set.singleton current.Loan, complete)

                List.distinct (source :: inherited), dependencies, complete
            else
                let siblingKinds =
                    imported
                    |> List.choose (fun (issue, carriers) ->
                        if
                            issue.Point = current.Point
                            && issue.Place = current.Place
                            && (carriers |> Seq.toList) = currentCarriers
                        then
                            Some issue.Kind
                        else
                            None)

                if
                    upstream
                    |> List.exists (fun (issue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)
                then
                    state.Problem <- Some "MIR061 forwarded relation cannot weaken its source loan"

                let matching =
                    upstream |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)

                if matching.IsEmpty then
                    state.Problem <- Some "MIR061 forwarded relation cannot weaken its source loan"
                    [ source ], Set.singleton current.Loan, complete
                else
                    let inherited, dependencies, complete =
                        matching
                        |> List.fold
                            (fun (sources, dependencies, complete) (issue, carriers) ->
                                let forwarded =
                                    carriers
                                    |> Seq.tryPick (fun carrier ->
                                        if carries source carrier then
                                            Some
                                                { issue.Place with
                                                    Projections =
                                                        issue.Place.Projections
                                                        @ List.skip carrier.Projections.Length source.Projections }
                                        else
                                            None)
                                    |> Option.defaultValue issue.Place

                                let nested, nestedDependencies, nestedComplete =
                                    originalSources
                                        (Set.add issue.Loan visiting)
                                        issue
                                        (carriers |> Seq.toList)
                                        forwarded

                                List.distinct (sources @ nested),
                                Set.union dependencies nestedDependencies,
                                complete && nestedComplete)
                            ([], Set.singleton current.Loan, complete)

                    let exact =
                        matching
                        |> List.exists (fun (_, carriers) -> carriers |> Seq.exists ((=) source))

                    let sources =
                        if
                            (current.Kind = SharedLoan
                             && (matching |> List.exists (fun (issue, _) -> issue.Kind = ExclusiveLoan)))
                            || (current.Kind = BackingLoan
                                && not (
                                    siblingKinds
                                    |> List.exists (fun kind -> kind = SharedLoan || kind = ExclusiveLoan)
                                )
                                && (matching
                                    |> List.exists (fun (issue, _) ->
                                        issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan)))
                        then
                            [ source ]
                        elif
                            current.Kind = ExclusiveLoan
                            && (matching
                                |> List.forall (fun (_, carriers) ->
                                    carriers |> Seq.exists (fun carrier -> carries source carrier)))
                        then
                            // A selected child borrows through its parent's carrier.
                            // Parent liveness follows child uses; duplicating the child
                            // on inherited backing would compete with that same parent.
                            // Require full carrier containment, never mere overlap.
                            [ source ]
                        elif exact then
                            inherited
                        else
                            source :: inherited

                    List.distinct sources, dependencies, complete

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources, _, _ =
                originalSources (Set.singleton issue.Loan) issue carriers issue.Place

            for index, source in sources |> List.indexed do
                let issue =
                    if index = 0 then
                        { issue with Place = source }
                    else
                        let loan = LoanId.create state.NextLoan
                        state.NextLoan <- state.NextLoan + 1

                        { issue with
                            Loan = loan
                            Origin = OriginId.create (LoanId.value loan)
                            Place = source }

                issues.Add(issue, ResizeArray carriers)

        for issue, carriers in guards do
            issues.Add(issue, ResizeArray carriers)

        state.NextLoan, state.Problem

    // Point IDs and recovery graphs are cached per root verification. Allocate points
    // in body/block/instruction order, including a terminal exit slot; never share these
    // local point allocation state between separate root verification calls.
    let internal pointsFor
        (functionPoints: Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>)
        (body: MirFunction)
        =
        match functionPoints.TryGetValue body.FunctionId with
        | true, points -> points
        | _ ->
            let points = Dictionary<BlockId * int, PointId>()

            for block in body.Blocks do
                for index = 0 to block.Instructions.Length + 1 do
                    points[(block.Id, index)] <- PointId.create points.Count

            functionPoints.Add(body.FunctionId, points)
            points

    let internal graphFor
        (context: BorrowBoundaryFacts)
        (functionPoints: Dictionary<FunctionId, Dictionary<BlockId * int, PointId>>)
        (recoveryGraphs: Dictionary<FunctionId, BorrowStoreGraph>)
        (body: MirFunction)
        =
        let pointsFor = pointsFor functionPoints
        let terminatorCall = terminatorCall context

        match recoveryGraphs.TryGetValue body.FunctionId with
        | true, graph -> graph
        | _ ->
            let points = pointsFor body
            let point block index = points[(block, index)]

            let entries =
                [ for block in body.Blocks do
                      for index, instruction in List.indexed block.Instructions do
                          yield point block.Id index, (Some instruction, instructionValues instruction)

                      yield point block.Id block.Instructions.Length, (None, terminatorValues block.Terminator)

                      if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                          yield point block.Id (block.Instructions.Length + 1), (None, []) ]
                |> Map.ofList

            let terminators =
                body.Blocks
                |> List.map (fun block -> point block.Id block.Instructions.Length, block.Terminator)
                |> Map.ofList

            let predecessors =
                [ for block in body.Blocks do
                      for index = 0 to block.Instructions.Length - 1 do
                          yield point block.Id index, point block.Id (index + 1)

                      if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                          yield point block.Id block.Instructions.Length, point block.Id (block.Instructions.Length + 1)

                      for target in successors block.Terminator do
                          match points.TryGetValue((target, 0)) with
                          | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                          | _ -> () ]
                |> List.groupBy snd
                |> List.map (fun (target, values) -> target, List.map fst values)
                |> Map.ofList

            let initializers =
                body.Blocks
                |> List.collect _.Instructions
                |> List.choose (function
                    | MirSnapshotLocal(local, value)
                    | MirStoreLocal(local, value) -> Some(local, value)
                    | _ -> None)
                |> List.groupBy fst
                |> List.map (fun (local, values) -> local, List.map snd values)
                |> Map.ofList

            let capturedEnvironments root =
                let pending = Stack<MirValue>()
                let visited = HashSet<LocalId>()
                let found = ResizeArray<FunctionId * MirValue list>()
                pending.Push root

                while pending.Count > 0 do
                    let value = pending.Pop()

                    match value.Kind with
                    | MirClosedThunk(target, captures, _, _, _) ->
                        found.Add(target, List.map snd captures)
                        captures |> List.iter (snd >> pending.Push)
                    | MirLoadLocal local when visited.Add local ->
                        Map.tryFind local initializers |> Option.iter (List.iter pending.Push)
                    | _ -> MirValue.children value |> List.iter pending.Push

                found |> Seq.toList

            let environments =
                entries
                |> Map.map (fun at (_, roots) ->
                    let found = ResizeArray<FunctionId * MirValue list>()
                    let pending = Stack<MirValue>(roots)

                    while pending.Count > 0 do
                        let value = pending.Pop()

                        match value.Kind with
                        | MirCall(_, arguments)
                        | MirInterfaceCall(_, _, _, arguments, _) ->
                            arguments |> List.collect capturedEnvironments |> found.AddRange
                        | MirCallableCall(callable, arguments) ->
                            callable :: arguments |> List.collect capturedEnvironments |> found.AddRange
                        | _ -> ()

                        MirValue.children value |> List.iter pending.Push

                    match Map.tryFind at terminators with
                    | Some(Some(MirCallableInvoke(callable, arguments, _, _, _))) ->
                        callable :: arguments |> List.collect capturedEnvironments |> found.AddRange
                    | Some terminator ->
                        terminatorCall terminator
                        |> Option.iter (fun (_, _, _, _, arguments) ->
                            arguments |> List.collect capturedEnvironments |> found.AddRange)
                    | None -> ()

                    found |> Seq.toList)

            let graph =
                { FunctionBody = body
                  BlocksById = body.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
                  Initializers =
                    initializers
                    |> Map.toList
                    |> List.choose (function
                        | local, [ value ] -> Some(local, value)
                        | _ -> None)
                    |> Map.ofList
                  Affine = affineScope context.Calls body points
                  Entry = point body.Blocks.Head.Id 0
                  Exits =
                    body.Blocks
                    |> List.choose (fun block ->
                        if block.Terminator.IsSome && (successors block.Terminator).IsEmpty then
                            Some(point block.Id (block.Instructions.Length + 1))
                        else
                            None)
                  Predecessors = predecessors
                  Entries = entries
                  Terminators = terminators
                  Environments = environments }

            recoveryGraphs.Add(body.FunctionId, graph)
            graph

    let internal changedCapturePlaces (context: BorrowRecoveryFacts) (_, captures: MirValue list) : Place list =
        let canCarryBorrow _ typeId =
            typeId = context.Builtins.StringView || context.BorrowTypes.Contains typeId

        let place = place context.Boundary.Calls.Definitions

        captures
        |> List.choose (fun capture ->
            match capture.Kind with
            | MirPass(_, Change, _, _, passed) when canCarryBorrow Set.empty passed.Type -> place [] passed
            | _ -> None)


    let private containsCallableCall root =
        let pending = Stack<MirValue>()
        pending.Push root
        let mutable found = false

        while pending.Count > 0 && not found do
            let value = pending.Pop()

            match value.Kind with
            | MirCallableCall _ -> found <- true
            | _ -> MirValue.children value |> List.iter pending.Push

        found


    let internal storesReaching (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at local selection =
        let reachingStores = context.ReachingStores
        let changedCallRootsInValue = changedCallRootsInValue context.Boundary.Calls
        let changedRootsAfterTerminator = changedRootsAfterTerminator context.Boundary.Calls
        let changedCapturePlaces = changedCapturePlaces context
        let key = graph.FunctionBody.FunctionId, at, local, selection

        match reachingStores.TryGetValue key with
        | true, result -> result
        | _ ->
            let pending = Stack<PointId>()
            let visited = HashSet<PointId>()
            let stores = ResizeArray<PointId * MirValue * PlaceProjection list>()
            let mutations = ResizeArray<PointId>()
            let mutable unknown = false
            let mutable reachedEntry = false

            let previous at =
                if at = graph.Entry then
                    reachedEntry <- true

                    if
                        not (
                            graph.FunctionBody.Parameters
                            |> List.exists (fun parameter -> parameter.LocalId = local)
                        )
                    then
                        unknown <- true

                match Map.tryFind at graph.Predecessors with
                | Some values -> values |> List.iter pending.Push
                | None when at <> graph.Entry -> unknown <- true
                | None -> ()

            previous at

            while pending.Count > 0 do
                let at = pending.Pop()

                if visited.Add at then
                    let instruction, roots = graph.Entries[at]

                    let unknownCaptures =
                        List.exists containsCallableCall roots
                        || (match Map.tryFind at graph.Terminators with
                            | Some(Some(MirCallableInvoke _)) -> true
                            | _ -> false)

                    let changed =
                        roots
                        |> List.collect changedCallRootsInValue
                        |> List.append (
                            Map.tryFind at graph.Terminators
                            |> Option.map changedRootsAfterTerminator
                            |> Option.defaultValue []
                        )
                        |> List.append (graph.Environments[at] |> List.collect changedCapturePlaces |> List.map _.Root)

                    match instruction with
                    | _ when unknownCaptures || List.contains local changed ->
                        unknown <- true
                        mutations.Add at
                        previous at
                    | Some(MirSnapshotLocal(target, value))
                    | Some(MirStoreLocal(target, value)) when target = local -> stores.Add(at, value, [])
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
                    | Some(MirDeclareLocal(target, _, _)) when target = local -> unknown <- true
                    | _ -> previous at

            let result =
                stores |> Seq.toList,
                (unknown || (stores.Count = 0 && not reachedEntry)),
                reachedEntry,
                mutations |> Seq.toList

            reachingStores.Add(key, result)
            result


    let private chargeOwnerPaths (recoveryProblem: BorrowRecoveryProblem) (state: BorrowOwnerPathState) amount =
        state.Work <- state.Work + amount

        if state.Work > QueryLimits.defaults.MaxMirWork then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 stable owner paths exceed the bounded work limit"

            state.Cutoff <- true

        not state.Cutoff


    let internal stableOwnerPaths
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (stableOwnerTypes: Set<TypeId>)
        (recoveryProblem: BorrowRecoveryProblem)
        (state: BorrowOwnerPathState)
        typeId
        =
        let chargeOwnerPaths = chargeOwnerPaths recoveryProblem state

        let rec paths visiting typeId =
            if not (chargeOwnerPaths 1) || Set.count visiting > QueryLimits.defaults.MaxDepth then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 stable owner paths exceed the bounded work limit"

                state.Cutoff <- true
                []
            elif not (stableOwnerTypes.Contains typeId) || Set.contains typeId visiting then
                []
            else
                let visiting = Set.add typeId visiting

                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = MirOwnedArray _ } -> [ [] ]
                | Some { Kind = MirOpaque payload }
                | Some { Kind = MirShared payload }
                | Some { Kind = MirBox payload } -> paths visiting payload
                | Some definition ->
                    let found = ResizeArray<PlaceProjection list>()
                    let mutable fields = definition.Fields

                    while not state.Cutoff && not fields.IsEmpty do
                        let field = fields.Head
                        fields <- fields.Tail
                        let mutable nested = paths visiting field.Type

                        while not state.Cutoff && not nested.IsEmpty do
                            let path = nested.Head
                            nested <- nested.Tail

                            if chargeOwnerPaths (1 + path.Length) then
                                found.Add(FieldProjection field.FieldId :: path)

                    found |> Seq.toList
                | None -> []

        paths Set.empty typeId


    let private allocationRepeats
        (recoveryProblem: BorrowRecoveryProblem)
        (repeatedAllocations: Dictionary<PointId, bool>)
        (graph: BorrowStoreGraph)
        producer
        =
        match repeatedAllocations.TryGetValue producer with
        | true, repeated -> repeated
        | _ ->
            let pending =
                Queue<PointId>(Map.tryFind producer graph.Predecessors |> Option.defaultValue [])

            let visited = HashSet<PointId>()
            let mutable repeated = false
            let mutable work = 0

            while pending.Count > 0 && not repeated do
                work <- work + 1

                if work > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 stable backing cycle recovery exceeds the bounded work limit"

                    repeated <- true
                else
                    let current = pending.Dequeue()

                    if current = producer then
                        repeated <- true
                    elif visited.Add current then
                        Map.tryFind current graph.Predecessors
                        |> Option.defaultValue []
                        |> List.iter pending.Enqueue

            repeatedAllocations[producer] <- repeated
            repeated


    let internal stableOwnerSources (context: BorrowRecoveryFacts) repeatedAllocations at root selection =
        let function' = context.Function
        let graphFor = graphFor context.Boundary context.FunctionPoints context.Graphs
        let recoveryProblem = context.Problem
        let storesReaching = storesReaching context
        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let point block index = context.PointIds[(block, index)]
        let allocationRepeats = allocationRepeats recoveryProblem repeatedAllocations
        let mutableLocals = context.MutableLocals
        let storeCounts = context.StoreCounts
        let graph = graphFor function'
        let mutable work = 0

        let rec resolve visiting at fallback selection (value: MirValue) =
            work <- work + 1

            if
                work > QueryLimits.defaults.MaxMirWork
                || Set.count visiting > QueryLimits.defaults.MaxDepth
            then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 stable backing recovery exceeds the bounded work limit"

                None
            else
                match value.Kind with
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested) -> resolve visiting at fallback selection nested
                | MirField(nested, field) -> resolve visiting at fallback (FieldProjection field :: selection) nested
                | MirProduct(_, fields) ->
                    match selection with
                    | FieldProjection field :: rest ->
                        fields
                        |> List.tryPick (fun (candidate, nested) ->
                            if candidate = field then
                                Some(resolve visiting at fallback rest nested)
                            else
                                None)
                        |> Option.flatten
                    | _ -> None
                | MirLoadLocal local when not (Set.contains (at, local, selection) visiting) ->
                    let source =
                        { Root = local
                          Projections = selection }

                    let definitions, unknown, incoming, _ = storesReaching graph at local selection

                    if unknown then
                        None
                    else
                        definitions
                        |> List.map (fun (definedAt, initializer, path) ->
                            if startsWith path selection then
                                resolve
                                    (Set.add (at, local, selection) visiting)
                                    definedAt
                                    (Some source)
                                    (List.skip path.Length selection)
                                    initializer
                            else
                                None)
                        |> List.fold (Option.map2 (@)) (Some(if incoming then [ source ] else []))
                        |> Option.map List.distinct
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor blocks with
                    | Some block ->
                        match Map.tryFind value.Type typeDefinitions, block.Terminator with
                        | Some { Kind = MirOwnedArray _ }, Some(MirBoxCreate _)
                        | Some { Kind = MirOwnedArray _ }, Some(MirSystemBoxAllocate _) when selection.IsEmpty ->
                            if allocationRepeats graph (point predecessor block.Instructions.Length) then
                                if recoveryProblem.Problem.IsNone then
                                    RecoveryProblem.set recoveryProblem
                                    <| Some "MIR061 repeated allocation cannot establish stable backing identity"

                                None
                            else
                                fallback
                                |> Option.filter (fun source ->
                                    source.Projections.IsEmpty
                                    && not (mutableLocals.Contains source.Root)
                                    && Map.tryFind source.Root storeCounts = Some 1)
                                |> Option.map List.singleton
                        | _, Some(MirBoxCreate(_, _, argument :: _, _, _, None))
                        | _, Some(MirSystemBoxAllocate(_, _, argument :: _, _, _, None)) ->
                            resolve visiting (point predecessor block.Instructions.Length) fallback selection argument
                        | _, Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) ->
                            resolve visiting (point predecessor block.Instructions.Length) fallback selection operand
                        | _ -> None
                    | None -> None
                | MirUnary(MirSharedRetain, operand) -> resolve visiting at fallback selection operand
                | _ -> None

        resolve Set.empty at None selection root


    let rec internal recoverBorrowValues
        (context: BorrowRecoveryFacts)
        (reportsCall: MirValue -> bool)
        activeFunctions
        (graph: BorrowStoreGraph)
        at
        readPoint
        root
        =
        let typeDefinitions = context.Boundary.Calls.Definitions
        let fixedArrays = context.Boundary.FixedArrays
        let recoveryProblem = context.Problem
        let storesReaching = storesReaching context
        let terminatorCall = terminatorCall context.Boundary
        let directCall = directCall context.Boundary
        let compilerKnownLoan = compilerKnownLoan typeDefinitions

        let canCarryBorrow _ typeId =
            typeId = context.Builtins.StringView || context.BorrowTypes.Contains typeId

        let appendProjections = appendProjections typeDefinitions
        let typeAtPlace = typeAtPlace typeDefinitions fixedArrays

        let storedViewPaths =
            storedViewPaths context.Builtins context.BorrowTypes typeDefinitions

        let functions = context.Boundary.Calls.Functions
        let graphFor = graphFor context.Boundary context.FunctionPoints context.Graphs
        let place = place typeDefinitions
        let function' = context.Function

        let elementType typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some { Kind = MirRawPointer(_, payload) }
            | Some { Kind = MirSpan payload }
            | Some { Kind = MirMutableSpan payload }
            | Some { Kind = MirOwnedArray payload }
            | Some { Kind = MirList payload } -> Some payload
            | _ -> Map.tryFind typeId fixedArrays |> Option.map _.ElementTypeId

        let elementStorageCache =
            Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>()

        let mutable elementDepth = 0

        let rec elementStorage visiting at (value: MirValue) =
            let key = at, value

            match elementStorageCache.TryGetValue key with
            | true, result -> result
            | _ when
                elementDepth >= QueryLimits.defaults.MaxDepth
                || elementStorageCache.Count >= QueryLimits.defaults.MaxMirWork
                ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 pointer payload recovery exceeds the bounded work limit"

                None
            | _ ->
                elementStorageCache.Add(key, None)
                elementDepth <- elementDepth + 1

                try
                    let result = elementStorageCore visiting at value |> Option.map List.distinct
                    elementStorageCache[key] <- result
                    result
                finally
                    elementDepth <- elementDepth - 1

        and elementStorageCore visiting at (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                match at with
                | Some point when not (Set.contains (point, local) visiting) ->
                    let definitions, unknown, incoming, mutations = storesReaching graph point local []

                    if unknown || incoming || not mutations.IsEmpty then
                        None
                    else
                        definitions
                        |> List.fold
                            (fun state (definitionPoint, initializer, path) ->
                                if not path.IsEmpty then
                                    None
                                else
                                    Option.map2
                                        (@)
                                        state
                                        (elementStorage
                                            (Set.add (point, local) visiting)
                                            (Some definitionPoint)
                                            initializer))
                            (Some [])
                | _ -> None
            | MirUnary(MirPointerReinterpret, nested) when elementType value.Type <> elementType nested.Type -> None
            | MirPass(_, _, _, _, nested)
            | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirSpanAsPointer | MirMutableSpanAsPointer),
                       nested) -> elementStorage visiting at nested
            | MirBinary(nested, MirPointerOffset, _) -> elementStorage visiting at nested
            | MirUnary((MirListAsSpan | MirListAsMutableSpan | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan),
                       storage)
            | MirUnary(MirOwnedArrayAsPointer, storage) -> Some [ storage, at ]
            | _ ->
                let call =
                    match value.Kind with
                    | MirInvokeSuccess predecessor ->
                        Map.tryFind predecessor graph.BlocksById
                        |> Option.bind (fun block -> terminatorCall block.Terminator)
                    | _ -> directCall value

                call
                |> Option.bind (fun ((signature: BoundarySignature), _, relations, _, arguments) ->
                    let sources =
                        RelationDescriptor.relations relations
                        |> List.collect (function
                            | SharedBorrow({ Root = ResultRoot; Path = [] }, sources)
                            | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, sources)
                            | BackedBy({ Root = ResultRoot; Path = [] }, sources) -> sources
                            | _ -> [])
                        |> List.distinct

                    if sources.IsEmpty then
                        None
                    else
                        sources
                        |> List.fold
                            (fun state source ->
                                let storage =
                                    (if source.Path.IsEmpty then
                                         BoundarySignature.item signature.HasReceiver source arguments
                                     else
                                         None)
                                    |> Option.bind (fun argument ->
                                        if elementType argument.Type <> elementType value.Type then
                                            None
                                        else
                                            match Map.tryFind argument.Type typeDefinitions with
                                            | Some { Kind = MirOwnedArray _ }
                                            | Some { Kind = MirList _ } -> Some [ argument, at ]
                                            | _ when Map.containsKey argument.Type fixedArrays ->
                                                Some [ argument, at ]
                                            | _ -> elementStorage visiting at argument)

                                Option.map2 (@) state storage)
                            (Some []))

        // BA1: the argument values whose dependencies a call's result carries, each
        // with the result path it backs and the path of the argument it transfers
        // (RelationDescriptor.transfers). No loan of the argument's storage is involved:
        // recovery continues into the supplied value, as through an alias.
        let transferredArguments (value: MirValue) =
            let call =
                match value.Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor graph.BlocksById
                    |> Option.bind (fun block -> terminatorCall block.Terminator)
                | _ -> directCall value

            match call with
            | Some((_, resultType, _, _, _) as call) ->
                resultTransfers call
                |> List.choose (fun (target, source, argument) ->
                    Option.map2
                        (fun resultPath argumentPath -> resultPath, argument, argumentPath)
                        (appendProjections resultType target.Path [])
                        (appendProjections argument.Type source.Path []))
            | None -> []

        let pending =
            Stack<
                MirValue *
                PlaceProjection list *
                PlaceProjection list *
                PointId option *
                (MirValue * PlaceProjection list * PlaceProjection list) option *
                Set<PointId * LocalId * PlaceProjection list>
             >()

        let found =
            ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>()

        let recoveredAt fallback at =
            match fallback, at with
            | Some _, Some at -> DefinedAt at
            | _ -> RootOrigin

        pending.Push(root, [], [], at, None, Set.empty)

        // `visiting` stops a cycle of reaching definitions on one path; the work
        // count bounds the paths, which may share definitions across joins.
        let mutable work = 0

        while pending.Count > 0 && work <= QueryLimits.defaults.MaxMirWork do
            let value, prefix, selection, at, fallback, visiting = pending.Pop()
            work <- work + 1

            if work > QueryLimits.defaults.MaxMirWork then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 borrow origin recovery exceeds the bounded work limit"

            let value =
                checkedPredecessorValue graph.BlocksById value |> Option.defaultValue value

            let push (child, prefix, selection) =
                pending.Push(child, prefix, selection, at, fallback, visiting)

            let transfers = transferredArguments value

            match compilerKnownLoan value, value.Kind with
            | _, MirUnary(MirPointerRead, operand) when canCarryBorrow Set.empty value.Type ->
                match elementStorage Set.empty (Option.orElse readPoint at) operand with
                | Some storages ->
                    for storage, storagePoint in storages do
                        pending.Push(
                            storage,
                            prefix,
                            RangeProjection(0UL, System.UInt64.MaxValue) :: selection,
                            storagePoint,
                            fallback,
                            visiting
                        )
                | None ->
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 pointer payload backing is not resolved at this read"
            | _, MirBinary(operand, MirMutableSpanSlice, _) ->
                // An exclusive subslice is an exclusive reborrow of its operand
                // (BR-12): like every compiler-known view of a view it borrows the
                // operand span itself, and it keeps the operand's own origin. An
                // operand that is itself a compiler-known view evaluated here (the
                // span of `(change array)[a..b]`, also when passed on by Change, as in
                // `(change (change array)[a..b])[c..d]`) already is that one borrow of
                // its source; recording the subslice beside it would lend the source
                // twice from one evaluation.
                let rec evaluated (operand: MirValue) =
                    match checkedPredecessorValue graph.BlocksById operand, operand.Kind with
                    | Some checkedValue, _ -> evaluated checkedValue
                    | None, MirPass(_, _, _, _, nested)
                    | None, MirTransfer(_, _, nested) -> evaluated nested
                    | None, _ -> operand

                if (compilerKnownLoan (evaluated operand)).IsNone then
                    found.Add(value, prefix, selection, recoveredAt fallback at)

                push (operand, prefix, selection)
            | _, MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice), _) ->
                // Shared partitions preserve external backing, not the storage of
                // the input descriptor. Recover its reaching origin at this point:
                // same-input narrowing is legal, foreign/local origins still flow
                // to the independent Change-store and escape checks.
                push (operand, prefix, selection)
            | _, MirBinary(_, MirMutableSpanGetDisjointMut, _) ->
                found.Add(value, prefix, selection, recoveredAt fallback at)
            | Some(_, _, path), _ ->
                match appendProjections value.Type path [] with
                | Some path when selectedCarrier prefix selection path |> Option.isNone -> ()
                | _ -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _, MirBinary(_, MirMutableSpanSplitAt, _) -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _ when not transfers.IsEmpty ->
                if reportsCall value then
                    found.Add(value, prefix, selection, recoveredAt fallback at)

                for resultPath, argument, argumentPath in transfers do
                    if startsWith resultPath selection then
                        push (argument, prefix, argumentPath @ List.skip resultPath.Length selection)
                    else
                        selectedCarrier prefix selection resultPath
                        |> Option.iter (fun prefix -> push (argument, prefix, argumentPath))
            | _ when reportsCall value -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _, MirLoadLocal local when canCarryBorrow Set.empty value.Type ->
                let paths =
                    typeAtPlace value.Type selection
                    |> Option.map (storedViewPaths Set.empty)
                    |> Option.defaultValue [ [] ]

                match at, paths with
                | Some _, paths when paths <> [ [] ] && not paths.IsEmpty ->
                    for path in paths do
                        push (value, prefix @ path, selection @ path)
                | Some at, _ when not (Set.contains (at, local, selection) visiting) ->
                    let definitions, unknown, incoming, mutations =
                        storesReaching graph at local selection

                    if unknown then
                        found.Add(value, prefix, selection, recoveredAt fallback (Some at))

                    if incoming then
                        found.Add(value, prefix, selection, EntryOrigin)

                    for definitionPoint, initializer, path in definitions do
                        let selected =
                            if startsWith path selection then
                                Some(prefix, List.skip path.Length selection)
                            else
                                selectedCarrier prefix selection path |> Option.map (fun prefix -> prefix, [])

                        match selected with
                        | Some(prefix, selection) ->
                            pending.Push(
                                initializer,
                                prefix,
                                selection,
                                Some definitionPoint,
                                Some(value, prefix, selection),
                                Set.add (at, local, selection) visiting
                            )
                        | None -> ()

                    for mutationPoint in mutations do
                        for target, captures in graph.Environments[mutationPoint] do
                            match Map.tryFind target functions with
                            | Some callee when captures.Length <= callee.Parameters.Length ->
                                let captureMap =
                                    List.zip (List.take captures.Length callee.Parameters) captures
                                    |> List.map (fun (parameter, capture) -> parameter.LocalId, capture)
                                    |> Map.ofList

                                let calleeGraph = graphFor callee

                                for parameter in List.take captures.Length callee.Parameters do
                                    let destination =
                                        match captureMap[parameter.LocalId].Kind with
                                        | MirPass(_, Change, _, _, _) -> place [] captureMap[parameter.LocalId]
                                        | _ -> None

                                    match destination with
                                    | Some destination when destination.Root = local ->
                                        if Set.contains target activeFunctions then
                                            RecoveryProblem.set recoveryProblem
                                            <| Some "MIR061 recursive callback store origin is not admitted"
                                        else
                                            let path = destination.Projections

                                            let selected =
                                                if startsWith path selection then
                                                    Some(prefix, List.skip path.Length selection)
                                                else
                                                    selectedCarrier prefix selection path
                                                    |> Option.map (fun prefix -> prefix, [])

                                            match selected with
                                            | Some(storePrefix, storeSelection) ->
                                                for exitPoint in calleeGraph.Exits do
                                                    let value =
                                                        { Kind = MirLoadLocal parameter.LocalId
                                                          Type = parameter.Type }

                                                    let origins =
                                                        recoverBorrowValues
                                                            context
                                                            reportsCall
                                                            (Set.add target activeFunctions)
                                                            calleeGraph
                                                            (Some exitPoint)
                                                            (Some exitPoint)
                                                            value

                                                    for origin, originPrefix, originSelection, _ in origins do
                                                        let selected =
                                                            if startsWith originPrefix storeSelection then
                                                                Some(
                                                                    storePrefix,
                                                                    List.skip originPrefix.Length storeSelection
                                                                )
                                                            else
                                                                selectedCarrier storePrefix storeSelection originPrefix
                                                                |> Option.map (fun prefix -> prefix, [])

                                                        match selected with
                                                        | Some(prefix, suffix) ->
                                                            match place [] origin with
                                                            | Some source when captureMap.ContainsKey source.Root ->
                                                                pending.Push(
                                                                    captureMap[source.Root],
                                                                    prefix,
                                                                    source.Projections @ originSelection @ suffix,
                                                                    Some mutationPoint,
                                                                    fallback,
                                                                    Set.add (at, local, selection) visiting
                                                                )
                                                            | _ ->
                                                                RecoveryProblem.set recoveryProblem
                                                                <| Some "MIR061 callback store origin is not admitted"
                                                        | None -> ()
                                            | None -> ()
                                    | _ -> ()
                            | _ -> ()
                // A loop-carried local reached again on this path (`tail = tail[1..]` in a
                // loop): the enclosing query over the same reaching stores already recovers
                // every origin it can hold, so the cycle adds none (RELATION-ICE-001).
                | Some _, _ -> ()
                | _ -> found.Add(value, prefix, selection, recoveredAt fallback at)
            | _ when canCarryBorrow Set.empty value.Type ->
                let nested projection child =
                    match selection with
                    | [] -> push (child, prefix @ [ projection ], [])
                    | selected :: rest when selectCarrierPath [ selected ] [ projection ] |> Option.isSome ->
                        push (child, prefix, rest)
                    | _ -> ()

                match value.Kind with
                | MirPass(_, _, _, _, child)
                | MirTransfer(_, _, child)
                | MirOpaquePack(_, child)
                | MirErasedPack(_, _, child)
                | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirViewRead), child)
                | MirBinary(child, MirPointerOffset, _) -> push (child, prefix, selection)
                | MirField(child, field) -> push (child, prefix, FieldProjection field :: selection)
                | MirCasePayload(child, case, field, _) ->
                    push (child, prefix, CaseFieldProjection(case, field) :: selection)
                | MirProduct(_, fields) ->
                    for field, child in fields do
                        nested (FieldProjection field) child
                | MirSumCase(typeId, caseId, children) ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                    |> Option.iter (fun case ->
                        for field, child in List.zip case.Fields children do
                            nested (CaseFieldProjection(caseId, field.FieldId)) child)
                | MirBinary(child, MirFixedArrayIndex, index) ->
                    let projection =
                        match affineValueFor graph.BlocksById graph.Affine Set.empty index with
                        | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue ->
                            IndexProjection(int index)
                        | Some index when graph.FunctionBody.FunctionId = function'.FunctionId ->
                            AffineIndexProjection index
                        | Some _ -> RangeProjection(0UL, System.UInt64.MaxValue)
                        | None -> RangeProjection(0UL, System.UInt64.MaxValue)

                    push (child, prefix, projection :: selection)
                | MirFixedArrayValue children ->
                    for index, child in List.indexed children do
                        nested (IndexProjection index) child
                | MirFixedArrayRepeat(child, length) when not (ConstantExtent.isZero length) ->
                    // Symbolic repeats conservatively cover every possible index;
                    // specialization supplies the exact physical extent later.
                    let length =
                        ConstantExtent.tryValue length |> Option.defaultValue System.UInt64.MaxValue

                    match selection with
                    | [] -> push (child, prefix @ [ RangeProjection(0UL, length) ], [])
                    | selected :: rest when
                        selectCarrierPath [ selected ] [ RangeProjection(0UL, length) ] |> Option.isSome
                        ->
                        push (child, prefix, rest)
                    | _ -> ()
                | MirClosedThunk(_, captures, _, _, _) ->
                    for _, child in captures do
                        push (child, prefix, selection)
                | _ ->
                    fallback
                    |> Option.iter (fun (value, prefix, selection) ->
                        found.Add(value, prefix, selection, recoveredAt fallback at))
            | _ -> ()

        found |> Seq.toList
