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

    /// One forwarding pass's source expansion: the storage classification, the
    /// imported loans it expands, and its bounded cache and loan counter.
    type private SourceExpansion =
        { BorrowsSlot: LoanKind -> Place -> bool
          NamesPlace: Place -> bool
          Imported: (LoanIssue * ResizeArray<Place>) list
          State: BorrowForwardingState }

    // Whether an imported loan is one kind of the same borrow as `current`: issued at the
    // same point, of the same place, into the same carriers (a call result's shared and
    // backing loans, a carrier guard).
    let private sameBorrow (current: LoanIssue) currentCarriers (issue: LoanIssue, carriers: ResizeArray<Place>) =
        issue.Point = current.Point
        && issue.Place = current.Place
        && (carriers |> Seq.toList) = currentCarriers

    // The sources a view-carrier loan keeps: its own place where a shared loan
    // inherits an exclusive one, a lone backing inherits a lending loan, or a
    // selected child lies within every matching carrier; otherwise what it inherits,
    // with its own place unless a matching carrier is exactly that place.
    let private reborrowedSources
        (current: LoanIssue)
        siblingKinds
        (matching: (LoanIssue * ResizeArray<Place>) list)
        inherited
        source
        =
        let exact =
            matching
            |> List.exists (fun (_, carriers) -> carriers |> Seq.exists ((=) source))

        if
            (current.Kind = SharedLoan
             && (matching |> List.exists (fun (issue, _) -> issue.Kind = ExclusiveLoan)))
            || (current.Kind = BackingLoan
                && not (
                    siblingKinds
                    |> List.exists (fun kind -> kind = SharedLoan || kind = ExclusiveLoan)
                )
                && (matching
                    |> List.exists (fun (issue, _) -> issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan)))
        then
            [ source ]
        elif
            current.Kind = ExclusiveLoan
            && (matching
                |> List.forall (fun (_, carriers) -> carriers |> Seq.exists (fun carrier -> carries source carrier)))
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

    // Recover original sources with a cache scoped to this forwarding pass. Cache hits
    // are valid only when their dependencies avoid the caller's active loan path.
    // Incomplete cycle answers are never cached; limits and error precedence match
    // the original traversal. Reissued loans consume IDs only after each source resolves.
    let rec private originalSources (expansion: SourceExpansion) visiting (current: LoanIssue) currentCarriers source =
        let state = expansion.State
        let key = current.Loan, source

        match state.Cache.TryGetValue key with
        | true, (sources, dependencies) when
            Set.intersect dependencies (Set.remove current.Loan visiting) |> Set.isEmpty
            ->
            sources, dependencies, true
        | _ ->
            state.Work <- state.Work + int64 expansion.Imported.Length * 2L + 1L

            if
                state.Work > int64 QueryLimits.defaults.MaxMirWork
                || Set.count visiting > QueryLimits.defaults.MaxDepth
            then
                state.Problem <- Some "MIR061 forwarded relation recovery exceeds the bounded work limit"
                [ source ], Set.singleton current.Loan, false
            else
                let sources, dependencies, complete =
                    originalSourcesCore expansion visiting current currentCarriers source

                if complete then
                    state.Cache[key] <- sources, dependencies

                sources, dependencies, complete

    and private originalSourcesCore (expansion: SourceExpansion) visiting (current: LoanIssue) currentCarriers source =
        // A loan's sources are what its place carried before the borrow: the other kinds
        // of the same borrow are never among them, even where the borrowed place is its
        // own carrier (a self reslice stored back, `out = Slice(out)`, G2c4).
        let candidates =
            expansion.Imported
            |> List.filter (fun (issue, carriers) ->
                not (sameBorrow current currentCarriers (issue, carriers))
                && carriers
                   |> Seq.exists (fun carrier -> carries source carrier || carries carrier source))

        let complete =
            candidates
            |> List.forall (fun (issue, _) -> not (Set.contains issue.Loan visiting))

        let upstream =
            candidates
            |> List.filter (fun (issue, _) -> not (Set.contains issue.Loan visiting))

        if upstream.IsEmpty then
            [ source ], Set.singleton current.Loan, complete
        elif expansion.BorrowsSlot current.Kind source then
            // A loan of storage (or of a shared view's slot, borrowed exclusively to
            // replace the view) keeps that place borrowed and inherits only the loans
            // its own authority preserves; it weakens nothing.
            let inherited, dependencies, complete =
                upstream
                |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)
                |> List.fold
                    (fun (sources, dependencies, complete) (issue, carriers) ->
                        let nested, nestedDependencies, nestedComplete =
                            originalSources
                                expansion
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
            forwardedSources expansion visiting current currentCarriers complete upstream source

    // A loan of a view carrier reborrows only what the carrier holds: it inherits the
    // upstream loans that preserve its kind, forwarded to the place it selects, and
    // must not weaken any of them.
    and private forwardedSources
        (expansion: SourceExpansion)
        visiting
        (current: LoanIssue)
        currentCarriers
        complete
        upstream
        source
        =
        let state = expansion.State

        let siblingKinds =
            expansion.Imported
            |> List.choose (fun (issue, carriers) ->
                if sameBorrow current currentCarriers (issue, carriers) then
                    Some issue.Kind
                else
                    None)

        if
            upstream
            |> List.exists (fun (issue: LoanIssue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)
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
                    (fun (sources, dependencies, complete) (issue, carriers: ResizeArray<Place>) ->
                        // The carrier's selection forwarded onto the loan's place, where
                        // that names a place (a List has no element places): otherwise the
                        // loan's whole place, which contains it.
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
                            |> Option.filter expansion.NamesPlace
                            |> Option.defaultValue issue.Place

                        let nested, nestedDependencies, nestedComplete =
                            originalSources
                                expansion
                                (Set.add issue.Loan visiting)
                                issue
                                (carriers |> Seq.toList)
                                forwarded

                        List.distinct (sources @ nested),
                        Set.union dependencies nestedDependencies,
                        complete && nestedComplete)
                    ([], Set.singleton current.Loan, complete)

            List.distinct (reborrowedSources current siblingKinds matching inherited source), dependencies, complete

    // A loan of a place that owns storage (a collection, owner or claim that carries
    // the loans of what it holds, CARRIED-LOAN-CONTAINERS-001) borrows that storage
    // as well as inheriting what it carries; a loan of a view carrier only reborrows
    // what the view carries (`borrowsSlot`, which also names a shared view's slot that
    // an exclusive loan borrows to replace the view). `namesPlace` says whether a
    // forwarded selection has a type at its place.
    let internal expandLoanSources
        (borrowsSlot: LoanKind -> Place -> bool)
        (namesPlace: Place -> bool)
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

        let expansion: SourceExpansion =
            { BorrowsSlot = borrowsSlot
              NamesPlace = namesPlace
              Imported = imported
              State = state }

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources, _, _ =
                originalSources expansion (Set.singleton issue.Loan) issue carriers issue.Place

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
                          yield point block.Id index, (Some instruction, MirInstruction.values instruction)

                      yield point block.Id block.Instructions.Length, (None, MirTerminator.blockValues block.Terminator)

                      if
                          block.Terminator.IsSome
                          && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
                      then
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

                      if
                          block.Terminator.IsSome
                          && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
                      then
                          yield point block.Id block.Instructions.Length, point block.Id (block.Instructions.Length + 1)

                      for target in MirTerminator.blockSuccessors block.Terminator do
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
                        if
                            block.Terminator.IsSome
                            && (MirTerminator.blockSuccessors block.Terminator).IsEmpty
                        then
                            Some(point block.Id (block.Instructions.Length + 1))
                        else
                            None)
                  Predecessors = predecessors
                  Entries = entries
                  Terminators = terminators
                  Environments = environments }

            recoveryGraphs.Add(body.FunctionId, graph)
            graph

    /// Whether a value of the type can carry a view loan: a view or what can hold one.
    let internal canCarryView (context: BorrowRecoveryFacts) typeId =
        typeId = context.Builtins.StringView || context.BorrowTypes.Contains typeId

    /// Whether a value of the type can carry a loan: a view or what can hold one, or an
    /// allocation-backed owner, whose carrier holds the backing loan of the allocator its
    /// storage came from (G10B). The allocation-backing recovery, the changed captures
    /// and retention read this gate; the borrow recovery, forwarding, the exports and a
    /// raw pointer's loan read canCarryView.
    let internal canCarryLoan (context: BorrowRecoveryFacts) (_: Set<TypeId>) typeId =
        canCarryView context typeId || context.AllocationBackedTypes.Contains typeId

    let internal changedCapturePlaces (context: BorrowRecoveryFacts) (_, captures: MirValue list) : Place list =
        let canCarryBorrow = canCarryLoan context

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
            // A path that reaches the local's declaration holds no value of it there.
            let mutable uninitialized = false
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
                    | Some(MirDeclareLocal(target, _, _)) when target = local -> uninitialized <- true
                    | _ -> previous at

            // The stores are all the local's values at `at` (`exact`) unless a path
            // reaches no store; `exact` also holds when those paths only reach the
            // local's declaration, where it holds no value.
            let exact = not unknown && (stores.Count > 0 || reachedEntry || uninitialized)

            let result =
                stores |> Seq.toList,
                (unknown || uninitialized || (stores.Count = 0 && not reachedEntry)),
                reachedEntry,
                mutations |> Seq.toList,
                exact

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
                    // A struct holds an owner in a field, a union in a case payload (WC-13).
                    let found = ResizeArray<PlaceProjection list>()

                    let mutable members =
                        (definition.Fields
                         |> List.map (fun field -> FieldProjection field.FieldId, field.Type))
                        @ (definition.Cases
                           |> List.collect (fun case ->
                               case.Fields
                               |> List.map (fun field -> CaseFieldProjection(case.CaseId, field.FieldId), field.Type)))

                    while not state.Cutoff && not members.IsEmpty do
                        let projection, memberType = members.Head
                        members <- members.Tail
                        let mutable nested = paths visiting memberType

                        while not state.Cutoff && not nested.IsEmpty do
                            let path = nested.Head
                            nested <- nested.Tail

                            if chargeOwnerPaths (1 + path.Length) then
                                found.Add(projection :: path)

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


    // The field value a product holds on a selected path, with the rest of the path.
    let private selectedProductField (fields: (FieldId * MirValue) list) selection =
        match selection with
        | FieldProjection field :: rest ->
            fields
            |> List.tryFind (fun (candidate, _) -> candidate = field)
            |> Option.map (fun (_, nested) -> rest, nested)
        | _ -> None

    // The payload a case value holds on a selected path: the nested value with the rest of
    // the path when the value is the selected case (WC-13), no value when it is another
    // case of the union (that case holds no owner on this path), and no answer for a path
    // that does not select a case payload.
    let private selectedCasePayload
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        typeId
        caseId
        (payload: MirValue list)
        selection
        =
        match selection with
        | CaseFieldProjection(selected, field) :: rest when selected = caseId ->
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
            |> Option.filter (fun case -> case.Fields.Length = payload.Length)
            |> Option.bind (fun case ->
                List.zip case.Fields payload
                |> List.tryFind (fun (candidate, _) -> candidate.FieldId = field))
            |> Option.map (fun (_, nested) -> Some(rest, nested))
            |> Option.orElseWith (fun () -> invalidOp "a case value does not match its case definition")
        | CaseFieldProjection _ :: _ -> Some None
        | _ -> None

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
                    selectedProductField fields selection
                    |> Option.bind (fun (rest, nested) -> resolve visiting at fallback rest nested)
                | MirCasePayload(nested, case, field, _) ->
                    resolve visiting at fallback (CaseFieldProjection(case, field) :: selection) nested
                | MirSumCase(typeId, caseId, payload) ->
                    match selectedCasePayload typeDefinitions typeId caseId payload selection with
                    | Some(Some(rest, nested)) -> resolve visiting at fallback rest nested
                    | Some None -> Some []
                    | None -> None
                | MirLoadLocal local when not (Set.contains (at, local, selection) visiting) ->
                    let source =
                        { Root = local
                          Projections = selection }

                    let definitions, _, incoming, _, exact = storesReaching graph at local selection

                    if not exact then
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
                | MirInvokeSuccess predecessor -> resolveAllocation visiting fallback selection value predecessor
                | MirUnary(MirSharedRetain, operand) -> resolve visiting at fallback selection operand
                // A value the body cannot see into (a call result, an operation) owns
                // nothing this body moved in (such a move was an argument's own Take): the
                // local it is stored in is its stable owner, as for an allocation (WC-13).
                | MirLoadLocal _ -> None
                | _ -> fallback |> Option.map List.singleton

        // An allocation's result is stable backing when it is allocated once and stored
        // into one immutable local; a boxed or retained value resolves its payload.
        and resolveAllocation visiting fallback selection (value: MirValue) predecessor =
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
                | _ -> fallback |> Option.map List.singleton
            | None -> None

        resolve Set.empty at None selection root


    /// One pending recovery step: the value, the carrier prefix and the selection it
    /// stands for, the point it is read at, the store fallback that reached it, and
    /// the reaching definitions on its path.
    type private RecoveryStep =
        MirValue *
        PlaceProjection list *
        PlaceProjection list *
        PointId option *
        (MirValue * PlaceProjection list * PlaceProjection list) option *
        Set<PointId * LocalId * PlaceProjection list>

    /// One recovery of the borrow values a root carries: its facts, graph and
    /// read point, the pending steps and the recovered origins, and the bounded
    /// pointer-payload storage cache.
    type private BorrowValueRecovery =
        { Facts: BorrowRecoveryFacts
          ReportsCall: MirValue -> bool
          // Whether this recovery follows allocation backing only (the scratch backing
          // loans): an undescribed call result is then also followed into its
          // allocation-backed arguments (undescribedBacking).
          AllocationBackingOnly: bool
          ActiveFunctions: Set<FunctionId>
          Graph: BorrowStoreGraph
          ReadPoint: PointId option
          Pending: Stack<RecoveryStep>
          Found: ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>
          ElementStorageCache: Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>
          mutable ElementDepth: int }

    let private elementType
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        match Map.tryFind typeId typeDefinitions with
        | Some { Kind = MirRawPointer(_, payload) }
        | Some { Kind = MirSpan payload }
        | Some { Kind = MirMutableSpan payload }
        | Some { Kind = MirOwnedArray payload }
        | Some { Kind = MirList payload } -> Some payload
        | _ -> Map.tryFind typeId fixedArrays |> Option.map _.ElementTypeId

    // The call a value's result comes from: an invocation's terminator or a direct call.
    let private resultCall boundary (graph: BorrowStoreGraph) (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess predecessor ->
            Map.tryFind predecessor graph.BlocksById
            |> Option.bind (fun block -> terminatorCall boundary block.Terminator)
        | _ -> directCall boundary value

    // The arguments a borrowing call's result borrows, in the graph it is evaluated in;
    // None for any other value (resultBorrowSources).
    let private borrowedArguments boundary graph value =
        resultCall boundary graph value
        |> Option.map resultBorrowSources
        |> Option.filter (List.isEmpty >> not)

    let rec private elementStorage (recovery: BorrowValueRecovery) visiting at (value: MirValue) =
        let recoveryProblem = recovery.Facts.Problem
        let elementStorageCache = recovery.ElementStorageCache
        let key = at, value

        match elementStorageCache.TryGetValue key with
        | true, result -> result
        | _ when
            recovery.ElementDepth >= QueryLimits.defaults.MaxDepth
            || elementStorageCache.Count >= QueryLimits.defaults.MaxMirWork
            ->
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 pointer payload recovery exceeds the bounded work limit"

            None
        | _ ->
            elementStorageCache.Add(key, None)
            recovery.ElementDepth <- recovery.ElementDepth + 1

            try
                let result =
                    elementStorageCore recovery visiting at value |> Option.map List.distinct

                elementStorageCache[key] <- result
                result
            finally
                recovery.ElementDepth <- recovery.ElementDepth - 1

    and private elementStorageCore (recovery: BorrowValueRecovery) visiting at (value: MirValue) =
        let context = recovery.Facts
        let graph = recovery.Graph
        let typeDefinitions = context.Boundary.Calls.Definitions
        let fixedArrays = context.Boundary.FixedArrays
        let storesReaching = storesReaching context
        let elementType = elementType typeDefinitions fixedArrays
        let elementStorage = elementStorage recovery

        match value.Kind with
        | MirLoadLocal local ->
            match at with
            | Some point when not (Set.contains (point, local) visiting) ->
                let definitions, unknown, incoming, mutations, _ =
                    storesReaching graph point local []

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
        | MirUnary((MirListAsSpan | MirListAsMutableSpan | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan), storage)
        | MirUnary(MirOwnedArrayAsPointer, storage) -> Some [ storage, at ]
        | _ ->
            let call = resultCall recovery.Facts.Boundary recovery.Graph value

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
                                        | _ when Map.containsKey argument.Type fixedArrays -> Some [ argument, at ]
                                        | _ -> elementStorage visiting at argument)

                            Option.map2 (@) state storage)
                        (Some []))

    // BA1: the argument values whose dependencies a call's result carries, each
    // with the result path it backs and the path of the argument it transfers
    // (RelationDescriptor.transfers). No loan of the argument's storage is involved:
    // recovery continues into the supplied value, as through an alias.
    let private transferredArguments (recovery: BorrowValueRecovery) (value: MirValue) =
        let appendProjections = appendProjections recovery.Facts.Boundary.Calls.Definitions
        let call = resultCall recovery.Facts.Boundary recovery.Graph value

        match call with
        | Some((_, resultType, _, _, _) as call) ->
            resultTransfers call
            |> List.choose (fun (target, source, argument) ->
                Option.map2
                    (fun resultPath argumentPath -> resultPath, argument, argumentPath)
                    (appendProjections resultType target.Path [])
                    (appendProjections argument.Type source.Path []))
        | None -> []

    // G10B, the caller default: a contract admits allocation backing implicitly
    // (RelationDescriptor.refines), so a call whose contract states no result fact but
    // an owned one (an interface slot, a callable type or a template application, whose
    // EL1 reading reads a result that holds no view as owned; a body's inference states
    // the backing it returns) may return a value that lives in the allocation of any
    // allocation-backed argument, a callable's captures included. The scratch backing
    // recovery follows the result into each such argument's whole value; this lends no
    // argument's storage.
    // A value the recovery follows. The borrow recovery follows what can carry a view
    // loan: an allocation-backed owner returned by a call does not borrow the call's
    // arguments (a Shared claim retained from a Change receiver lends nothing of it).
    // The backing recovery follows what can carry a loan, an allocation-backed owner
    // included, and a callable, whose closure's captures can carry allocation backing.
    let private carriesBacking (recovery: BorrowValueRecovery) typeId =
        if recovery.AllocationBackingOnly then
            canCarryLoan recovery.Facts Set.empty typeId
            || recovery.Facts.CallableTypes.Contains typeId
        else
            canCarryView recovery.Facts typeId

    let private undescribedBacking (recovery: BorrowValueRecovery) (value: MirValue) =
        let facts = recovery.Facts

        let describesResult relations =
            RelationDescriptor.relations relations
            |> List.exists (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> true
                | Owned _
                | SharedBorrow _
                | ExclusiveBorrow _
                | BackedBy _
                | InvalidatedBy _
                | RetainedUntil _
                | GenerationBound _
                | Disjoint _
                | NoSuspendWhileLive _
                | CrossingRequirement _ -> false)

        // A callable call may also return a value in the allocation its closure captured
        // (G10B2): the invoked callable is followed like an argument.
        let invokedCallable =
            match BorrowForms.call value with
            | ValueCall.CallableCall(callee, _) -> [ callee ]
            | ValueCall.InvokedCall predecessor ->
                match Map.tryFind predecessor recovery.Graph.BlocksById |> Option.bind _.Terminator with
                | Some(MirCallableInvoke(callee, _, _, _, _)) -> [ callee ]
                | Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirInterfaceInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirReturn _ | MirFail _ | MirBoxCreate _ | MirSystemBoxAllocate _ | MirListReserve _ | MirSystemListReserve _ | MirSmallListAdd _ | MirSmallListSet _ | MirCheckedBinary _ | MirCheckedBinaryFailure _ | MirCheckedRefCount _ | MirTryResult _ | MirPanic | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
                | None -> []
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.NotACall -> []

        if not recovery.AllocationBackingOnly then
            []
        else
            match resultCall recovery.Facts.Boundary recovery.Graph value with
            | Some(_, resultType, relations, _, arguments) when
                facts.AllocationBackedTypes.Contains resultType
                && not (describesResult relations)
                ->
                arguments @ invokedCallable
                |> List.filter (fun argument -> carriesBacking recovery argument.Type)
                |> List.map (fun argument -> [], argument, [])
            | Some _
            | None -> []

    let private recoveredAt fallback at =
        match fallback, at with
        | Some _, Some at -> DefinedAt at
        | _ -> RootOrigin

    // A pointer read carries the loans of the storage its pointer reaches.
    let private recoverPointerRead (recovery: BorrowValueRecovery) (prefix, selection, at, fallback, visiting) operand =
        let recoveryProblem = recovery.Facts.Problem
        let pending = recovery.Pending

        match elementStorage recovery Set.empty (Option.orElse recovery.ReadPoint at) operand with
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

    // A borrow-capable aggregate or wrapper carries what its selected children carry.
    let private recoverAggregate
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts
        let graph = recovery.Graph
        let typeDefinitions = context.Boundary.Calls.Definitions
        let function' = context.Function
        let found = recovery.Found

        let push (child, prefix, selection) =
            recovery.Pending.Push(child, prefix, selection, at, fallback, visiting)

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
        | MirCasePayload(child, case, field, _) -> push (child, prefix, CaseFieldProjection(case, field) :: selection)
        | MirProduct(_, fields) ->
            for field, child in fields do
                nested (FieldProjection field) child
        | MirSumCase(typeId, caseId, children) ->
            Map.tryFind typeId typeDefinitions
            |> Option.bind (fun definition -> definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
            |> Option.iter (fun case ->
                for field, child in List.zip case.Fields children do
                    nested (CaseFieldProjection(caseId, field.FieldId)) child)
        | MirBinary(child, MirFixedArrayIndex, index) ->
            let projection =
                match affineValueFor graph.BlocksById graph.Affine Set.empty index with
                | Some(AffineConstant index) when index <= uint64 System.Int32.MaxValue -> IndexProjection(int index)
                | Some index when graph.FunctionBody.FunctionId = function'.FunctionId -> AffineIndexProjection index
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
            | selected :: rest when selectCarrierPath [ selected ] [ RangeProjection(0UL, length) ] |> Option.isSome ->
                push (child, prefix, rest)
            | _ -> ()
        | MirClosedThunk(_, captures, _, _, _) ->
            for _, child in captures do
                push (child, prefix, selection)
        | _ ->
            fallback
            |> Option.iter (fun (value, prefix, selection) ->
                found.Add(value, prefix, selection, recoveredAt fallback at))

    // Whether a callee value names nothing of the callee itself (a local, an invoke
    // result, a scratch allocator), so that it means the same in the caller.
    let rec private calleeFree (value: MirValue) =
        match value.Kind with
        | MirLoadLocal _
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> false
        | MirConstantParameter _
        | MirScalarConstantRecipe _
        | MirInt32Constant _
        | MirInt64Constant _
        | MirUnsignedConstant _
        | MirStringConstant _
        | MirBooleanConstant _
        | MirUnitConstant
        | MirFunctionAddress _
        | MirInterfaceMethodAddress _
        | MirTransfer _
        | MirPass _
        | MirCall _
        | MirCallableCall _
        | MirClosedThunk _
        | MirInterfaceCall _
        | MirOpaquePack _
        | MirErasedPack _
        | MirUnary _
        | MirBinary _
        | MirAtomicOperation _
        | MirIntegerNamed _
        | MirStructuredCallbackScope _
        | MirProduct _
        | MirFixedArrayValue _
        | MirFixedArrayRepeat _
        | MirField _
        | MirSumCase _
        | MirCaseTest _
        | MirCasePayload _
        | MirAwait _ -> MirValue.children value |> List.forall calleeFree

    // A compiler-known view the callee took of a capture it holds (`(change right)[0..1]`
    // in a closure capturing `change right`) is, in the caller, the same view of the
    // captured value. A view whose other operand names a callee value (a local, a call
    // result) cannot move to the caller, and neither can a field view (its receiver is a
    // callee place).
    // `capturedValue` gives the caller's value of a callee local the view's operand
    // loads, or None when that local is not a capture.
    let private callerView
        (compilerKnownLoan: MirValue -> 'loan option)
        (calleeGraph: BorrowStoreGraph)
        (capturedValue: LocalId -> MirValue option)
        (origin: MirValue)
        =
        let rec captured (operand: MirValue) =
            match checkedPredecessorValue calleeGraph.BlocksById operand, operand.Kind with
            | Some checkedValue, _ -> captured checkedValue
            | None, MirPass(_, _, _, _, nested)
            | None, MirTransfer(_, _, nested) -> captured nested
            | None, MirLoadLocal local -> capturedValue local
            | None, _ -> None

        match compilerKnownLoan origin with
        | None -> None
        | Some _ ->
            match origin.Kind with
            | MirUnary(operation, operand) ->
                captured operand
                |> Option.map (fun capture ->
                    { origin with
                        Kind = MirUnary(operation, capture) })
            | MirBinary(operand, operation, other) when calleeFree other ->
                captured operand
                |> Option.map (fun capture ->
                    { origin with
                        Kind = MirBinary(capture, operation, other) })
            | MirBinary _
            | MirField _
            | MirConstantParameter _
            | MirScalarConstantRecipe _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant
            | MirLoadLocal _
            | MirFunctionAddress _
            | MirInterfaceMethodAddress _
            | MirTransfer _
            | MirPass _
            | MirCall _
            | MirCallableCall _
            | MirClosedThunk _
            | MirInterfaceCall _
            | MirOpaquePack _
            | MirErasedPack _
            | MirAtomicOperation _
            | MirIntegerNamed _
            | MirStructuredCallbackScope _
            | MirProduct _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _
            | MirSumCase _
            | MirCaseTest _
            | MirCasePayload _
            | MirInvokeSuccess _
            | MirInvokeFailure _
            | MirAwait _
            | MirScratchAllocator _ -> None

    /// Whether the creator of a closure names a compiler-known view the closure's body
    /// (`context.Function`) takes: callerView finds it a view of one of the captures,
    /// with no operand that names a body value. BorrowForwarding leaves such a view,
    /// stored from one capture into another, to the creator, which issues its loan at
    /// each invocation (callbackStoredViews, G2c). Only whether the view is named
    /// matters here, so each capture stands for itself.
    let internal creatorNamesView (context: BorrowRecoveryFacts) (captures: Set<LocalId>) (view: MirValue) =
        let graph =
            graphFor context.Boundary context.FunctionPoints context.Graphs context.Function

        let capturedValue local =
            if captures.Contains local then
                Some
                    { Kind = MirLoadLocal local
                      Type = view.Type }
            else
                None

        callerView (compilerKnownLoan context.Boundary.Calls.Definitions) graph capturedValue view
        |> Option.isSome

    // What an origin a closure leaves in one of its Change captures names in the body
    // that invoked it (callbackStores): a capture's value with the origin's path in it,
    // a compiler-known view of a capture (callerView), or nothing the caller can name.
    type private CallbackOrigin =
        | CapturedSource of MirValue * PlaceProjection list
        | CallerView of MirValue
        | UnnamedOrigin

    // What a store into `path` of a local leaves for a selection of that local: the rest
    // of the selection inside the stored value, or the stored value's selected carrier.
    let private storedSelection prefix selection path =
        if startsWith path selection then
            Some(prefix, List.skip path.Length selection)
        else
            selectedCarrier prefix selection path |> Option.map (fun prefix -> prefix, [])

    let rec private recoverValues
        (context: BorrowRecoveryFacts)
        allocationBackingOnly
        (reportsCall: MirValue -> bool)
        activeFunctions
        (graph: BorrowStoreGraph)
        at
        readPoint
        root
        =
        let recovery: BorrowValueRecovery =
            { Facts = context
              ReportsCall = reportsCall
              AllocationBackingOnly = allocationBackingOnly
              ActiveFunctions = activeFunctions
              Graph = graph
              ReadPoint = readPoint
              Pending = Stack<RecoveryStep>()
              Found = ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>()
              ElementStorageCache = Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>()
              ElementDepth = 0 }

        let recoveryProblem = context.Problem
        let pending = recovery.Pending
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

            recoverValue recovery value (prefix, selection, at, fallback, visiting)

        recovery.Found |> Seq.toList

    // The origins one popped value records, and the values it continues into.
    and private recoverValue
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts
        let compilerKnownLoan = compilerKnownLoan context.Boundary.Calls.Definitions
        let appendProjections = appendProjections context.Boundary.Calls.Definitions
        let canCarryBorrow _ typeId = carriesBacking recovery typeId
        let reportsCall = recovery.ReportsCall

        // An allocator is where an undescribed result may live (a closure's captured
        // scratch allocator): the backing recovery reports it (G10B2).
        let reportsAllocator (value: MirValue) =
            recovery.AllocationBackingOnly && value.Type = context.Builtins.Allocator

        let found = recovery.Found

        // In a closure body's graph a borrowing call's result is reported: its creator
        // names it through the arguments it borrows (callbackStores, G2c4).
        let reportsCall value =
            reportsCall value
            || recovery.Graph.FunctionBody.FunctionId <> context.Function.FunctionId
               && (borrowedArguments context.Boundary recovery.Graph value).IsSome

        let operatorValue =
            checkedPredecessorValue context.Blocks value |> Option.defaultValue value

        let carriesOperationBacking =
            match MirOperation.valueClassification context.Boundary.Calls.Definitions operatorValue with
            | Some usage -> usage.Classification.Backing
            | None -> None

        let push (child, prefix, selection) =
            recovery.Pending.Push(child, prefix, selection, at, fallback, visiting)

        let transfers =
            transferredArguments recovery value @ undescribedBacking recovery value

        match compilerKnownLoan value, value.Kind with
        | None, _ when carriesOperationBacking.IsSome ->
            let path =
                match carriesOperationBacking.Value.ResultPath with
                | DirectOperationResult -> []
                | OptionPayloadOperationResult -> OptionSemanticRoles.payloadPath

            match appendProjections value.Type path [] with
            | Some path ->
                if selectedCarrier prefix selection path |> Option.isSome then
                    found.Add(value, prefix, selection, recoveredAt fallback at)

                // A retained claim, a weak reference and an upgraded claim name their
                // source's allocation: the backing recovery follows them into it (G10B).
                // An operation that preserves its operand's payload dependencies (a
                // retained claim, an array taking over a list, a Box's moved-out payload)
                // also carries what the operand carried, so the loan recovery follows it
                // when the result can carry a loan (BOX-TAKE-PAYLOAD-001: a mutable
                // carrier is issued its loans by this recovery at the store).
                let followsOperand =
                    recovery.AllocationBackingOnly
                    || (carriesOperationBacking.Value.PreservePayloadDependencies
                        && canCarryBorrow Set.empty value.Type)

                if followsOperand then
                    MirOperation.valueClassification context.Boundary.Calls.Definitions operatorValue
                    |> Option.iter (fun usage ->
                        if startsWith path selection then
                            push (usage.Operand, prefix, List.skip path.Length selection)
                        else
                            selectedCarrier prefix selection path
                            |> Option.iter (fun prefix -> push (usage.Operand, prefix, [])))
            | None -> ()
        | _, MirUnary(MirPointerRead, operand) when canCarryBorrow Set.empty value.Type ->
            recoverPointerRead recovery (prefix, selection, at, fallback, visiting) operand
        | _, MirBinary(operand, MirMutableSpanSlice, _) ->
            // An exclusive subslice is an exclusive reborrow of its operand
            // (BR-12): like every compiler-known view of a view it borrows the
            // operand span itself, and it keeps the operand's own origin. An
            // operand that is itself a compiler-known view evaluated here (the
            // span of `(change array)[a..b]`) already is that one borrow of its
            // source; recording the subslice beside it would lend the source
            // twice from one evaluation. That operand may reach the subslice
            // through a pass, a transfer or a checked predecessor (IE-19:
            // `(change (change values)[0..3])[1..2]`).
            let rec evaluated (operand: MirValue) =
                match checkedPredecessorValue context.Blocks operand, operand.Kind with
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
        | _ when reportsCall value || reportsAllocator value ->
            found.Add(value, prefix, selection, recoveredAt fallback at)
        | _, MirLoadLocal local when canCarryBorrow Set.empty value.Type ->
            recoverLoadedLocal recovery value local (prefix, selection, at, fallback, visiting)
        | _ when canCarryBorrow Set.empty value.Type ->
            recoverAggregate recovery value (prefix, selection, at, fallback, visiting)
        | _ -> ()

    // A loaded borrow-capable local carries what its stored view paths, its
    // reaching definitions and the callback stores that mutate it carry.
    and private recoverLoadedLocal
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        local
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts
        let typeDefinitions = context.Boundary.Calls.Definitions
        let storesReaching = storesReaching context
        let typeAtPlace = typeAtPlace typeDefinitions context.Boundary.FixedArrays

        let storedViewPaths =
            storedViewPaths context.Builtins context.BorrowTypes typeDefinitions

        let pending = recovery.Pending
        let found = recovery.Found

        let push (child, prefix, selection) =
            pending.Push(child, prefix, selection, at, fallback, visiting)

        // The backing recovery reads the whole selected value: an allocation-backed
        // owner beside a view (a struct holding a raw pointer and an OwnedArray) keeps
        // its allocation outside the view paths (G10B2).
        let paths =
            if recovery.AllocationBackingOnly then
                [ [] ]
            else
                typeAtPlace value.Type selection
                |> Option.map (storedViewPaths Set.empty)
                |> Option.defaultValue [ [] ]

        match at, paths with
        | Some _, paths when paths <> [ [] ] && not paths.IsEmpty ->
            for path in paths do
                push (value, prefix @ path, selection @ path)
        | Some at, _ when not (Set.contains (at, local, selection) visiting) ->
            let definitions, unknown, incoming, mutations, _ =
                storesReaching recovery.Graph at local selection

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
                recoverCallbackStores recovery local (prefix, selection, at, fallback, visiting) mutationPoint

                if recovery.Graph.FunctionBody.FunctionId <> context.Function.FunctionId then
                    recoverCallRetentions recovery local (prefix, selection, at, fallback, visiting) mutationPoint
        // A revisit of the same load along a definition cycle (a loop that narrows the
        // local) adds no origin: the first visit already follows every reaching
        // definition (FR-14).
        | Some _, _ -> ()
        | None, _ -> found.Add(value, prefix, selection, recoveredAt fallback at)

    // A closure invoked at a mutation point that stores into the local through a
    // Change capture carries, into the local, what the callee's parameter holds at
    // each of its exits, resolved back to the captured values.
    and private recoverCallbackStores
        (recovery: BorrowValueRecovery)
        local
        (prefix, selection, at: PointId, fallback, visiting)
        mutationPoint
        =
        let context = recovery.Facts
        let recoveryProblem = context.Problem
        let pending = recovery.Pending

        let stores =
            callbackStores
                context
                recovery.AllocationBackingOnly
                recovery.ReportsCall
                recovery.ActiveFunctions
                recovery.Graph
                mutationPoint

        for target, (destination: Place), origins in stores do
            if destination.Root = local then
                if Set.contains target recovery.ActiveFunctions then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 recursive callback store origin is not admitted"
                else
                    match storedSelection prefix selection destination.Projections with
                    | Some(storePrefix, storeSelection) ->
                        for named, originPrefix, originSelection in origins () do
                            match storedSelection storePrefix storeSelection originPrefix, named with
                            | None, _ -> ()
                            | Some(prefix, suffix), CapturedSource(capture, projections) ->
                                pending.Push(
                                    capture,
                                    prefix,
                                    projections @ originSelection @ suffix,
                                    Some mutationPoint,
                                    fallback,
                                    Set.add (at, local, selection) visiting
                                )
                            | Some(prefix, suffix), CallerView view ->
                                pending.Push(
                                    view,
                                    prefix,
                                    originSelection @ suffix,
                                    Some mutationPoint,
                                    fallback,
                                    Set.add (at, local, selection) visiting
                                )
                            // An origin the caller cannot name (a view of a callee-local
                            // value, or of a capture through a computed operand) fails
                            // closed as the escape it may be.
                            | Some _, UnnamedOrigin ->
                                RecoveryProblem.setRule
                                    recoveryProblem
                                    (BorrowRecoveryFacts.violation
                                        context
                                        BorrowedResultEscape
                                        (BorrowRecoveryFacts.locationOf context mutationPoint))
                                    "MIR061 callback store origin is not admitted"
                    | None -> ()

    // A call at a mutation point of a closure's body that retains an argument into the
    // local through a Change argument (BorrowCalls.retainingCalls) leaves that argument's
    // value in it (G2c3). Only a closure's recovery (callbackStores) follows retentions:
    // in a recovered body's own graph, a retention's loans are issued into the target's
    // carriers (BorrowIssue.callRetentions) and checked there (BorrowForwarding).
    and private recoverCallRetentions
        (recovery: BorrowValueRecovery)
        local
        (prefix, selection, at: PointId, fallback, visiting)
        mutationPoint
        =
        let context = recovery.Facts
        let graph = recovery.Graph
        let instruction, roots = graph.Entries[mutationPoint]
        let terminator = Map.tryFind mutationPoint graph.Terminators |> Option.flatten

        let argumentPlace =
            retentionTargetPlace graph.BlocksById (place context.Boundary.Calls.Definitions [])

        for signature, pairs, arguments in retainingCalls context.Boundary instruction roots terminator do
            for target, source in pairs do
                let item boundary =
                    BoundarySignature.item signature.HasReceiver boundary arguments

                match item target |> Option.bind argumentPlace, item source with
                | Some(destination: Place), Some value when destination.Root = local ->
                    match storedSelection prefix selection destination.Projections with
                    | Some(storePrefix, storeSelection) ->
                        // A retention between parts of the arguments keeps the source's
                        // whole value in the selected carrier.
                        let storeSelection =
                            if target.Path.IsEmpty && source.Path.IsEmpty then
                                storeSelection
                            else
                                []

                        recovery.Pending.Push(
                            value,
                            storePrefix,
                            storeSelection,
                            Some mutationPoint,
                            fallback,
                            Set.add (at, local, selection) visiting
                        )
                    | None -> ()
                | _ -> ()

    // The Change captures of each closure invoked at a mutation point: the callee, the
    // invoking body's destination place, and the origins the callee's parameter holds
    // at each of its exits, named in the invoking body (CallbackOrigin). `origins` runs
    // the callee's recovery, so a consumer checks recursion before calling it.
    and private callbackStores
        (context: BorrowRecoveryFacts)
        allocationBackingOnly
        reportsCall
        activeFunctions
        (graph: BorrowStoreGraph)
        mutationPoint
        =
        let place = place context.Boundary.Calls.Definitions
        let graphFor = graphFor context.Boundary context.FunctionPoints context.Graphs
        let callerView = callerView (compilerKnownLoan context.Boundary.Calls.Definitions)

        let named calleeGraph (captureMap: Map<LocalId, MirValue>) origin =
            match place [] origin with
            | Some source when captureMap.ContainsKey source.Root ->
                CapturedSource(captureMap[source.Root], source.Projections)
            | _ ->
                match callerView calleeGraph (fun local -> Map.tryFind local captureMap) origin with
                | Some view -> CallerView view
                | None -> UnnamedOrigin

        // A borrowing call's result names what it borrows, as a direct store of it does
        // (BorrowForwarding.storesBorrowedResult): a view argument's own origins at the
        // call; an owner argument's storage is unnamed (G2c4). `visited` stops a call that
        // reaches itself through its argument (a loop's `t = Slice(t)`): its other
        // reaching definitions are already recovered.
        let rec namedOrigins
            calleeGraph
            captureMap
            activeFunctions
            visited
            point
            (origin, prefix, selection, recovered)
            =
            let point =
                match recovered with
                | DefinedAt at -> Some at
                | RootOrigin
                | EntryOrigin -> point

            match borrowedArguments context.Boundary calleeGraph origin, point with
            | None, _ -> [ named calleeGraph captureMap origin, prefix, selection ]
            | Some _, Some at when Set.contains (at, origin) visited -> []
            | Some arguments, Some at ->
                let visited = Set.add (at, origin) visited

                [ for (argument: MirValue) in arguments do
                      if canCarryView context argument.Type then
                          for nested in
                              recoverValues
                                  context
                                  allocationBackingOnly
                                  reportsCall
                                  activeFunctions
                                  calleeGraph
                                  (Some at)
                                  (Some at)
                                  argument do
                              for named, _, nestedSelection in
                                  namedOrigins calleeGraph captureMap activeFunctions visited (Some at) nested do
                                  yield named, prefix, nestedSelection
                      else
                          // A view of an owner's storage (the closure's own or a captured
                          // one) has no loan this body can issue: the closure's own check
                          // rejects it (BorrowForwarding.storesBorrowedResult); fail closed.
                          yield UnnamedOrigin, prefix, [] ]
            | Some _, None -> [ UnnamedOrigin, prefix, selection ]

        [ for target, captures in Map.tryFind mutationPoint graph.Environments |> Option.defaultValue [] do
              match Map.tryFind target context.Boundary.Calls.Functions with
              | Some callee when captures.Length <= callee.Parameters.Length ->
                  let parameters = List.take captures.Length callee.Parameters

                  let captureMap =
                      List.zip parameters captures
                      |> List.map (fun (parameter, capture) -> parameter.LocalId, capture)
                      |> Map.ofList

                  let calleeGraph = graphFor callee

                  for parameter in parameters do
                      let destination =
                          match captureMap[parameter.LocalId].Kind with
                          | MirPass(_, Change, _, _, _) -> place [] captureMap[parameter.LocalId]
                          | _ -> None

                      match destination with
                      | Some destination ->
                          let origins () =
                              [ for exitPoint in calleeGraph.Exits do
                                    let value =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let activeFunctions = Set.add target activeFunctions

                                    for found in
                                        recoverValues
                                            context
                                            allocationBackingOnly
                                            reportsCall
                                            activeFunctions
                                            calleeGraph
                                            (Some exitPoint)
                                            (Some exitPoint)
                                            value do
                                        yield!
                                            namedOrigins
                                                calleeGraph
                                                captureMap
                                                activeFunctions
                                                Set.empty
                                                (Some exitPoint)
                                                found ]

                          yield target, destination, origins
                      | None -> ()
              | _ -> () ]

    /// The borrow values a root carries at one point (recoverValues).
    let internal recoverBorrowValues context reportsCall activeFunctions graph at readPoint root =
        recoverValues context false reportsCall activeFunctions graph at readPoint root

    /// The compiler-known views each closure invoked at a point stores from a capture
    /// into one of its Change captures (`chosen = (change right)[0..1]`), named in the
    /// invoking body: the destination place, the view, and its prefix and selection in
    /// the stored value (callbackStores). BorrowIssue issues their loans there (G2c).
    let internal callbackStoredViews context reportsCall (graph: BorrowStoreGraph) point =
        let activeFunctions = Set.singleton context.Function.FunctionId

        [ for target, destination, origins in callbackStores context false reportsCall activeFunctions graph point do
              if not (Set.contains target activeFunctions) then
                  for named, prefix, selection in origins () do
                      match named with
                      | CallerView view -> yield destination, view, prefix, selection
                      // A captured value the closure stores keeps the loans it carries
                      // (BorrowForwarding.forwardInvokedCaptures); an origin the invoking
                      // body cannot name is rejected where the destination is read
                      // (recoverCallbackStores).
                      | CapturedSource _
                      | UnnamedOrigin -> () ]

    /// The captured values each closure invoked at a point stores into one of its Change
    /// captures whose invoking-body place `outlives` names (callbackStores): the
    /// destination and the capture's value, or None for an origin the invoking body
    /// cannot name. A compiler-known view of a capture is callbackStoredViews' (G2c2).
    let internal callbackStoredCaptures context (graph: BorrowStoreGraph) (outlives: Place -> bool) point =
        let activeFunctions = Set.singleton context.Function.FunctionId

        // The backing recovery follows callables and owners as well as views.
        [ for target, destination, origins in callbackStores context true (fun _ -> false) activeFunctions graph point do
              // A recursive invocation's stores have no origin this body can follow.
              if outlives destination && Set.contains target activeFunctions then
                  yield destination, None
              elif outlives destination then
                  for named, _, _ in origins () do
                      match named with
                      | CapturedSource(capture, _) -> yield destination, Some capture
                      | UnnamedOrigin -> yield destination, None
                      | CallerView _ -> () ]

    /// The allocation backing a root carries: as recoverBorrowValues, and an undescribed
    /// call's result is also followed into its allocation-backed arguments (G10B).
    let internal recoverAllocationBacking context reportsCall activeFunctions graph at readPoint root =
        recoverValues context true reportsCall activeFunctions graph at readPoint root
