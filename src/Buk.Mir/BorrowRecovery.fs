// What this file is:
// BorrowRecovery owns current-context loan-origin recovery, reaching stores and stable owners.
// What it does:
// Consumes MirFacts' immutable point/CFG products, derives current affine and captured-environment facts, finds the stores that reach a use, expands loan sources along forwarded relations and recovers stable owner paths and carried borrow values. Names the roots a point changes opaquely (opaqueChangedRootsAt) and whether a type holds a write token (holdsBoundaryWriteToken).
// Why and how:
// Loan issue, forwarding, exports and accesses all start from the values a local's reaching stores recover (D3 module 5). The work is bounded by the recovery problem, and caches live in the per-function fact records.
// Each root owns fresh callee readings, affine/environment lazies and mutable recovery
// state. Only the raw block-derived products are shared; callback demand order stays fixed.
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

    /// One forwarding pass's source expansion: the storage classification, the
    /// imported loans it expands, and its bounded cache and loan counter.
    type private SourceExpansion =
        { BorrowsSlot: LoanKind -> Place -> bool
          NamesPlace: Place -> bool
          Reaches: LoanIssue -> Place -> PointId -> bool
          Origins: BorrowCarrierOrigins
          Imported: (LoanIssue * ResizeArray<Place>) list
          // The capture loans of closures (carrier guards, which keep their own places).
          // A shared loan that reads through a closure's place (a callable result
          // `r = mk()` passed on to `IdS(r)`) inherits what the closure captured (BA1,
          // BA2: a capture loan is a loan of the captured place; RR45). A loan that
          // passes the closure itself on (Change, Take) keeps its own capture authority.
          CaptureGuards: (LoanIssue * ResizeArray<Place>) list
          // The descriptor place a loan had before it was re-sourced to stable storage
          // (BorrowForwarding.resourceStableArrays): what carried its sources is still
          // found through that place.
          Descriptors: Map<LoanId, Place>
          State: BorrowForwardingState }

    // Whether an imported loan is one kind of the same borrow as `current`: issued at the
    // same point, of the same place, into the same carriers (a call result's shared and
    // backing loans, a carrier guard).
    let private sameBorrow
        (origins: BorrowCarrierOrigins)
        (current: LoanIssue)
        currentCarriers
        (issue: LoanIssue, carriers: ResizeArray<Place>)
        =
        let issued loan fallback =
            match origins.IssuedCarriers.TryGetValue loan with
            | true, initial -> initial
            | _ -> fallback

        issue.Point = current.Point
        && issue.Place = current.Place
        && issued issue.Loan (List.ofSeq carriers) = issued current.Loan currentCarriers

    // The sources a view-carrier loan keeps: its own place where a shared loan
    // inherits an exclusive one, a lone backing inherits a lending loan, or a
    // selected child lies within every matching carrier; otherwise what it inherits,
    // with its own place unless a matching carrier is exactly that place.
    let private reborrowedSources
        (captureGuard: LoanIssue -> bool)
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
             && (matching
                 |> List.exists (fun (issue, _) -> issue.Kind = ExclusiveLoan && not (captureGuard issue))))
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

    // An exclusive closure capture loan a shared read through the closure's place
    // inherits (BA1, BA2, K18): the read keeps the captured place borrowed shared, as a
    // reborrow under the capture's authority (expandLoanSources pairs them).
    let private isCaptureGuard (expansion: SourceExpansion) (issue: LoanIssue) =
        expansion.CaptureGuards
        |> List.exists (fun (guard, _) -> guard.Loan = issue.Loan)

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
        // A store issues its loans after the stored value replaced the carrier, but the
        // value was read before that store: `v = Rest(v)` keeps what old `v` carried.
        let readPoint =
            match Map.tryFind current.Point expansion.Origins.StoreAt with
            | Some((store, _) :: _) -> store
            | _ -> current.Point

        let sourcePlaces =
            match Map.tryFind current.Loan expansion.Descriptors with
            | Some descriptor when source = current.Place && descriptor <> source -> [ source; descriptor ]
            | _ -> [ source ]

        // Only a capture loan a shared loan can inherit is upstream of it: a capture's
        // backing loan stays with the closure, whose own carrier liveness keeps it
        // (a backing upstream would read as weakening the shared loan, MIR061).
        let upstreamLoans =
            if current.Kind = SharedLoan then
                expansion.Imported
                @ (expansion.CaptureGuards
                   |> List.filter (fun (guard, _) -> preserves guard.Kind current.Kind))
            else
                expansion.Imported

        let candidates =
            upstreamLoans
            |> List.filter (fun (issue, carriers) ->
                not (sameBorrow expansion.Origins current currentCarriers (issue, carriers))
                && carriers
                   |> Seq.exists (fun carrier ->
                       sourcePlaces
                       |> List.exists (fun source -> carries source carrier || carries carrier source)
                       && expansion.Reaches issue carrier readPoint))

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
            // Observing storage that contains an exclusive carrier keeps that carrier's
            // loan live through the child storage loan (useCarriers). It does not create
            // another shared borrow of the exclusive carrier's original descriptor.
            // Backing dependencies still expand, and exclusive storage borrows retain
            // their authority as before.
            let inherited, dependencies, complete =
                upstream
                |> List.filter (fun (issue, _) ->
                    preserves issue.Kind current.Kind
                    && not (
                        current.Kind = SharedLoan
                        && issue.Kind = ExclusiveLoan
                        && not (isCaptureGuard expansion issue)
                    ))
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
                if sameBorrow expansion.Origins current currentCarriers (issue, carriers) then
                    Some issue.Kind
                else
                    None)

        // A capture loan inherited by a shared read (BP-CAPTURE-INHERIT) has no sibling
        // kinds: the backing of what it captured stays with the closure, whose carrier
        // liveness keeps it, so only the upstream loans it preserves are forwarded.
        let unpreserved =
            upstream
            |> List.filter (fun (issue: LoanIssue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)

        if not (isCaptureGuard expansion current) && not unpreserved.IsEmpty then
            // A reborrow that cannot keep only its referent's allocation backing (the `is`-bound
            // payload of a var holder read through Get) is the program's rejection, located at
            // the reborrow (BP-R232): the problem stays set, so nothing is admitted.
            match unpreserved with
            | (issue, _) :: _ when
                state.BackingNotKept.IsNone
                && unpreserved |> List.forall (fun (issue, _) -> issue.Kind = BackingLoan)
                ->
                state.BackingNotKept <- Some(current.Point, current.Place.Root, issue.Place.Root)
            | _ -> ()

            state.Problem <- Some "MIR061 forwarded relation cannot weaken its source loan"

        let matching =
            upstream |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)

        // An upstream backing loan grants no access authority: it records the allocation
        // the carrier's referent lives in, which the borrow's own backing sibling keeps
        // (the check above). A shared or exclusive reborrow of a carrier whose upstream is
        // backing only (a List's MutableSpan, split by SplitAtMut) weakens nothing: like a
        // carrier with no upstream, it borrows its own place (TM-35).
        if
            matching.IsEmpty
            && current.Kind <> BackingLoan
            && upstream |> List.forall (fun (issue, _) -> issue.Kind = BackingLoan)
        then
            [ source ], Set.singleton current.Loan, complete
        elif matching.IsEmpty then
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

            List.distinct (reborrowedSources (isCaptureGuard expansion) current siblingKinds matching inherited source),
            dependencies,
            complete

    // A loan of a place that owns storage (a collection, owner or claim that carries
    // the loans of what it holds, CARRIED-LOAN-CONTAINERS-001) borrows that storage
    // as well as inheriting what it carries; a loan of a view carrier only reborrows
    // what the view carries (`borrowsSlot`, which also names a shared view's slot that
    // an exclusive loan borrows to replace the view). `namesPlace` says whether a
    // forwarded selection has a type at its place.
    let internal expandLoanSources
        (borrowsSlot: LoanKind -> Place -> bool)
        (namesPlace: Place -> bool)
        (reaches: LoanIssue -> Place -> PointId -> bool)
        (origins: BorrowCarrierOrigins)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (imported: (LoanIssue * ResizeArray<Place>) list)
        (guards: (LoanIssue * ResizeArray<Place>) list)
        (upstreamGuards: (LoanIssue * ResizeArray<Place>) list)
        (descriptors: Map<LoanId, Place>)
        (sameAuthority: ResizeArray<LoanId * LoanId>)
        initialNextLoan
        initialProblem
        =
        let state =
            { Cache = Dictionary<LoanId * Place, Place list * Set<LoanId>>()
              Work = 0L
              NextLoan = initialNextLoan
              Problem = initialProblem
              BackingNotKept = None }

        let expansion: SourceExpansion =
            { BorrowsSlot = borrowsSlot
              NamesPlace = namesPlace
              Reaches = reaches
              Origins = origins
              Imported = imported
              CaptureGuards = upstreamGuards
              Descriptors = descriptors
              State = state }

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources, dependencies, _ =
                originalSources expansion (Set.singleton issue.Loan) issue carriers issue.Place

            // A shared loan's source inherited from an exclusive capture loan is a reborrow
            // under that capture's authority: the two never conflict with each other, and
            // each still conflicts with every other loan and access (Relations).
            let guardOf source =
                if issue.Kind = SharedLoan then
                    upstreamGuards
                    |> List.filter (fun (guard: LoanIssue, _) ->
                        guard.Kind = ExclusiveLoan
                        && Set.contains guard.Loan dependencies
                        && (carries guard.Place source || carries source guard.Place))
                    |> List.map (fun (guard, _) -> guard.Loan)
                else
                    []

            // An exclusive loan of a view carrier that reborrows an exclusive loan the carrier
            // holds (a BA10 alias of a field payload that stores a write token, FR1 C9) acts
            // under that loan's authority: both are the one exclusive borrow reached through
            // the stored token, so they never conflict with each other, and each still
            // conflicts with every other loan and access.
            let parentsOf source =
                if issue.Kind = ExclusiveLoan && source <> issue.Place then
                    imported
                    |> List.filter (fun (parent: LoanIssue, _) ->
                        parent.Kind = ExclusiveLoan
                        && parent.Loan <> issue.Loan
                        && Set.contains parent.Loan dependencies
                        && (carries parent.Place source || carries source parent.Place))
                    |> List.map (fun (parent, _) -> parent.Loan)
                else
                    []

            for index, source in sources |> List.indexed do
                let parents = parentsOf source

                let issue =
                    if index = 0 then
                        { issue with Place = source }
                    else
                        let loan = LoanId.create state.NextLoan
                        state.NextLoan <- state.NextLoan + 1

                        match origins.IssuedCarriers.TryGetValue issue.Loan with
                        | true, initial -> origins.IssuedCarriers[loan] <- initial
                        | _ -> ()
                        // Expanded sources retain the same carrier occurrences.
                        origins.ForwardedAt
                        |> Seq.filter (fun entry -> fst entry.Key = issue.Loan)
                        |> Seq.map (fun entry -> snd entry.Key, HashSet entry.Value)
                        |> Seq.toList
                        |> List.iter (fun (local, points) -> origins.ForwardedAt[(loan, local)] <- points)

                        for edges in [ origins.EnteredEdges; origins.ForwardedEdges ] do
                            edges
                            |> Seq.filter (fun entry -> fst entry.Key = issue.Loan)
                            |> Seq.map (fun entry -> snd entry.Key, HashSet entry.Value)
                            |> Seq.toList
                            |> List.iter (fun (local, points) -> edges[(loan, local)] <- points)

                        { issue with
                            Loan = loan
                            Place = source }

                for guard in guardOf source @ parents do
                    sameAuthority.Add(guard, issue.Loan)

                issues.Add(issue, ResizeArray carriers)

        for issue, carriers in guards do
            issues.Add(issue, ResizeArray carriers)

        state.NextLoan, state.Problem, state.BackingNotKept

    let private graphEnvironments
        context
        initializers
        (entries: DenseMap<PointId, MirInstruction option * MirValue list>)
        terminators
        =
        let terminatorCall = terminatorCall context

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

        lazy
            (entries
             |> DenseMap.map (fun at (_, roots) ->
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

                 match DenseMap.tryFind at terminators with
                 | Some(Some(MirCallableInvoke(callable, arguments, _, _, _))) ->
                     callable :: arguments |> List.collect capturedEnvironments |> found.AddRange
                 | Some terminator ->
                     terminatorCall terminator
                     |> Option.iter (fun (_, _, _, _, arguments) ->
                         arguments |> List.collect capturedEnvironments |> found.AddRange)
                 | None -> ()

                 found |> Seq.toList))

    let internal graphShapeFor
        (context: BorrowBoundaryFacts)
        (recoveryGraphs: Dictionary<FunctionId, BorrowStoreGraph>)
        (body: MirFunction)
        =
        // The first successful graph for this FunctionId owns all later callback
        // accesses in this root. Check it before demanding another row's products.
        match recoveryGraphs.TryGetValue body.FunctionId with
        | true, graph -> graph
        | _ ->
            let structure = context.StructureFor body
            let shape = structure.Cfg.Graph.Value

            let environments =
                graphEnvironments context structure.Initializers shape.Entries shape.Terminators

            let graph =
                { FunctionBody = body
                  Structure = structure
                  Shape = shape
                  AffineFact = lazy (affineScope context.Calls structure.BlocksById body shape.PointIds)
                  EnvironmentFact = environments
                  PointChanges = Dictionary() }

            recoveryGraphs.Add(body.FunctionId, graph)
            graph

    // Callback graphs preserve the old environments-before-affine evaluation order.
    // The root requests the structural product early and forces affine at its old stage.
    let internal graphFor context recoveryGraphs body =
        let graph = graphShapeFor context recoveryGraphs body
        graph.Environments |> ignore
        graph.Affine |> ignore
        graph

    // Boundary sources are evaluated by the producing terminator. Its success
    // descriptor can be read or stored later without moving that evaluation.
    let internal valueProducerPoint (graph: BorrowStoreGraph) at (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess predecessor
        | MirInvokeFailure predecessor ->
            Map.tryFind predecessor graph.BlocksById
            |> Option.map (fun block -> graph.PointIds[block.Id, block.Instructions.Length])
            |> Option.orElse at
        | _ -> at

    // A value's effects enter after evaluation, separately on each completed
    // edge. Terminal values complete at the authenticated synthetic exit; callback
    // failure and Panic effects cannot feed the success edge.
    let internal valueCompletions (graph: BorrowStoreGraph) at after =
        match after with
        | Some completed -> [ completed ]
        | None ->
            match DenseMap.tryFind at graph.FlowSuccessors with
            | Some successors -> successors
            | None ->
                match graph.Shape.ExitsByPredecessor.Value.TryGetValue at with
                | true, exits -> exits
                | _ -> []

    // P3 and P6 build the same current-contract recovery facts. Mutable caches
    // belong to this function and contract snapshot; only raw CFG products share.
    let internal createFacts
        builtins
        typeParameters
        copyBound
        copy
        (catalog: RelationInferenceCatalog)
        canHoldCallable
        canonicalDisjoint
        scopeBodyCaptures
        boundary
        mutableLocals
        function'
        problem
        : BorrowRecoveryFacts =
        let graphs = Dictionary<FunctionId, BorrowStoreGraph>()
        let graph = graphShapeFor boundary graphs function'

        { Builtins = builtins
          TypeParameters = typeParameters
          CopyBound = copyBound
          Copy = copy
          CanonicalDisjointFunctionId = canonicalDisjoint
          Boundary = boundary
          Function = function'
          Graphs = graphs
          ReachingStores = Dictionary()
          BorrowTypes = catalog.RelationTypes
          AllocationBackedTypes = catalog.AllocationBackedTypes
          CallableTypes = catalog.CallableTypes
          WriteTokenHolderTypes = catalog.WriteTokenHolderTypes
          CanHoldCallable = canHoldCallable
          Blocks = graph.BlocksById
          StoreCounts = graph.StoreCounts
          MutableLocals = mutableLocals
          ScopeBodyCaptures = scopeBodyCaptures
          PointIds = graph.PointIds
          Problem = problem }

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


    // What a point changes: unknown captures (a callable call or invoke), and the roots
    // its values, terminator and captured environments change.
    let private pointChanges (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at =
        let _, roots = graph.Entries[at]

        let unknownCaptures =
            List.exists containsCallableCall roots
            || (DenseMap.tryFind at graph.Terminators
                |> Option.flatten
                |> Option.exists (function
                    | MirCallableInvoke _ -> true
                    // No other terminator invokes a callable value: direct and interface
                    // invokes change what changedRootsAfterTerminator and the captured
                    // environments name.
                    | MirReturn _
                    | MirFail _
                    | MirInvoke _
                    | MirInvokeNoPanic _
                    | MirInvokePanic _
                    | MirInvokeFailurePanic _
                    | MirInterfaceInvokeNoPanic _
                    | MirInterfaceInvoke _
                    | MirInterfaceInvokePanic _
                    | MirInterfaceInvokeFailurePanic _
                    | MirBoxCreate _
                    | MirSystemBoxAllocate _
                    | MirListReserve _
                    | MirSystemListReserve _
                    | MirSmallListAdd _
                    | MirSmallListSet _
                    | MirCheckedBinary _
                    | MirCheckedBinaryFailure _
                    | MirCheckedRefCount _
                    | MirTryResult _
                    | MirPanic
                    | MirTrap
                    | MirGoto _
                    | MirBranch _
                    | MirUnreachable -> false))

        let changed =
            roots
            |> List.collect (changedCallRootsInValue context.Boundary.Calls)
            |> List.append (
                DenseMap.tryFind at graph.Terminators
                |> Option.map (fun terminator ->
                    changedRootsAfterTerminator context.Boundary.Calls terminator
                    @ mutatorChangedRoots terminator)
                |> Option.defaultValue []
            )
            |> List.append (
                graph.Environments[at]
                |> List.collect (changedCapturePlaces context)
                |> List.map _.Root
            )

        struct (unknownCaptures, HashSet changed)

    // Computed once per point of the graph (BorrowStoreGraph.PointChanges): reaching
    // walks ask it for every point they visit.
    let private pointChangesAt (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at =
        match graph.PointChanges.TryGetValue at with
        | true, known -> known
        | _ ->
            let known = pointChanges context graph at
            graph.PointChanges[at] <- known
            known

    let private storeChangedAt (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) local at =
        let struct (unknownCaptures, changed) = pointChangesAt context graph at
        unknownCaptures || changed.Contains local



    let private invokedClosure (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at =
        let isParameter (graph: BorrowStoreGraph) local =
            graph.FunctionBody.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = local)

        let rec literal depth at (value: MirValue) =
            if depth > QueryLimits.defaults.MaxDepth then
                None
            else
                match value.Kind with
                | MirClosedThunk(target, captures, _, _, _) -> Some(target, List.map snd captures)
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> literal (depth + 1) at nested
                | MirLoadLocal source ->
                    let definitions, unknown, incoming, _, exact =
                        MirStoreRecovery.reaching
                            graph.Shape
                            (isParameter graph)
                            (storeChangedAt context graph source)
                            (fun _ _ -> false)
                            at
                            source
                            []

                    match definitions with
                    | [ definedAt, stored, [] ] when exact && not unknown && not incoming ->
                        literal (depth + 1) definedAt stored
                    | _ -> None
                | _ -> None

        let callable =
            match DenseMap.tryFind at graph.Terminators with
            | Some(Some(MirCallableInvoke(callable, _, _, _, _))) -> Some callable
            | _ ->
                let _, roots = graph.Entries[at]

                match roots with
                | [ { Kind = MirCallableCall(callable, _) } ] -> Some callable
                | _ -> None

        callable |> Option.bind (literal 0 at)

    // Whether values of a type hold a write token: the type is one, or a field, case
    // payload or element of it holds one.
    let internal holdsBoundaryWriteToken (boundary: BorrowBoundaryFacts) typeId =
        let typeDefinitions = boundary.Calls.Definitions

        let rec holds visited typeId =
            MirParameterPassing.writeToken typeDefinitions typeId
            || (not (Set.contains typeId visited)
                && (Map.tryFind typeId typeDefinitions
                    |> Option.map (fun definition ->
                        (definition.Fields |> List.map _.Type)
                        @ (definition.Cases |> List.collect (fun case -> case.Fields |> List.map _.Type)))
                    |> Option.orElse (
                        Map.tryFind typeId boundary.FixedArrays
                        |> Option.map (fun array -> [ array.ElementTypeId ])
                    )
                    |> Option.defaultValue []
                    |> List.exists (holds (Set.add typeId visited))))

        holds Set.empty typeId

    // Whether a body registers a deferred action that captures a local by `change`
    // (BorrowAffine.deferredChangedRoots). The action writes when the cleanup runs, after the
    // stores the body's store recovery shows, so those stores are not the body's last word.
    let private defersChange (graph: BorrowStoreGraph) =
        graph.Entries
        |> DenseMap.toSeq
        |> Seq.exists (fun (_, (instruction, _)) ->
            instruction
            |> Option.exists (fun instruction -> not (deferredChangedRoots instruction).IsEmpty))

    /// The locals a point changes in place through an effect the body does not model store by
    /// store: a call's Change argument or receiver, a mutator terminator, and the Change
    /// captures of an environment passed to a call. A directly invoked closure literal's
    /// Change captures are left out only when its body makes no opaque change at all
    /// (bodyChangesCaptures): then callbackReplaces and callbackStoredCaptures follow its
    /// body's stores exactly. Otherwise they are changed here, as a passed environment's are.
    let rec private opaqueRoots (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) visiting at =
        let _, roots = graph.Entries[at]
        let direct = invokedClosure context graph at

        let exempt environment =
            Some environment = direct
            && not (bodyChangesCaptures context visiting environment)

        (roots |> List.collect (changedCallRootsInValue context.Boundary.Calls))
        @ (DenseMap.tryFind at graph.Terminators
           |> Option.map (fun terminator ->
               changedRootsAfterTerminator context.Boundary.Calls terminator
               @ mutatorChangedRoots terminator)
           |> Option.defaultValue [])
        @ (graph.Environments[at]
           |> List.filter (exempt >> not)
           |> List.collect (changedCapturePlaces context)
           |> List.map _.Root)
        |> List.distinct

    // Whether a closure body may change its captures where its stores do not show it. Its
    // stores are exact only when no point of the body changes any root opaquely (opaqueRoots,
    // through nested closures: a body local changed opaquely may be stored back into a
    // capture), registers no deferred action with a Change capture (deferredChangedRoots: it
    // writes after the stores the body shows) and passes no write token to a call (the token
    // may view a capture). A body that cannot be read, or a recursive literal chain, counts
    // as a change.
    and private bodyChangesCaptures (context: BorrowRecoveryFacts) visiting (target, captures: MirValue list) =
        if Set.contains target visiting then
            true
        else
            match context.Boundary.Calls.BodyAt target with
            | Some callee when captures.Length <= callee.Parameters.Length ->
                let calleeGraph = graphFor context.Boundary context.Graphs callee
                let visiting = Set.add target visiting

                let passesToken (value: MirValue) =
                    let pending = Stack<MirValue>([ value ])
                    let mutable found = false

                    while pending.Count > 0 && not found do
                        let current = pending.Pop()

                        match BorrowForms.passing current with
                        | ValuePassing.PassedArgument(value = nested) ->
                            if holdsBoundaryWriteToken context.Boundary nested.Type then
                                found <- true
                        | ValuePassing.NoPassingForm -> ()

                        MirValue.children current |> List.iter pending.Push

                    found

                defersChange calleeGraph
                || calleeGraph.Entries
                   |> DenseMap.toSeq
                   |> Seq.exists (fun (point, (_, values)) ->
                       not (opaqueRoots context calleeGraph visiting point).IsEmpty
                       || values |> List.exists passesToken)
            | Some _
            | None -> true

    let internal opaqueChangedRootsAt (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at =
        opaqueRoots context graph Set.empty at

    // A directly invoked literal can replace a captured descriptor. Prove the
    // selected store on every normal callee exit and apply it only after success;
    // unknown callbacks, helpers, failure and Panic edges retain the old ceiling, and so
    // does a body that defers a change (defersChange: the deferred write follows the
    // stores its exits show).
    let private callbackReplaces (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) local selection at next =
        let isParameter (graph: BorrowStoreGraph) local =
            graph.FunctionBody.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = local)

        let success =
            match DenseMap.tryFind at graph.Terminators with
            | Some(Some(MirCallableInvoke(_, _, success, _, _))) -> graph.PointIds[success, 0] = next
            | _ -> true

        success
        && (invokedClosure context graph at
            |> Option.exists (fun (target, captures) ->
                match context.Boundary.Calls.BodyAt target with
                | Some callee when captures.Length <= callee.Parameters.Length ->
                    let calleeGraph = graphFor context.Boundary context.Graphs callee

                    let normalExits =
                        callee.Blocks
                        |> List.choose (fun block ->
                            match block.Terminator with
                            | Some(MirReturn _) -> Some calleeGraph.PointIds[block.Id, block.Instructions.Length + 1]
                            | _ -> None)

                    not normalExits.IsEmpty
                    && not (defersChange calleeGraph)
                    && List.zip (List.take captures.Length callee.Parameters) captures
                       |> List.exists (fun (parameter, capture) ->
                           match capture.Kind, place context.Boundary.Calls.Definitions [] capture with
                           | MirPass(_, Change, _, _, _), Some destination when
                               destination.Root = local && startsWith destination.Projections selection
                               ->
                               let selected = List.skip destination.Projections.Length selection

                               normalExits
                               |> List.forall (fun exit ->
                                   let definitions, unknown, incoming, mutations, exact =
                                       MirStoreRecovery.reaching
                                           calleeGraph.Shape
                                           (isParameter calleeGraph)
                                           (storeChangedAt context calleeGraph parameter.LocalId)
                                           (fun _ _ -> false)
                                           exit
                                           parameter.LocalId
                                           selected

                                   exact
                                   && not unknown
                                   && not incoming
                                   && mutations.IsEmpty
                                   && not definitions.IsEmpty
                                   && definitions |> List.forall (fun (_, _, path) -> startsWith path selected))
                           | _ -> false)
                | _ -> false))

    // Completion classifies only the directly invoked environment. A helper
    // may catch another supplied callback's Fail and still return normally.
    let private callbackExits context (graph: BorrowStoreGraph) at completed (callee: BorrowStoreGraph) captures =
        let direct =
            invokedClosure context graph at
            |> Option.exists (fun (target, actual) -> target = callee.FunctionBody.FunctionId && actual = captures)

        let outcome =
            if not direct then
                None
            else
                match completed, DenseMap.tryFind at graph.Terminators with
                | Some completed, Some(Some(MirCallableInvoke(_, _, success, failure, panic))) ->
                    if graph.PointIds[success, 0] = completed then
                        Some 0
                    elif failure |> Option.exists (fun block -> graph.PointIds[block, 0] = completed) then
                        Some 1
                    elif panic |> Option.exists (fun block -> graph.PointIds[block, 0] = completed) then
                        Some 2
                    else
                        None
                | Some _, _ -> Some 0
                | _ -> None

        match outcome with
        | None -> callee.Exits
        | Some outcome ->
            callee.FunctionBody.Blocks
            |> List.choose (fun block ->
                let matches =
                    match block.Terminator with
                    | Some(MirReturn _) -> outcome = 0
                    | Some(MirFail _) -> outcome = 1
                    | Some MirPanic -> outcome = 2
                    | _ -> false

                if matches then
                    Some callee.PointIds[block.Id, block.Instructions.Length + 1]
                else
                    None)

    let private isParameterOf (graph: BorrowStoreGraph) local =
        graph.FunctionBody.Parameters
        |> List.exists (fun parameter -> parameter.LocalId = local)

    // A carrier's entries add mutation points (`supplemental`) to the local's own changes.
    let private reachingChangedAt context graph (supplemental: Set<PointId>) local =
        if supplemental.IsEmpty then
            storeChangedAt context graph local
        else
            fun point -> supplemental.Contains point || storeChangedAt context graph local point

    // One memo serves every reaching variant: the walk is a pure function of the graph,
    // the point, the local, the selection, whether moves are followed and the extra
    // mutation points (`supplemental`) a carrier's entries add.
    let private reachingVariant
        (context: BorrowRecoveryFacts)
        (graph: BorrowStoreGraph)
        followMoves
        (supplemental: Set<PointId>)
        at
        local
        selection
        =
        let reachingStores = context.ReachingStores

        let key =
            graph.FunctionBody.FunctionId, at, local, selection, followMoves, supplemental

        match reachingStores.TryGetValue key with
        | true, result -> result
        | _ ->
            let isParameter = isParameterOf graph
            let changedAt = reachingChangedAt context graph supplemental local

            let reaching =
                if followMoves then
                    MirStoreRecovery.reachingThroughMoves
                else
                    MirStoreRecovery.reaching

            let result =
                reaching
                    graph.Shape
                    isParameter
                    changedAt
                    (callbackReplaces context graph local selection)
                    at
                    local
                    selection

            reachingStores.Add(key, result)
            result

    let internal storesReaching (context: BorrowRecoveryFacts) (graph: BorrowStoreGraph) at local selection =
        reachingVariant context graph false Set.empty at local selection


    // The reaching stores of a place read through the local's moves: the value its
    // descriptor held before a retiring transfer (FR1 B3, an unknown reaching definition).
    let internal storesReachingThroughMoves
        (context: BorrowRecoveryFacts)
        (graph: BorrowStoreGraph)
        at
        local
        selection
        =
        reachingVariant context graph true Set.empty at local selection

    // Retained calls and indirect writes are mutation occurrences of the same
    // carrier, even when they have no physical definition of its descriptor.
    let private entriesSupplemental (graph: BorrowStoreGraph) entered local =
        entered
        |> List.filter (fun point ->
            let instruction, _ = graph.Entries[point]

            match instruction |> Option.bind MirInstruction.wholeDefinition with
            | Some(target, _) when target = local -> false
            | _ ->
                match instruction |> Option.bind MirInstruction.fieldStore with
                | Some(target, path, _) when target = local && not path.IsEmpty -> false
                | _ -> true)
        |> Set.ofList

    let internal storesReachingWithEntries recovery (graph: BorrowStoreGraph) entered at local selection =
        let supplemental = entriesSupplemental graph entered local

        reachingVariant recovery graph false supplemental at local selection

    // storesReachingWithEntries read through the local's moves (reachingVariant with moves
    // followed): a local consumed by a Take pass before `at` (`slot = First(take vs)`) still
    // holds, for a value derived from that pass, what reached it before the move.
    let internal storesReachingWithEntriesThroughMoves recovery (graph: BorrowStoreGraph) entered at local selection =
        let supplemental = entriesSupplemental graph entered local

        reachingVariant recovery graph true supplemental at local selection

    // The same reaching question asked at several points at once (PERF-IDENTITY-001
    // T4.11(d)): one walk from every start, whose stores and mutations are the union of
    // storesReachingWithEntries' at each start. Uncached: its caller asks once per store.
    let internal storesReachingAnyWithEntries recovery (graph: BorrowStoreGraph) entered starts local selection =
        let supplemental = entriesSupplemental graph entered local

        MirStoreRecovery.reachingFrom
            graph.Shape
            (isParameterOf graph)
            (reachingChangedAt recovery graph supplemental local)
            (callbackReplaces recovery graph local selection)
            starts
            local
            selection

    // A carrier forwards only definitions that reach this use. Unknown mutations
    // can rearrange its fields; a proven whole overwrite cuts its old provenance.
    let internal carrierReaches
        (recovery: BorrowRecoveryFacts)
        (origins: BorrowCarrierOrigins)
        (issue: LoanIssue)
        (source: Place)
        at
        =
        let key = issue.Loan, source.Root

        let enteredEdges =
            [ origins.EnteredEdges; origins.ForwardedEdges ]
            |> List.collect (fun edges ->
                match edges.TryGetValue key with
                | true, points -> List.ofSeq points
                | _ -> [])

        let entered =
            (Map.tryFind issue.Point origins.StoreAt
             |> Option.defaultValue []
             |> List.choose (fun (store, local) ->
                 if local = source.Root && not (origins.EnteredEdges.ContainsKey key) then
                     Some store
                 else
                     None))
            @ (match origins.ForwardedAt.TryGetValue key with
               | true, stores -> List.ofSeq stores
               | _ -> [])

        match entered with
        | [] when enteredEdges.IsEmpty -> true
        | _ ->
            let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

            let reaching at selection =
                storesReachingWithEntries recovery graph entered at source.Root selection

            MirStoreRecovery.originReaches
                reaching
                (fun point -> List.contains point entered)
                (fun point completed -> List.contains (point, completed) enteredEdges)
                at
                source.Projections

    let private chargeOwnerPaths (recoveryProblem: BorrowRecoveryProblem) (state: BorrowOwnerPathState) amount =
        state.Work <- state.Work + amount

        if state.Work > QueryLimits.defaults.MaxMirWork then
            RecoveryProblem.set recoveryProblem
            <| Some "MIR061 stable owner paths exceed the bounded work limit"

            state.Cutoff <- true

        not state.Cutoff


    // The paths from a value of `typeId` to the owned arrays it holds (the stable owners an
    // access of it reaches). A case payload that stays inside its own storage-recursive
    // component is not followed (RS1, RECURSIVE-STORAGE-001 Step 5). A source below such a
    // payload entered the structure in a value that held it on a path of fields and Box,
    // Shared or opaque payloads: an array is moved into a field, and a holder reaches a case
    // payload only by being moved into that case, which accesses its sources on that path
    // (addStableOwnerAccesses), so a live loan of the source already met that move. What
    // remains is acyclic (StableOwnerGraph), so each type's paths are computed once per body:
    // a dense component costs its edges, not its simple paths. A cycle met anyway fails
    // closed.
    let internal stableOwnerPaths
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (owners: StableOwnerGraph)
        (recoveryProblem: BorrowRecoveryProblem)
        (state: BorrowOwnerPathState)
        typeId
        =
        let chargeOwnerPaths = chargeOwnerPaths recoveryProblem state
        let open' = HashSet<TypeId>()

        let fail problem =
            RecoveryProblem.set recoveryProblem <| Some problem
            state.Cutoff <- true
            []

        let rec paths depth typeId =
            match state.Paths.TryGetValue typeId with
            | true, known -> known
            | _ when not (chargeOwnerPaths 1) || depth > QueryLimits.defaults.MaxDepth ->
                fail "MIR061 stable owner paths exceed the bounded work limit"
            | _ when not (owners.Types.Contains typeId) -> []
            | _ when not (open'.Add typeId) -> fail "MIR061 stable owner paths meet a cycle outside a case payload"
            | _ ->
                let found =
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirOwnedArray _ } -> [ [] ]
                    | Some { Kind = MirOpaque payload }
                    | Some { Kind = MirShared payload }
                    | Some { Kind = MirBox payload } -> paths (depth + 1) payload
                    | Some definition ->
                        // A struct holds an owner in a field, a union in a case payload (WC-13).
                        let found = ResizeArray<PlaceProjection list>()

                        let mutable members =
                            (definition.Fields
                             |> List.map (fun field -> FieldProjection field.FieldId, field.Type))
                            @ (definition.Cases
                               |> List.collect (fun case ->
                                   case.Fields
                                   |> List.filter (fun field ->
                                       not (StableOwnerGraph.onCycle owners typeId field.Type))
                                   |> List.map (fun field ->
                                       CaseFieldProjection(case.CaseId, field.FieldId), field.Type)))

                        while not state.Cutoff && not members.IsEmpty do
                            let projection, memberType = members.Head
                            members <- members.Tail
                            let mutable nested = paths (depth + 1) memberType

                            while not state.Cutoff && not nested.IsEmpty do
                                let path = nested.Head
                                nested <- nested.Tail

                                if chargeOwnerPaths (1 + path.Length) then
                                    found.Add(projection :: path)

                        found |> Seq.toList
                    | None -> []

                open'.Remove typeId |> ignore

                if state.Cutoff then
                    []
                else
                    state.Paths[typeId] <- found
                    found

        paths 0 typeId


    // Whether this static evaluation point can execute again before its consumer.
    // Allocation identity and callback descriptor stability share this CFG proof.
    let private pointRepeats
        (recoveryProblem: BorrowRecoveryProblem)
        (repeatedAllocations: Dictionary<PointId, bool>)
        (graph: BorrowStoreGraph)
        producer
        =
        match repeatedAllocations.TryGetValue producer with
        | true, repeated -> repeated
        | _ ->
            let pending =
                Queue<PointId>(DenseMap.tryFind producer graph.Predecessors |> Option.defaultValue [])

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
                        DenseMap.tryFind current graph.Predecessors
                        |> Option.defaultValue []
                        |> List.iter pending.Enqueue

            repeatedAllocations[producer] <- repeated
            repeated


    // Whether every repetition of `producer` first passes the declaration or the lexical
    // storage end (MirStorageDead) of `owner`, the stable owner local the allocation
    // resolves to: a storage `let` or statement temporary in a loop body is a fresh local
    // on each iteration, so its allocation has one stable identity per iteration. A loan of
    // it reaching the next iteration conflicts with that local's re-initialization, as a
    // nested `let` outside a loop does at its scope end (EDGE-RECLAIM-001, BP-NESTED-STORAGE).
    let private retiredBeforeRepeat (recoveryProblem: BorrowRecoveryProblem) (graph: BorrowStoreGraph) producer owner =
        let ends point =
            match DenseMap.tryFind point graph.Entries with
            | Some(Some instruction, _) ->
                MirInstruction.storageEnd instruction = Some owner
                || (MirInstruction.declaration instruction
                    |> Option.exists (fun (local, _, _) -> local = owner))
            | _ -> false

        let pending =
            Queue<PointId>(DenseMap.tryFind producer graph.Predecessors |> Option.defaultValue [])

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
                elif not (ends current) && visited.Add current then
                    DenseMap.tryFind current graph.Predecessors
                    |> Option.defaultValue []
                    |> List.iter pending.Enqueue

        not repeated

    // A type with its Box layers removed: selections do not project them.
    let rec internal unboxedType (typeDefinitions: Map<TypeId, MirTypeDefinition>) typeId =
        match Map.tryFind typeId typeDefinitions with
        | Some { Kind = MirBox payload } -> unboxedType typeDefinitions payload
        | _ -> typeId

    // The type at a selection with Box payloads transparent, as the recovery's selections
    // are (a Box adds no place projection).
    let rec internal payloadTypeAt
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        (projections: PlaceProjection list)
        =
        match Map.tryFind typeId typeDefinitions, projections with
        | Some { Kind = MirBox payload }, _ :: _ -> payloadTypeAt typeDefinitions fixedArrays payload projections
        | _, [] -> Some typeId
        | _, projection :: rest ->
            typeAtPlace typeDefinitions fixedArrays typeId [ projection ]
            |> Option.bind (fun next -> payloadTypeAt typeDefinitions fixedArrays next rest)

    // A definition cycle through a recursive type (a loop that follows `cursor = node.Next`)
    // comes back to a load already on the walk with its selection extended by the cycle's
    // path, again on every turn, so the walk would not end. Such an extension leads from the
    // local's type back to that type, which only storage recursion allows (RS1, the walker
    // audit of RECURSIVE-STORAGE-001 Step 5); a non-recursive revisit with a longer selection
    // ends by itself and is not one. At the cut, recoverLoadedLocal recovers the local's
    // whole value once, so every loan it can carry stays (FR1 B2), and stableOwnerSources
    // leaves the path unresolved, which its consumers (an owner access, an argument window)
    // read as reaching every array a stable backing move put into an owner (fail-closed).
    let private growthCycle
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (visiting: Set<PointId * LocalId * PlaceProjection list>)
        at
        local
        localType
        (selection: PlaceProjection list)
        =
        visiting
        |> Set.exists (fun (point, root, visited) ->
            point = at
            && root = local
            && selection.Length > visited.Length
            && List.skip (selection.Length - visited.Length) selection = visited
            && payloadTypeAt
                typeDefinitions
                fixedArrays
                localType
                (List.take (selection.Length - visited.Length) selection) = Some localType)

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
        let graphFor = graphFor context.Boundary context.Graphs
        let recoveryProblem = context.Problem
        // A stable owner's storage survives its moves; its reaching value is read
        // through retiring transfers of the descriptor (the moved owner keeps it).
        let storesReaching (graph: BorrowStoreGraph) at local selection =
            MirStoreRecovery.reachingThroughMoves
                graph.Shape
                (fun local ->
                    graph.FunctionBody.Parameters
                    |> List.exists (fun parameter -> parameter.LocalId = local))
                (storeChangedAt context graph local)
                (callbackReplaces context graph local selection)
                at
                local
                selection

        let blocks = context.Blocks
        let typeDefinitions = context.Boundary.Calls.Definitions
        let point block index = context.PointIds[(block, index)]
        let allocationRepeats = pointRepeats recoveryProblem repeatedAllocations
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
                | MirLoadLocal local when
                    not (Set.contains (at, local, selection) visiting)
                    && not (
                        growthCycle typeDefinitions context.Boundary.FixedArrays visiting at local value.Type selection
                    )
                    ->
                    resolveLoad visiting at selection local
                | MirInvokeSuccess predecessor -> resolveAllocation visiting fallback selection value predecessor
                | MirUnary(MirSharedRetain, operand) -> resolve visiting at fallback selection operand
                // A value the body cannot see into (a call result, an operation) owns
                // nothing this body moved in (such a move was an argument's own Take): the
                // local it is stored in is its stable owner, as for an allocation (WC-13).
                | MirLoadLocal _ -> None
                | _ -> fallback |> Option.map List.singleton

        // A load of `local` on `selection` at `at`: the union of what each reaching
        // definition's initializer resolves to on the rest of the path, plus the load itself
        // when the value the local holds at function entry reaches it (a parameter).
        and resolveLoad visiting at selection local =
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

        // An allocation's result is stable backing when it is allocated once and stored
        // into one immutable local; a boxed or retained value resolves its payload.
        and resolveAllocation visiting fallback selection (value: MirValue) predecessor =
            match Map.tryFind predecessor blocks with
            | Some block ->
                match Map.tryFind value.Type typeDefinitions, block.Terminator with
                | Some { Kind = MirOwnedArray _ }, Some(MirBoxCreate _)
                | Some { Kind = MirOwnedArray _ }, Some(MirSystemBoxAllocate _) when selection.IsEmpty ->
                    let producer = point predecessor block.Instructions.Length

                    if
                        allocationRepeats graph producer
                        && not (
                            fallback
                            |> Option.exists (fun source ->
                                retiredBeforeRepeat recoveryProblem graph producer source.Root)
                        )
                    then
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

    /// How a derived write's inputs reach the written storage (derivedWriteSites): a store
    /// writes exactly its incoming value there; a call or closure that receives the token may
    /// store anything it derives from its other inputs, a borrow of one of them included; a
    /// retaining call on the storage itself (a container mutator, or a call whose contract
    /// retains an argument into it, BorrowCalls.retainingCalls) keeps exactly its retained
    /// argument there (soundness defect #13, CO-R85).
    type private DerivedWriteInputs =
        | StoredValue
        | RetainedValue
        | OperationInputs

    /// The derived-write joins of one query (recoverDerivedWrites, BP-R238), shared by every
    /// nested recovery of that query, keyed by the body, the local and the fallback a join was
    /// recovered for: each join's origins, and the pass that computed them; the joins being
    /// computed, with whether a nested recovery met each again meanwhile; the current pass,
    /// and whether a join of it grew.
    type private DerivedWriteJoins =
        { Joined:
            Dictionary<
                FunctionId * LocalId * (MirValue * PlaceProjection list * PlaceProjection list) option,
                ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin> *
                HashSet<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin> *
                int
             >
          Computing:
              Dictionary<FunctionId * LocalId * (MirValue * PlaceProjection list * PlaceProjection list) option, bool>
          // The body scan of each (body, local), at most once per query; beside each input,
          // the write-token site that may store it there, when one does (diagnostics only).
          Inputs: Dictionary<FunctionId * LocalId, (PointId * MirValue * (PointId * LocalId) option) list>
          // Diagnostics only (C9 bp-r211): for each joined origin, the first write-token
          // site whose input contributed it. Written beside the walk, never read by it:
          // no step, work charge or origin depends on it.
          OriginSites:
              Dictionary<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin, PointId * LocalId>
          // How many recoveries of the query are running, one inside another.
          mutable Depth: int
          mutable Pass: int
          mutable Grew: bool }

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
          // Whether the backing recovery follows a compiler-known view into its operand
          // (BP-R179): only for a root that holds no view. Its holder can have moved an owner
          // out of the viewed storage; a view root's own loans already keep that storage.
          FollowsViewedBacking: bool
          // Boundary interpretation needs the complete producer, rather than
          // separately collecting that producer's loan and backing operands.
          ProducersOnly: bool
          ActiveFunctions: Set<FunctionId>
          Work: int ref
          Graph: BorrowStoreGraph
          ReadPoint: PointId option
          Pending: Stack<RecoveryStep>
          // Diagnostics only (C9 bp-r211): each pending step's contributing write-token
          // site, in lockstep with Pending, and the site of the step being taken. A step
          // inherits the site of the input it descends from; the walk never reads either.
          PendingSites: Stack<(PointId * LocalId) option>
          mutable StepSite: (PointId * LocalId) option
          Found: ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>
          ElementStorageCache: Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>
          mutable ElementDepth: int
          // The loads whose whole value a growth-cycle cut already recovered (FR1 B2),
          // shared with that nested recovery so a cycle it meets again stops.
          Flattened: HashSet<FunctionId * PointId * LocalId>
          // The loads this recovery already expanded into their reaching definitions,
          // with the carrier, selection and fallback they were expanded for.
          Expanded:
              HashSet<
                  PointId *
                  LocalId *
                  PlaceProjection list *
                  PlaceProjection list *
                  (MirValue * PlaceProjection list * PlaceProjection list) option
               >
          // The locals whose writes through derived tokens this recovery already followed
          // (recoverDerivedWrites), each with the fallback it was followed for: once per local
          // and fallback, so the walk is finite by construction and every fallback a local's
          // join is met with lands its origins, whichever is met first (C4b: one landing per
          // entry, independent of join order).
          DerivedWrites: HashSet<LocalId * (MirValue * PlaceProjection list * PlaceProjection list) option>
          // The writes the body makes into each parameter's elements (parameterElementWrites).
          ParameterElementWrites:
              Dictionary<LocalId, (PointId * DerivedWriteInputs * MirValue list * MirValue option) list option>
          // The element-write joins of parameter storages this recovery already pushed
          // (recoverPayloadRead, C4b): once per storage root, exempt write, carrier and fallback.
          ElementWriteJoins:
              HashSet<
                  LocalId *
                  (PointId * MirValue list) option *
                  PlaceProjection list *
                  (MirValue * PlaceProjection list * PlaceProjection list) option
               >
          // The query's derived-write joins, shared with every nested recovery (BP-R238), so
          // each join's body scan and walk run once per query, not once per nesting level.
          DerivedJoins: DerivedWriteJoins
          // The join origins this recovery already received (recoverDerivedWrites' replay), so
          // joins that share origins land each once.
          Replayed: HashSet<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin> }

    // Pushes one pending step with its contributing write-token site (diagnostics only,
    // in lockstep so the walk's steps and work are exactly what Pending.Push took).
    let private pushStep (recovery: BorrowValueRecovery) site step =
        recovery.Pending.Push step
        recovery.PendingSites.Push site

    let private elementType
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        =
        match Map.tryFind typeId typeDefinitions with
        | Some { Kind = MirRawPointer(_, payload) }
        | Some { Kind = MirView payload }
        | Some { Kind = MirMutView payload }
        | Some { Kind = MirSpan payload }
        | Some { Kind = MirMutableSpan payload }
        | Some { Kind = MirOwnedArray payload }
        | Some { Kind = MirList payload } -> Some payload
        | _ -> Map.tryFind typeId fixedArrays |> Option.map _.ElementTypeId

    // The call a value's result comes from: an invocation's terminator or a direct call.
    // Decision FR1: an invoke's failure payload comes from the same call, read through the
    // callee's failure facts (result-shaped) when it states any; with none the payload has
    // no call reading, as before FR1 (BorrowCalls.resolvedCall reads it the same way).
    let private resultCall boundary (graph: BorrowStoreGraph) (value: MirValue) =
        match value.Kind with
        | MirInvokeSuccess predecessor ->
            Map.tryFind predecessor graph.BlocksById
            |> Option.bind (fun block ->
                terminatorCall boundary block.Terminator
                |> Option.orElse (BorrowCalls.terminatorOwnerBacking boundary block.Terminator))
        | MirInvokeFailure predecessor ->
            Map.tryFind predecessor graph.BlocksById
            |> Option.bind (fun block -> terminatorCall boundary block.Terminator)
            |> Option.bind (fun (signature, _, relations, access, arguments) ->
                let failure = RelationDescriptor.failure relations

                if (RelationDescriptor.relations failure).IsEmpty then
                    None
                else
                    Some(signature, value.Type, failure, access, arguments))
        | _ -> directCall boundary value

    // The arguments a borrowing call's result borrows, in the graph it is evaluated in;
    // None for any other value (resultBorrowSources).
    let private borrowedArguments boundary graph value =
        resultCall boundary graph value
        |> Option.map resultBorrowSources
        |> Option.filter (List.isEmpty >> not)

    // The arguments a borrowing call's result, or a projection of it (`Pk(a.AsSpan()).X`),
    // borrows: a projection keeps what the result lends at the paths its field selection
    // overlaps, as a store of that projection does (projectedResultBorrowSources, BP-R265,
    // BP-R271). None for any other value.
    let private projectedBorrowedArguments (boundary: BorrowBoundaryFacts) graph value =
        match borrowedArguments boundary graph value with
        | Some arguments -> Some arguments
        | None ->
            match MirFacts.projectionChain value with
            | _, [] -> None
            | root, fields ->
                resultCall boundary graph root
                |> Option.map (fun ((_, resultType, _, _, _) as call) ->
                    projectedResultBorrowSources
                        boundary.Calls.Definitions
                        resultType
                        (fields |> List.map FieldProjection)
                        call
                    |> List.map snd)
                |> Option.filter (List.isEmpty >> not)

    // FR-04: whether a mutation of a local only advances it as a span iterator: every read of
    // the local in that entry's roots is the operand of a span Next, which moves the iterator in
    // place and never changes what it iterates (any other use, a Change pass, could re-point it).
    let private advancesOnly (graph: BorrowStoreGraph) local mutation =
        let load (value: MirValue) = value.Kind = MirLoadLocal local

        let advance (value: MirValue) =
            match MirValue.children value with
            | [ operand ] when load operand ->
                value.Kind = MirUnary(MirSpanNext, operand)
                || value.Kind = MirUnary(MirMutableSpanNext, operand)
            | _ -> false

        let add (other, next) (other', next') = other + other', next + next'

        let rec reads (value: MirValue) =
            if advance value then
                0, 1
            elif load value then
                1, 0
            else
                MirValue.children value |> List.map reads |> List.fold add (0, 0)

        let _, roots = graph.Entries[mutation]
        let other, next = roots |> List.map reads |> List.fold add (0, 0)
        other = 0 && next > 0

    // Whether a value of `typeId` may own storage that holds a value of `target` (BP-R238): its
    // own storage (fields, cases, tuple items, fixed-array elements) and the storage its owners
    // own (Box, List, OwnedArray, SmallList, Shared, Atomic payloads). A view, a span, a weak
    // reference, a callable, an opaque or erased type, a raw pointer and a type parameter of
    // the body may (fail closed), and so does every type when the target is not a defined,
    // concrete owner type: a scalar target can be reached by reinterpreting any storage.
    //
    // With `throughViews`, a view, span or weak reference reaches what its referent may own
    // (whether a value of the type can name storage holding the target at all), instead of
    // answering that it may.
    let private mayOwnTypeWith
        throughViews
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (typeParameters: Set<TypeId>)
        (opaqueType: TypeId -> bool)
        target
        typeId
        =
        let concreteTarget =
            not (Set.contains target typeParameters)
            && (Map.tryFind target typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirStruct
                    | MirEnum
                    | MirUnion
                    | MirTuple _
                    | MirBox _
                    | MirList _
                    | MirOwnedArray _ -> true
                    | _ -> false))

        let rec owns visiting typeId =
            typeId = target
            || (not (Set.contains typeId visiting)
                && (let visiting = Set.add typeId visiting

                    if Set.contains typeId typeParameters || opaqueType typeId then
                        true
                    else
                        match Map.tryFind typeId typeDefinitions with
                        | Some definition ->
                            match definition.Kind with
                            | MirView payload
                            | MirMutView payload
                            | MirSpan payload
                            | MirMutableSpan payload
                            | MirWeak payload when throughViews -> owns visiting payload
                            | MirViewStruct when throughViews ->
                                definition.Fields |> List.exists (_.Type >> owns visiting)
                            | MirViewStruct
                            | MirView _
                            | MirMutView _
                            | MirSpan _
                            | MirMutableSpan _
                            | MirWeak _
                            | MirCallable _
                            | MirOpaque _
                            | MirErasedInterface _
                            | MirRawPointer _
                            | MirCFunctionPointer _ -> true
                            | MirBox payload
                            | MirList payload
                            | MirShared payload
                            | MirAtomic payload
                            | MirOwnedArray payload
                            | MirSmallList(payload, _, _)
                            | MirSmallListIterator payload -> owns visiting payload
                            | MirTuple items -> items |> List.exists (owns visiting)
                            | MirFailureSet members ->
                                members |> List.exists (owns visiting)
                                || definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                   |> List.exists (_.Type >> owns visiting)
                            | MirStruct
                            | MirEnum
                            | MirFlagsEnum
                            | MirUnion ->
                                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                                |> List.exists (_.Type >> owns visiting)
                        | None ->
                            Map.tryFind typeId fixedArrays
                            |> Option.exists (fun array -> owns visiting array.ElementTypeId)))

        not concreteTarget || owns Set.empty typeId

    let private mayOwnType typeDefinitions fixedArrays typeParameters opaqueType target typeId =
        mayOwnTypeWith false typeDefinitions fixedArrays typeParameters opaqueType target typeId

    // Whether a type holds, anywhere a value of it can reach (through owners and views), a raw
    // or C function pointer, a callable, an opaque or erased value, or a type parameter: a
    // value of it may name any storage under any type (BP-R238c).
    let private mayHoldUnknownReference
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (typeParameters: Set<TypeId>)
        (opaqueType: TypeId -> bool)
        typeId
        =
        let rec holds visiting typeId =
            not (Set.contains typeId visiting)
            && (let visiting = Set.add typeId visiting

                Set.contains typeId typeParameters
                || opaqueType typeId
                || match Map.tryFind typeId typeDefinitions with
                   | Some definition ->
                       match definition.Kind with
                       | MirRawPointer _
                       | MirCFunctionPointer _
                       | MirCallable _
                       | MirOpaque _
                       | MirErasedInterface _ -> true
                       | MirBox payload
                       | MirList payload
                       | MirShared payload
                       | MirAtomic payload
                       | MirOwnedArray payload
                       | MirSmallList(payload, _, _)
                       | MirSmallListIterator payload
                       | MirView payload
                       | MirMutView payload
                       | MirSpan payload
                       | MirMutableSpan payload
                       | MirWeak payload -> holds visiting payload
                       | MirTuple items -> items |> List.exists (holds visiting)
                       | MirFailureSet members ->
                           members |> List.exists (holds visiting)
                           || definition.Fields @ (definition.Cases |> List.collect _.Fields)
                              |> List.exists (_.Type >> holds visiting)
                       | MirViewStruct
                       | MirStruct
                       | MirEnum
                       | MirFlagsEnum
                       | MirUnion ->
                           definition.Fields @ (definition.Cases |> List.collect _.Fields)
                           |> List.exists (_.Type >> holds visiting)
                   | None ->
                       Map.tryFind typeId fixedArrays
                       |> Option.exists (fun array -> holds visiting array.ElementTypeId))

        holds Set.empty typeId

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

                // A span iterator's own Next calls advance it in place (FR-04); any other
                // mutation leaves the storage unresolved.
                if
                    unknown
                    || incoming
                    || not (
                        mutations
                        |> List.forall (fun (mutation, _, _) -> advancesOnly graph local mutation)
                    )
                then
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
        | MirTransfer(_, _, nested)
        | MirCasePayload(nested, _, _, _)
        | MirUnary((MirPointerNullable | MirAssumeNonNull | MirPointerReinterpret | MirSpanAsPointer | MirMutableSpanAsPointer),
                   nested) -> elementStorage visiting at nested
        | MirBinary(nested, MirPointerOffset, _) -> elementStorage visiting at nested
        | MirInvokeSuccess _ ->
            checkedPredecessorValue graph.BlocksById value
            |> Option.bind (elementStorage visiting at)
        | MirBinary(storage, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) ->
            if Map.containsKey storage.Type fixedArrays then
                Some [ storage, at ]
            else
                elementStorage visiting at storage
        // A span or list element token reaches its operand's element storage (T2.12c: a Replace
        // through `span.GetMutChecked(i)` moves the old element out of that storage).
        | MirBinary(storage, (MirSpanGetChecked | MirMutableSpanGetChecked | MirMutableSpanGetMutChecked), _) ->
            elementStorage visiting at storage
        | MirBinary(storage, MirListGetChecked, _) -> Some [ storage, at ]
        // FR-04: a span iterator's item views an element of the iterated span's storage; the
        // iterator itself keeps that storage (Next only advances it). An iterator over a span
        // parameter that is never re-stored iterates the caller's storage, which that parameter
        // names: its element reads keep the parameter's carried dependencies (recoverPayloadRead).
        | MirUnary((MirSpanIter | MirMutableSpanIter), ({ Kind = MirLoadLocal source } as span)) when
            graph.FunctionBody.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = source)
            && Map.tryFind source graph.StoreCounts |> Option.forall ((=) 0)
            ->
            Some [ span, at ]
        | MirUnary((MirSpanNext | MirMutableSpanNext), storage)
        | MirUnary((MirSpanIter | MirMutableSpanIter), storage) -> elementStorage visiting at storage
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
    let private callArguments sources (recovery: BorrowValueRecovery) (value: MirValue) =
        let appendProjections = appendProjections recovery.Facts.Boundary.Calls.Definitions
        let call = resultCall recovery.Facts.Boundary recovery.Graph value

        match call with
        | Some((_, resultType, _, _, _) as call) ->
            sources call
            |> List.choose (fun (target: BoundaryPlace, source: BoundaryPlace, argument: MirValue) ->
                Option.map2
                    (fun resultPath argumentPath -> resultPath, argument, argumentPath)
                    (appendProjections resultType target.Path [])
                    (appendProjections argument.Type source.Path []))
        | None -> []

    let private transferredArguments = callArguments resultTransfers

    // FN2: the token arguments whose referent's payload at the call a call's result is
    // (RelationDescriptor.priorPayloads). The result is recovered as a payload read of
    // each token at the call, as an in-body Replace's result is (recoverPayloadRead); no
    // loan of the token place is followed.
    let private priorPayloadArguments (recovery: BorrowValueRecovery) (value: MirValue) =
        match resultCall recovery.Facts.Boundary recovery.Graph value with
        | Some call ->
            resultPriorPayloads call
            |> List.map (fun (_, _, argument) ->
                match argument.Kind with
                | MirPass(_, _, _, _, passed) -> passed
                | _ -> argument)
        | None -> []

    // C33: the backing recovery also follows a result into each argument whose
    // allocations it lives in (a non-transfer `BackedBy` source, resultBackingSources):
    // a Shared claim retained from a Change receiver's field lives in the claim's
    // allocation, so a scratch region backing that allocation backs the result wherever
    // it is stored. The borrow recovery does not: such a result lends nothing of the
    // argument's storage beyond the caller's own backing loan.
    let private backedArguments (recovery: BorrowValueRecovery) value =
        if recovery.AllocationBackingOnly then
            callArguments resultBackingSources recovery value
        else
            []

    // G10B, the caller default: a call whose contract states no result fact but an owned
    // one may return a value that lives in the allocation of any allocation-backed
    // argument, a callable's captures included. Callable types and template applications
    // admit allocation backing implicitly (RelationDescriptor.refines; their EL1 reading
    // reads a result that holds no view as owned). An interface slot states its member's
    // backing (CONFREF1, RelationDescriptor.refinesConformance) except a transfer from a
    // Take input whose type holds no view, which is never compared, so the default stays
    // load-bearing for slots too (corpus fail/relations/confref-exempt-transfer-escape). A
    // body's inference states the backing it returns. The scratch backing recovery follows
    // the result into each such argument's whole value; this lends no argument's storage.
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

    // C33 (round-1 F3, ruling BP-R27): a contract states no fact of a call's failure
    // payload, so an allocation-backed payload may live in the allocations of any argument
    // that can carry backing, an invoked callable's captures included (a claim retained
    // from a scratch-backed Change input, moved into `fail`). The backing recovery follows
    // a caught or propagated failure into each of them; the borrow recovery does not.
    // The callable an invoke terminator calls (MirCallableInvoke), followed like an argument:
    // its closure's captures can carry allocation backing.
    let private invokedCallable (recovery: BorrowValueRecovery) predecessor =
        match Map.tryFind predecessor recovery.Graph.BlocksById |> Option.bind _.Terminator with
        | Some(MirCallableInvoke(callee, _, _, _, _)) -> [ callee ]
        | Some(MirInvoke _ | MirInvokeNoPanic _ | MirInvokePanic _ | MirInvokeFailurePanic _ | MirInterfaceInvoke _ | MirInterfaceInvokeNoPanic _ | MirInterfaceInvokePanic _ | MirInterfaceInvokeFailurePanic _ | MirReturn _ | MirFail _ | MirBoxCreate _ | MirSystemBoxAllocate _ | MirListReserve _ | MirSystemListReserve _ | MirSmallListAdd _ | MirSmallListSet _ | MirCheckedBinary _ | MirCheckedBinaryFailure _ | MirCheckedRefCount _ | MirTryResult _ | MirPanic | MirTrap | MirGoto _ | MirBranch _ | MirUnreachable)
        | None -> []

    // C33 (round-1 F3, ruling BP-R27): a contract states no fact of a call's failure
    // payload, so an allocation-backed payload may live in the allocations of any argument
    // that can carry backing, an invoked callable's captures included (a claim retained
    // from a scratch-backed Change input, moved into `fail`). The backing recovery follows
    // a caught or propagated failure into each of them; the borrow recovery does not.
    /// The arguments the caller default (G10B) follows: MirRelationCatalog.callerDefaultSource
    /// over this body's catalog sets (one predicate, CO-R78).
    let internal callerDefaultFollows (context: BorrowRecoveryFacts) typeId =
        MirRelationCatalog.callerDefaultSourceOf
            context.Builtins
            context.BorrowTypes
            context.AllocationBackedTypes
            context.CallableTypes
            typeId

    let private failureBacking (recovery: BorrowValueRecovery) (value: MirValue) =
        match BorrowForms.invokeFailure value with
        | Some predecessor when
            recovery.AllocationBackingOnly
            && recovery.Facts.AllocationBackedTypes.Contains value.Type
            ->
            let terminator =
                Map.tryFind predecessor recovery.Graph.BlocksById |> Option.bind _.Terminator

            match terminatorCall recovery.Facts.Boundary terminator with
            | Some(_, _, _, _, arguments) ->
                arguments @ invokedCallable recovery predecessor
                |> List.filter (fun argument -> callerDefaultFollows recovery.Facts argument.Type)
                |> List.map (fun argument -> [], argument, [])
            | None -> []
        | Some _
        | None -> []

    // Whether a contract states a result fact other than an owned one. A call whose contract
    // does not leaves its result to the caller default (undescribedBacking, G10B); the export
    // check reads a stated contract as exact only when it does (BorrowExports, TV-11).
    let internal statesResultFact relations =
        RelationDescriptor.relations relations
        |> List.exists (function
            | SharedBorrow({ Root = ResultRoot }, _)
            | ExclusiveBorrow({ Root = ResultRoot }, _)
            | BackedBy({ Root = ResultRoot }, _)
            | InvalidatedBy({ Root = ResultRoot }, _)
            | RetainedUntil({ Root = ResultRoot }, _)
            | GenerationBound({ Root = ResultRoot }, _)
            | PriorBackedBy({ Root = ResultRoot }, _) -> true
            | Owned _
            | SharedBorrow _
            | ExclusiveBorrow _
            | BackedBy _
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _
            | PriorBackedBy _
            | Disjoint _
            | NoSuspendWhileLive _
            | CrossingRequirement _
            // FR1: a failure fact describes the failure payload, never the result.
            | FailureRelation _ -> false)

    let private undescribedBacking (recovery: BorrowValueRecovery) (value: MirValue) =
        let facts = recovery.Facts

        // A callable call may also return a value in the allocation its closure captured
        // (G10B2): the invoked callable is followed like an argument.
        let callee =
            match BorrowForms.call value with
            | ValueCall.CallableCall(callee, _) -> [ callee ]
            | ValueCall.InvokedCall predecessor -> invokedCallable recovery predecessor
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.NotACall -> []

        if not recovery.AllocationBackingOnly then
            []
        else
            match resultCall recovery.Facts.Boundary recovery.Graph value with
            // A required contract (a callable type's or a slot's) never states its
            // implementations' allocation backing, described result or not (BP-R105).
            // The allocator the call allocates in (`in storage`) is followed beside
            // stated access facts too: EL1 never names it a backing source, so a
            // contract (a template application's completed one included) that states
            // the result's borrows still leaves where it lives to this default, as
            // the callee's own check reads it (BorrowExports.callerDefaultBacks).
            | Some(_, resultType, relations, _, arguments) when facts.AllocationBackedTypes.Contains resultType ->
                let undescribed =
                    not (statesResultFact relations)
                    || readsContract (fun block -> Map.tryFind block recovery.Graph.BlocksById) value

                arguments @ callee
                |> List.filter (fun argument ->
                    callerDefaultFollows facts argument.Type
                    && (argument.Type = facts.Builtins.Allocator || undescribed))
                |> List.map (fun argument -> [], argument, [])
            | Some _
            | None -> []

    // Whether a local holds a view or a token: it owns no storage (recoverDerivedWrites).
    let private viewLocal (recovery: BorrowValueRecovery) local =
        Map.tryFind local recovery.Graph.LocalTypes
        |> Option.bind (fun typeId -> Map.tryFind typeId recovery.Facts.Boundary.Calls.Definitions)
        |> Option.exists (fun definition ->
            let view = MirParameterPassing.borrowView definition
            view = BorrowLeaf true || view = BorrowLeaf false)

    // Whether a write token whose element storage is not resolved may write a local's storage
    // (`reaches`' fail-closed branch, BP-R238c): unless its in-body provenance is known and
    // pointer-free and the local's type cannot own the token's element type, it may.
    let private tokenMayWriteLocal (recovery: BorrowValueRecovery) local point (token: MirValue) =
        let context = recovery.Facts
        let graph = recovery.Graph
        let typeDefinitions = context.Boundary.Calls.Definitions

        // The loaded local of a plain local load.
        let loadedLocal (value: MirValue) =
            match place typeDefinitions [] value with
            | Some loaded when loaded.Projections.IsEmpty && value.Kind = MirLoadLocal loaded.Root -> Some loaded.Root
            | Some _
            | None -> None

        // The element type of a mutable view or span token.
        let tokenElement (token: MirValue) =
            Map.tryFind token.Type typeDefinitions
            |> Option.bind (fun definition ->
                match definition.Kind with
                | MirMutView element
                | MirMutableSpan element -> Some element
                | MirStruct
                | MirViewStruct
                | MirEnum
                | MirFlagsEnum
                | MirUnion
                | MirFailureSet _
                | MirTuple _
                | MirOpaque _
                | MirErasedInterface _
                | MirBox _
                | MirView _
                | MirSpan _
                | MirList _
                | MirSmallList _
                | MirSmallListIterator _
                | MirOwnedArray _
                | MirShared _
                | MirWeak _
                | MirAtomic _
                | MirRawPointer _
                | MirCFunctionPointer _
                | MirCallable _ -> None)

        let opaqueType typeId =
            typeId = context.Builtins.Allocator || typeId = context.Builtins.StringView

        let unknownReference =
            mayHoldUnknownReference typeDefinitions context.Boundary.FixedArrays context.TypeParameters opaqueType

        // Whether a token over `element` may have been made in this body from storage of another
        // type: its provenance involves a value that may hold a raw or C function pointer, a
        // callable or an opaque value; a foreign, callable, interface or unresolved call; a call
        // with an argument that cannot reach `element` (a call that may change the element
        // type, as an unsafe reinterpretation does); or a view whose definition is unknown,
        // incoming or mutated (BP-R238c). Such a token may view any storage as `element`.
        let rawOrigin element point (token: MirValue) =
            let seen = HashSet(HashIdentity.Structural)
            let storesReaching = storesReaching context

            let reachesElement (argument: MirValue) =
                let scalar =
                    not (Map.containsKey argument.Type typeDefinitions)
                    && not (Map.containsKey argument.Type context.Boundary.FixedArrays)
                    && not (Set.contains argument.Type context.TypeParameters)

                scalar
                || mayOwnTypeWith
                    true
                    typeDefinitions
                    context.Boundary.FixedArrays
                    context.TypeParameters
                    opaqueType
                    element
                    argument.Type

            let rec raw at (value: MirValue) =
                let value =
                    checkedPredecessorValue graph.BlocksById value |> Option.defaultValue value

                values value
                |> List.exists (fun part ->
                    unknownReference part.Type
                    || (match BorrowForms.call part with
                        | ValueCall.DirectCall(target, arguments) ->
                            Map.tryFind target context.Boundary.Calls.Imports
                            |> Option.exists (fun callee -> callee.Ffi.IsSome)
                            || not (List.forall reachesElement arguments)
                        | ValueCall.ScopeCall(_, arguments) -> not (List.forall reachesElement arguments)
                        | ValueCall.InvokedCall _
                        | ValueCall.CallableCall _
                        | ValueCall.InterfaceCall _ -> true
                        | ValueCall.NotACall -> false)
                    || (match loadedLocal part, at with
                        // A loaded value that can carry no view (an owner, a scalar) contributes
                        // no view to the token; one that can is followed.
                        | Some _, _ when
                            not (canCarryView context part.Type || context.CallableTypes.Contains part.Type)
                            ->
                            false
                        | Some loaded, Some point ->
                            seen.Add((point, loaded))
                            && (let definitions, unknown, incoming, mutations, _ =
                                    storesReaching graph point loaded []

                                unknown
                                || incoming
                                || not mutations.IsEmpty
                                || definitions
                                   |> List.exists (fun (definitionPoint, initializer, _) ->
                                       raw (Some definitionPoint) initializer))
                        | Some _, None -> true
                        | None, _ -> false))

            raw (Some point) token

        // A direct token of a known, pointer-free provenance whose element type the local's
        // type cannot own writes no storage of the local (mayOwnType, BP-R238c). It applies only
        // where the token's element storage is not resolved (`reaches`' fail-closed branch).
        let ownsElement point (token: MirValue) =
            match tokenElement token, Map.tryFind local graph.LocalTypes with
            | Some element, Some localType ->
                mayOwnType
                    typeDefinitions
                    context.Boundary.FixedArrays
                    context.TypeParameters
                    opaqueType
                    element
                    localType
                || rawOrigin element point token
            | Some _, None
            | None, _ -> true

        ownsElement point token

    // BP-R211: the writes the body makes into a local's storage through a token derived from
    // it, each with its point and the values it may store there: every payload write and
    // every store through a token (a field path that passes a token-typed place: `a.B = t`,
    // `holder.V.B = t`, the empty path of a MutView Set; a store that replaces a held token,
    // `holder.V = w`, writes the holder, not a referent), and every call or closure that
    // receives a token, with its other inputs (BorrowIssue.writeTokenRetentions' shape).
    // Calls are read by their form, resolved or not, so an unknown callable or interface call
    // counts too. A token may write the local's storage unless its element storage resolves
    // to another storage-owning local (fail closed): a token stored into an aggregate or a
    // container, captured, returned by an unknown call, or resolved through another view
    // reaches, unless tokenMayWriteLocal excludes it where its element storage is not resolved
    // (BP-R238c). A storage named through a view (`a[0]` through `a: MutView[[T; N]]`) may be
    // this local's, so a view root reaches. Each site says how its inputs reach the storage
    // (DerivedWriteInputs). The one body scan of both recoverDerivedWrites' join
    // (derivedWriteInputs) and the element writes of a parameter (parameterElementWrites,
    // BP-R252, C4b).
    // The retaining calls at one point whose target names `local`'s own storage (a container
    // mutator on it, `src.AddReserved(other)`, or a call whose contract retains an argument
    // into it): each keeps its retained argument there (RetainedValue, CO-R85). The same
    // retentions MirRelationInference reads as partial retention flows into the local, so an
    // element read and the inferred retention inputs name the same stored values.
    let private retainedSites (recovery: BorrowValueRecovery) local point instruction roots terminator =
        let context = recovery.Facts

        let argumentPlace =
            retentionTargetPlace recovery.Graph.BlocksById (place context.Boundary.Calls.Definitions [])

        [ for signature, pairs, _, arguments in retainingCalls context.Boundary instruction roots terminator do
              for target, source in pairs do
                  let item boundary =
                      BoundarySignature.item signature.HasReceiver boundary arguments

                  match item target |> Option.bind argumentPlace, item source with
                  | Some(destination: Place), Some value when destination.Root = local ->
                      yield point, RetainedValue, [ value ], None
                  | _ -> () ]

    let private derivedWriteSites (recovery: BorrowValueRecovery) local =
        let context = recovery.Facts
        let graph = recovery.Graph
        let typeDefinitions = context.Boundary.Calls.Definitions

        let holdsToken typeId =
            context.WriteTokenHolderTypes.Contains typeId

        let typeAtPlace = typeAtPlace typeDefinitions context.Boundary.FixedArrays

        let isParameter =
            graph.FunctionBody.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = local)

        // A token held inside a holder (a callable's captures, an aggregate field) can
        // write only storage the holder could already name: a parameter's storage (the
        // caller's, which a token captured before the call may view), or storage this
        // body itself hands out by Change or addresses with a write token. A fresh
        // body local that is never handed out has no token into it outside the direct
        // token steps below, so a holder beside it joins nothing there (CO-R124: a
        // let-bound call result beside a callable argument gained the Change input as
        // a whole-result origin from this join).
        let localExposed =
            isParameterOf graph local
            || graph.FunctionBody.Blocks
               |> List.exists (fun block ->
                   (block.Instructions |> List.collect MirInstruction.values)
                   @ MirTerminator.blockValues block.Terminator
                   |> List.collect values
                   |> List.exists (fun value ->
                       match place typeDefinitions [] value with
                       | Some stored when stored.Root = local ->
                           MirParameterPassing.writeToken typeDefinitions value.Type
                           || (match BorrowForms.passing value with
                               | ValuePassing.PassedArgument(_, Change, _, _, _) -> true
                               | ValuePassing.PassedArgument _
                               | ValuePassing.NoPassingForm -> false)
                       | Some _
                       | None -> false))

        let reaches point (token: MirValue) =
            if not (MirParameterPassing.writeToken typeDefinitions token.Type) then
                localExposed
            else
                match elementStorage recovery Set.empty (Some point) token with
                | Some storages ->
                    storages
                    |> List.exists (fun (storage, _) ->
                        place typeDefinitions [] storage
                        |> Option.forall (fun stored -> stored.Root = local || viewLocal recovery stored.Root))
                | None -> tokenMayWriteLocal recovery local point token

        // A call or closure beside a token that may reach the local, with its other inputs.
        let inputs point (inputs: MirValue list) =
            let tokens =
                inputs
                |> List.filter (fun input -> holdsToken input.Type && reaches point input)

            if tokens.IsEmpty then
                []
            else
                [ point,
                  OperationInputs,
                  inputs |> List.filter (fun input -> not (List.contains input tokens)),
                  List.tryHead tokens ]

        [ for block in graph.FunctionBody.Blocks do
              let entries =
                  (block.Instructions
                   |> List.mapi (fun index instruction ->
                       graph.PointIds[block.Id, index], Some instruction, MirInstruction.values instruction))
                  @ [ graph.PointIds[block.Id, block.Instructions.Length],
                      None,
                      MirTerminator.blockValues block.Terminator ]

              for point, instruction, roots in entries do
                  // A store whose path passes a token-typed place writes that token's referent.
                  match instruction |> Option.bind MirInstruction.store with
                  | Some(MirInstructionStore.Field(holder, path, incoming)) ->
                      let projections = path |> List.map (snd >> FieldProjection)

                      match Map.tryFind holder graph.LocalTypes with
                      | Some holderType when
                          holdsToken holderType
                          // Every proper prefix of the path, the holder itself included (an empty
                          // path through a token stores its whole referent).
                          && List.init (max 1 projections.Length) (fun length -> List.take length projections)
                             |> List.exists (fun passed ->
                                 typeAtPlace holderType passed
                                 |> Option.exists (MirParameterPassing.writeToken typeDefinitions))
                          && reaches
                              point
                              { Kind = MirLoadLocal holder
                                Type = holderType }
                          ->
                          yield
                              point,
                              StoredValue,
                              [ incoming ],
                              Some
                                  { Kind = MirLoadLocal holder
                                    Type = holderType }
                      | _ -> ()
                  | Some(MirInstructionStore.WholeLocal _)
                  | Some(MirInstructionStore.SnapshotLocal _)
                  | None -> ()

                  for token, incoming in roots |> List.collect MirOperation.payloadWrites do
                      if reaches point token then
                          yield point, StoredValue, [ incoming ], Some token

                  let callInputs call =
                      match call with
                      | ValueCall.DirectCall(_, arguments)
                      | ValueCall.InterfaceCall(_, _, _, arguments, _)
                      | ValueCall.ScopeCall(_, arguments) -> inputs point arguments
                      | ValueCall.CallableCall(callable, arguments) -> inputs point (callable :: arguments)
                      | ValueCall.InvokedCall _
                      | ValueCall.NotACall -> []

                  for value in roots |> List.collect values do
                      match BorrowForms.parts value with
                      | ValueParts.Captures captures -> yield! inputs point captures
                      | ValueParts.Wrapped _
                      | ValueParts.Product _
                      | ValueParts.NoParts -> ()

                      yield! callInputs (BorrowForms.call value)

                  match instruction, block.Terminator with
                  | None, Some terminator -> yield! callInputs (BorrowForms.terminatorCall terminator)
                  | _ -> ()

                  // Only a parameter's element writes read them: a local's store recovery
                  // follows its own mutations at their points (derivedWriteInputs).
                  if isParameter then
                      let terminator =
                          match instruction with
                          | None -> block.Terminator
                          | Some _ -> None

                      yield! retainedSites recovery local point instruction roots terminator ]

    // BP-R252, C4b: the writes the body makes into the elements of a storage that is a
    // parameter's (or a place under one), each with its point and the values it may store
    // there (derivedWriteSites: an index store, a token Set, Replace or Swap, a GetMutChecked
    // token, a MutView or MutableSpan of the storage passed to a call or captured, each with
    // the call's or closure's other inputs, a retaining call on the storage itself with its
    // retained argument, CO-R85). Some [] for a storage that is no parameter's or
    // that the body never writes. None (fail closed) when the body passes the parameter by
    // Change: the callee's stores into its elements are not named here. A local's elements are
    // recovered through its own stores, so only a parameter's entry dependencies are at stake.
    let private parameterElementWrites (recovery: BorrowValueRecovery) (storage: MirValue) =
        let graph = recovery.Graph
        let typeDefinitions = recovery.Facts.Boundary.Calls.Definitions

        match place typeDefinitions [] storage with
        | Some stored when
            graph.FunctionBody.Parameters
            |> List.exists (fun parameter -> parameter.LocalId = stored.Root)
            ->
            let root = stored.Root

            match recovery.ParameterElementWrites.TryGetValue root with
            | true, written -> written
            | _ ->
                let changePassed =
                    graph.FunctionBody.Blocks
                    |> List.exists (fun block ->
                        (block.Instructions |> List.collect MirInstruction.values)
                        @ MirTerminator.blockValues block.Terminator
                        |> List.collect values
                        |> List.exists (fun value -> MirValue.changePassRoot value = Some(Some root)))

                let written =
                    if changePassed then
                        None
                    else
                        Some(derivedWriteSites recovery root)

                recovery.ParameterElementWrites[root] <- written
                written
        | _ -> Some []

    // Whether a flow point reaches itself again (a loop back edge passes it).
    let private onFlowCycle (graph: BorrowStoreGraph) point =
        let seen = HashSet<PointId>()
        let pending = Stack<PointId>()

        let successors at =
            DenseMap.tryFind at graph.FlowSuccessors |> Option.defaultValue []

        for next in successors point do
            pending.Push next

        let mutable found = false

        while not found && pending.Count > 0 do
            let at = pending.Pop()

            if at = point then
                found <- true
            elif seen.Add at then
                for next in successors at do
                    pending.Push next

        found

    let private recoveredAt fallback at =
        match fallback, at with
        | Some _, Some at -> DefinedAt at
        | _ -> RootOrigin

    // A payload observation carries the loans of its reached storage, not the
    // descriptor's address loan. Pointer reads require resolved storage; a safe view
    // of an incoming parameter keeps its existing boundary-carried dependencies.
    // C4b (BP-R252's precise repair): an element read of a parameter's storage depends on the
    // parameter's elements plus every value the body stores into that storage's elements on
    // any path (parameterElementWrites, flow-insensitive, so a loop back edge counts), each
    // recovered at its store's point onto the read's whole carrier; a storage the body may
    // write through a Change pass, a call or a closure stays unresolved (fail closed). `exempt` is the write whose
    // moved-out value this read is (a Replace, or a call whose result is a token's prior
    // payload, BP-R255): that write happens after its own read, so its stored value is not
    // the read's, unless the write lies on a flow cycle and so may precede its next read.
    let private recoverPayloadRead
        (recovery: BorrowValueRecovery)
        strict
        (exempt: (PointId * MirValue list) option)
        (prefix, selection, at, fallback, visiting)
        operand
        =
        let typeDefinitions = recovery.Facts.Boundary.Calls.Definitions

        let exempt = exempt |> Option.filter (fst >> onFlowCycle recovery.Graph >> not)

        let ownWrite (point, _, inputs: MirValue list, _) =
            match exempt with
            | Some(exemptPoint, written) ->
                point = exemptPoint
                && inputs |> List.forall (fun input -> List.contains input written)
            | None -> false

        // The values the body stores into a parameter storage's elements, besides `exempt`'s;
        // None (fail closed) when a call or closure that receives a token of it remains: what
        // it stores there is not named by its inputs (a borrow of a captured local is not).
        let storedValues storage =
            parameterElementWrites recovery storage
            |> Option.bind (fun writes ->
                let writes = writes |> List.filter (ownWrite >> not)

                if writes |> List.forall (fun (_, inputs, _, _) -> inputs <> OperationInputs) then
                    Some(
                        writes
                        |> List.collect (fun (point, _, inputs, _) -> inputs |> List.map (fun input -> point, input))
                    )
                else
                    None)

        let storages =
            elementStorage recovery Set.empty (Option.orElse recovery.ReadPoint at) operand
            |> Option.bind (fun storages ->
                storages
                |> List.fold
                    (fun state (storage, storagePoint) ->
                        Option.map2
                            (fun state writes -> state @ [ storage, storagePoint, writes ])
                            state
                            (storedValues storage))
                    (Some []))

        match storages with
        | Some storages ->
            for storage, storagePoint, writes in storages do
                pushStep
                    recovery
                    recovery.StepSite
                    (storage,
                     prefix,
                     RangeProjection(0UL, System.UInt64.MaxValue) :: selection,
                     storagePoint,
                     fallback,
                     visiting)

                match place typeDefinitions [] storage with
                | Some stored when
                    not writes.IsEmpty
                    && recovery.ElementWriteJoins.Add((stored.Root, exempt, prefix, fallback))
                    ->
                    // The stored values start without the reader's `visiting`, so what they
                    // add does not depend on which read took the join first.
                    for point, (input: MirValue) in writes do
                        if carriesBacking recovery input.Type then
                            pushStep recovery recovery.StepSite (input, prefix, [], Some point, fallback, Set.empty)
                | _ -> ()
        | None when strict ->
            RecoveryProblem.set recovery.Facts.Problem
            <| Some "MIR061 pointer payload backing is not resolved at this read"
        | None -> pushStep recovery recovery.StepSite (operand, prefix, selection, at, fallback, visiting)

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

        let terminatorOf block =
            Map.tryFind block graph.BlocksById |> Option.bind _.Terminator

        let push (child, prefix, selection) =
            pushStep recovery recovery.StepSite (child, prefix, selection, at, fallback, visiting)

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
                // Symbolic affine identities belong to the function that produced them.
                BorrowPlaces.elementProjection
                    (fun index ->
                        match affineValueFor graph.BlocksById graph.Affine index with
                        | Some(AffineConstant _) as constant -> constant
                        | affine when graph.FunctionBody.FunctionId = function'.FunctionId -> affine
                        | _ -> None)
                    index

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
        // C1 soundness F2: what a compiler-known operation moves out of a collection's elements
        // (MirOperation.kindElements, the one table): a consuming iterator holds its collection's
        // storage and elements (same selection), and a step's or Remove's Some payload is one
        // element of it, as is the old element a Set returns (N-1, read through its terminator).
        // Without this an owner moved out of a container lost its element backing (accepted
        // wrong code on 3cf422e1c). Any other value form reaches the fallback.
        | _ ->
            match MirOperation.kindElements terminatorOf value.Kind with
            | Some(child, HoldsElements) -> push (child, prefix, selection)
            | Some(child, MovesElementOut resultPath) ->
                let element = RangeProjection(0UL, System.UInt64.MaxValue)

                let path =
                    match resultPath with
                    | DirectOperationResult -> Some []
                    | OptionPayloadOperationResult ->
                        appendProjections typeDefinitions value.Type OptionSemanticRoles.payloadPath []

                match path with
                | Some path when startsWith path selection ->
                    push (child, prefix, element :: List.skip path.Length selection)
                | Some path ->
                    selectedCarrier prefix selection path
                    |> Option.iter (fun prefix -> push (child, prefix, [ element ]))
                // An unknown payload path keeps the whole iterator (fail closed).
                | None -> push (child, prefix, [])
            | Some(_, MovesElementsToCallback _)
            | None ->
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
        | MirFloatConstant _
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
        | MirFloatOperation _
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
            | MirFloatConstant _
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
            | MirFloatOperation _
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
        let graph = graphFor context.Boundary context.Graphs context.Function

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
    // Provenance follows earlier callback stores. The issued view retains its
    // immediate captured descriptor when that descriptor survives to this exit,
    // so a reborrow guards its parent rather than competing with the parent loan.
    type internal CallbackStoredView =
        { View: MirValue; Provenance: MirValue }

    type private CallbackOrigin =
        | CapturedSource of MirValue * PlaceProjection list
        | CallerView of CallbackStoredView
        | UnnamedOrigin

    // What a store into `path` of a local leaves for a selection of that local: the rest
    // of the selection inside the stored value, or the stored value's selected carrier.
    let private storedSelection prefix selection path =
        if startsWith path selection then
            Some(prefix, List.skip path.Length selection)
        else
            selectedCarrier prefix selection path |> Option.map (fun prefix -> prefix, [])

    // What a callback origin recovery shares across its nested recoveries.
    type private CallbackOriginQuery =
        { Context: BorrowRecoveryFacts
          AllocationBackingOnly: bool
          ProducersOnly: bool
          ReportsCall: MirValue -> bool
          Work: int ref }

    // Whether a transfer's result path holds the same shape as its source path, so a
    // selection below the result path names the same part of the source (BA1; a Box adds
    // no projection). A coarser contract names no such path: a template application's EL1
    // reading backs a whole `Option[T]` or `W[T]` result by its whole `take` input (FR1 B4).
    let private sameShape
        (context: BorrowRecoveryFacts)
        (value: MirValue)
        resultPath
        (argument: MirValue)
        argumentPath
        =
        let typeDefinitions = context.Boundary.Calls.Definitions

        let shapeAt typeId path =
            payloadTypeAt typeDefinitions context.Boundary.FixedArrays typeId path
            |> Option.map (unboxedType typeDefinitions)

        match shapeAt value.Type resultPath, shapeAt argument.Type argumentPath with
        | Some resultType, Some sourceType -> resultType = sourceType
        | _ -> false

    // Whether a body's flow graph has no cycle (Kahn's algorithm over its flow edges),
    // computed once per graph shape.
    let private acyclicShapes =
        System.Runtime.CompilerServices.ConditionalWeakTable<MirFunctionGraph, obj>()

    let private flowAcyclic (graph: BorrowStoreGraph) =
        match acyclicShapes.TryGetValue graph.Shape with
        | true, known -> unbox<bool> known
        | _ ->
            let indegree = Dictionary<PointId, int>()
            let successors = Dictionary<PointId, ResizeArray<PointId>>()

            for source, target in graph.FlowEdges do
                if not (indegree.ContainsKey source) then
                    indegree[source] <- 0

                indegree[target] <-
                    (match indegree.TryGetValue target with
                     | true, count -> count
                     | _ -> 0)
                    + 1

                match successors.TryGetValue source with
                | true, list -> list.Add target
                | _ -> successors[source] <- ResizeArray [ target ]

            let ready =
                Stack<PointId>(indegree |> Seq.filter (fun entry -> entry.Value = 0) |> Seq.map _.Key)

            let mutable ordered = 0

            while ready.Count > 0 do
                let point = ready.Pop()
                ordered <- ordered + 1

                match successors.TryGetValue point with
                | true, list ->
                    for next in list do
                        indegree[next] <- indegree[next] - 1

                        if indegree[next] = 0 then
                            ready.Push next
                | _ -> ()

            let acyclic = ordered = indegree.Count
            acyclicShapes.AddOrUpdate(graph.Shape, box acyclic)
            acyclic

    // The query's one work count (every nested walk of a recovery charges it, BP-R238) and its
    // nesting depth (a coarse transfer's source and a derived-write join each nest one recovery)
    // end in the request's capacity outcome located at the function, as the relation solve's
    // budget does (BorrowSolve.solveMetered, T2.6): a user-visible located refusal,
    // deterministic in the job count, never an internal error or a stack overflow.
    let private exceedRecovery (facts: BorrowRecoveryFacts) limit maximum (observed: int) : 'T =
        QueryWork.raiseCapacity
            { Key = "borrow-recovery"
              Limit = limit
              Maximum = maximum
              Observed = int64 observed
              Location =
                Some
                    { Function = FunctionKeys.text facts.Function.StableKey
                      SourceOffset = MirDiagnosticOrder.functionStart facts.Problem.Order } }

    /// The recovery steps one function's derived-write joins may take over all its queries
    /// (BP-R238d), calibrated on the scaling probes: thirty field stores through one derived
    /// token take about 12M, eight closures capturing it about 24M (both compile), fifty stores
    /// cross it and end in the located capacity refusal.
    [<Literal>]
    let private DerivedJoinWork = 30000000L

    // Charges the function's derived-write join budget: a join's walk steps, its body scan
    // and every replay of its origins (BP-R238d).
    let private chargeJoinWork (facts: BorrowRecoveryFacts) (amount: int) =
        let problem = facts.Problem
        problem.JoinWork <- problem.JoinWork + int64 amount

        if problem.JoinWork > DerivedJoinWork then
            exceedRecovery
                facts
                "derived-write-work"
                (int DerivedJoinWork)
                (int (min problem.JoinWork (int64 System.Int32.MaxValue)))

    let private exceedRecoveryWork facts observed =
        exceedRecovery facts "mir-work" QueryLimits.defaults.MaxMirWork observed

    // EB(C) (C1, change A): a selection inside a created collection's elements does not
    // reach the allocator that backs its buffer (BorrowCalls.collectionStorageDestination);
    // what reached the elements (initializer results, retentions, derived writes) still does.
    // The allocator argument of such a creation, when the backing recovery's `selection`
    // selects its elements. Only the backing recovery: in the borrow recovery the reported
    // creation carries its initializer's loans to every element.
    let private creationBufferAllocator (recovery: BorrowValueRecovery) (value: MirValue) selection =
        let elementSelection =
            match selection with
            | (RangeProjection _ | IndexProjection _ | AffineIndexProjection _) :: _ -> true
            | _ -> false

        if not elementSelection || not recovery.AllocationBackingOnly then
            None
        else
            match BorrowForms.call value with
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor recovery.Graph.BlocksById
                |> Option.bind (fun block ->
                    BorrowCalls.collectionStorageDestination recovery.Facts.Boundary block.Terminator)
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            | ValueCall.CallableCall _
            | ValueCall.NotACall -> None

    // EB(C) (C1, change B): the selection a viewed-backing follow takes in a view's operand:
    // the elements of a collection's or span's storage (an owner moved out through such a
    // view is one of its elements, which excludes the buffer's allocator), else the whole.
    let private viewedElements (recovery: BorrowValueRecovery) (operand: MirValue) =
        let context = recovery.Facts

        match Map.tryFind operand.Type context.Boundary.Calls.Definitions |> Option.map _.Kind with
        | Some(MirList _ | MirSmallList _ | MirOwnedArray _ | MirSpan _ | MirMutableSpan _) ->
            [ RangeProjection(0UL, System.UInt64.MaxValue) ]
        | _ when Map.containsKey operand.Type context.Boundary.FixedArrays ->
            [ RangeProjection(0UL, System.UInt64.MaxValue) ]
        | _ -> []

    // An exclusive subslice is an exclusive reborrow of its operand (BR-12): like every
    // compiler-known view of a view it borrows the operand span itself, and it keeps the
    // operand's own origin. An operand that is itself a compiler-known view evaluated here
    // (the span of `(change array)[a..b]`) already is that one borrow of its source;
    // recording the subslice beside it would lend the source twice from one evaluation.
    // That operand may reach the subslice through a pass, a transfer or a checked
    // predecessor (IE-19: `(change (change values)[0..3])[1..2]`).
    let private recoverExclusiveSubslice
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        (operand: MirValue)
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts

        let rec evaluated (operand: MirValue) =
            match checkedPredecessorValue context.Blocks operand, operand.Kind with
            | Some checkedValue, _ -> evaluated checkedValue
            | None, MirPass(_, _, _, _, nested)
            | None, MirTransfer(_, _, nested) -> evaluated nested
            | None, _ -> operand

        if (compilerKnownLoan context.Boundary.Calls.Definitions (evaluated operand)).IsNone then
            recovery.Found.Add(value, prefix, selection, recoveredAt fallback at)

        pushStep recovery recovery.StepSite (operand, prefix, selection, at, fallback, visiting)

    // A compiler-known view is its own origin unless the selection lies outside its carried
    // path. The backing recovery also follows it into its operand: its holder can move an
    // owner out of the viewed storage (`token.Replace(take e)`), so whatever backs that
    // storage and its elements is an upper bound of what such a value keeps, however the
    // view travelled (a view-struct or tuple field, a capture, a callable argument;
    // BP-R179). EB(C) (C1, change B): the follow selects the elements (viewedElements).
    let private recoverCompilerKnownView
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        (operand: MirValue)
        path
        (prefix, selection, at, fallback, visiting)
        =
        match appendProjections recovery.Facts.Boundary.Calls.Definitions value.Type path [] with
        | Some path when selectedCarrier prefix selection path |> Option.isNone -> ()
        | _ -> recovery.Found.Add(value, prefix, selection, recoveredAt fallback at)

        if recovery.FollowsViewedBacking then
            pushStep
                recovery
                recovery.StepSite
                (operand, prefix, viewedElements recovery operand, at, fallback, visiting)

    let rec private recoverValues
        (context: BorrowRecoveryFacts)
        allocationBackingOnly
        producersOnly
        (reportsCall: MirValue -> bool)
        activeFunctions
        (work: int ref)
        (graph: BorrowStoreGraph)
        at
        readPoint
        (root: MirValue)
        =
        recoverValuesWith
            (HashSet())
            { Joined = Dictionary(HashIdentity.Structural)
              Computing = Dictionary(HashIdentity.Structural)
              Inputs = Dictionary(HashIdentity.Structural)
              OriginSites = Dictionary(HashIdentity.Structural)
              Depth = 0
              Pass = 0
              Grew = false }
            Set.empty
            context
            allocationBackingOnly
            (allocationBackingOnly && not (canCarryView context root.Type))
            producersOnly
            reportsCall
            activeFunctions
            work
            graph
            at
            readPoint
            root


    // `visiting` is the walk's cycle guard on entry: a nested recovery inside a walk (a
    // coarse transfer's source) inherits it, so a loop through that source stops.
    and private recoverValuesWith
        (flattened: HashSet<FunctionId * PointId * LocalId>)
        (derivedJoins: DerivedWriteJoins)
        (visiting: Set<PointId * LocalId * PlaceProjection list>)
        (context: BorrowRecoveryFacts)
        allocationBackingOnly
        followsViewedBacking
        producersOnly
        (reportsCall: MirValue -> bool)
        activeFunctions
        (work: int ref)
        (graph: BorrowStoreGraph)
        at
        readPoint
        (root: MirValue)
        =
        let recovery: BorrowValueRecovery =
            { Facts = context
              ReportsCall = reportsCall
              AllocationBackingOnly = allocationBackingOnly
              FollowsViewedBacking = followsViewedBacking
              ProducersOnly = producersOnly
              ActiveFunctions = activeFunctions
              Work = work
              Graph = graph
              ReadPoint = readPoint
              Pending = Stack<RecoveryStep>()
              PendingSites = Stack<(PointId * LocalId) option>()
              StepSite = None
              Found = ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>()
              ElementStorageCache = Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>()
              ElementDepth = 0
              Flattened = flattened
              Expanded = HashSet(HashIdentity.Structural)
              DerivedWrites = HashSet(HashIdentity.Structural)
              ParameterElementWrites =
                Dictionary<LocalId, (PointId * DerivedWriteInputs * MirValue list * MirValue option) list option>()
              ElementWriteJoins = HashSet(HashIdentity.Structural)
              DerivedJoins = derivedJoins
              Replayed = HashSet(HashIdentity.Structural) }

        pushStep recovery None (root, [], [], at, None, visiting)
        runRecovery recovery

    // A recovery with the same facts, graph, read point and query state as `recovery`, and
    // its own pending steps and origins: a nested walk of the same query (BP-R238).
    and private nestedRecovery (recovery: BorrowValueRecovery) =
        { recovery with
            Pending = Stack<RecoveryStep>()
            PendingSites = Stack<(PointId * LocalId) option>()
            StepSite = None
            Found = ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>()
            ElementStorageCache = Dictionary<PointId option * MirValue, (MirValue * PointId option) list option>()
            ElementDepth = 0
            Expanded = HashSet(HashIdentity.Structural)
            DerivedWrites = HashSet(HashIdentity.Structural)
            ElementWriteJoins = HashSet(HashIdentity.Structural)
            Replayed = HashSet(HashIdentity.Structural) }

    // Takes a recovery's pending steps until none is left or the query's work bound is
    // reached, and returns the origins it found.
    and private runRecovery (recovery: BorrowValueRecovery) =
        let joins = recovery.DerivedJoins
        joins.Depth <- joins.Depth + 1

        try
            if joins.Depth > QueryLimits.defaults.MaxDepth then
                exceedRecovery recovery.Facts "recovery-depth" QueryLimits.defaults.MaxDepth joins.Depth

            runRecoverySteps recovery
        finally
            joins.Depth <- joins.Depth - 1

    and private runRecoverySteps (recovery: BorrowValueRecovery) =
        let pending = recovery.Pending
        let work = recovery.Work
        let graph = recovery.Graph
        let producersOnly = recovery.ProducersOnly
        let allocationBackingOnly = recovery.AllocationBackingOnly

        // `visiting` stops a cycle of reaching definitions on one path; the work
        // count bounds the paths, which may share definitions across joins. In a body
        // whose flow has no cycle `visiting` never stops a path, so a step met again on
        // another path (the same value, carrier, selection, point and fallback) finds
        // nothing new and is taken once: a chain of calls each backed by two copies of
        // the previous link (`let p2 = Choose(c, p1, p1)`) would otherwise double the
        // work at every link.
        let acyclic = flowAcyclic graph
        let taken = HashSet(HashIdentity.Structural)

        while pending.Count > 0 && work.Value <= QueryLimits.defaults.MaxMirWork do
            let value, prefix, selection, at, fallback, visiting = pending.Pop()
            let stepSite = recovery.PendingSites.Pop()
            recovery.StepSite <- stepSite
            let foundBefore = recovery.Found.Count

            if not acyclic || taken.Add((value, prefix, selection, at, fallback)) then
                work.Value <- work.Value + 1

                if recovery.DerivedJoins.Computing.Count > 0 then
                    chargeJoinWork recovery.Facts 1

                if work.Value > QueryLimits.defaults.MaxMirWork then
                    exceedRecoveryWork recovery.Facts work.Value

                // A terminator-produced value read its operands at that terminator, before a
                // Take there moved them: boundary producers and the allocation backing
                // (a scratch-allocated payload moved into a Shared owner) read them there.
                // A point-free recovery stays point-free.
                let at =
                    if producersOnly || (allocationBackingOnly && at.IsSome) then
                        valueProducerPoint graph at value
                    else
                        at

                let value =
                    checkedPredecessorValue graph.BlocksById value |> Option.defaultValue value

                recoverValue recovery value (prefix, selection, at, fallback, visiting)

            // Diagnostics only (C9 bp-r211): every origin this step recorded descends
            // from its input, so the first contributing site names it. Recording beside
            // the walk adds no step and no work charge.
            match stepSite with
            | Some site ->
                for index in foundBefore .. recovery.Found.Count - 1 do
                    let entry = recovery.Found[index]

                    if not (recovery.DerivedJoins.OriginSites.ContainsKey entry) then
                        recovery.DerivedJoins.OriginSites[entry] <- site
            | None -> ()

        if pending.Count > 0 then
            exceedRecoveryWork recovery.Facts work.Value

        recovery.Found |> Seq.toList

    // The origins one popped value records, and the values it continues into.
    and private recoverValue
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts
        let compilerKnownLoan = compilerKnownLoan context.Boundary.Calls.Definitions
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
            pushStep recovery recovery.StepSite (child, prefix, selection, at, fallback, visiting)

        let bufferOnly = creationBufferAllocator recovery value selection

        let transfers =
            transferredArguments recovery value
            @ backedArguments recovery value
            @ undescribedBacking recovery value
            @ failureBacking recovery value
            |> List.filter (fun (_, argument, _) -> Some argument <> bufferOnly)

        let priorPayloads = priorPayloadArguments recovery value

        let constructedAggregate =
            match value.Kind with
            | MirProduct _
            | MirSumCase _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _ -> true
            | _ -> false

        match compilerKnownLoan value, value.Kind with
        | _, MirUnary((MirPointerRead | MirViewRead), operand)
        | _, MirBinary(operand, MirViewReplace, _) when
            canCarryBorrow Set.empty value.Type
            || recovery.AllocationBackingOnly && carriesBacking recovery value.Type
            ->
            // Payload observations recover the old reached payload even when the
            // caller requests producers only. The operation is not its payload's
            // producer, and its descriptor address is not a carried dependency.
            // A Replace result is the owner moved out of the token's referent, so it
            // also carries that referent's allocation backing when it holds no view
            // (T2.12c, BP-R123): storing it into another Change input escapes (C33).
            let strict = value.Kind = MirUnary(MirPointerRead, operand)

            // A Replace's own write stores its incoming value after it reads the moved-out
            // one (BP-R255).
            // Its own pair is the last payload write of `value`; a read's nested writes never
            // name `operand` as their receiver.
            let exempt =
                MirOperation.payloadWrites value
                |> List.tryLast
                |> Option.filter (fun (receiver, _) -> receiver = operand)
                |> Option.map2 (fun point (_, incoming) -> point, [ incoming ]) at

            recoverPayloadRead recovery strict exempt (prefix, selection, at, fallback, visiting) operand
        // A shared partition of a span (`src[0..1]`) produces no borrow of its own: it
        // keeps its operand's origin (below), also for a producers-only recovery.
        | _ when
            recovery.ProducersOnly
            && not constructedAggregate
            && not (isStoredPlace value)
            && not (
                match value.Kind with
                | MirBinary(_, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice), _) -> true
                | _ -> false
            )
            ->
            found.Add(value, prefix, selection, at |> Option.map DefinedAt |> Option.defaultValue RootOrigin)
        | None, _ when carriesOperationBacking.IsSome ->
            recoverOperationBacking
                recovery
                value
                operatorValue
                carriesOperationBacking.Value
                push
                (prefix, selection, at, fallback)
        | _, MirBinary(operand, MirMutableSpanSlice, _) ->
            recoverExclusiveSubslice recovery value operand (prefix, selection, at, fallback, visiting)
        | _, MirBinary(operand, (MirSpanPrefix | MirSpanSuffix | MirSpanSlice), _) ->
            // Shared partitions preserve external backing, not the storage of
            // the input descriptor. Recover its reaching origin at this point:
            // same-input narrowing is legal, foreign/local origins still flow
            // to the independent Change-store and escape checks.
            push (operand, prefix, selection)
        | _, MirBinary(_, MirMutableSpanGetDisjointMut, _) ->
            found.Add(value, prefix, selection, recoveredAt fallback at)
        | Some(operand, _, path), _ ->
            recoverCompilerKnownView recovery value operand path (prefix, selection, at, fallback, visiting)
        | _, MirBinary(_, MirMutableSpanSplitAt, _) -> found.Add(value, prefix, selection, recoveredAt fallback at)
        // EB(C) (C1, change A): a creation is no origin of its elements (bufferOnly): they hold
        // only what its sources (an initializer's results) and later writes put there.
        | _ when not transfers.IsEmpty || not priorPayloads.IsEmpty || bufferOnly.IsSome ->
            if reportsCall value && bufferOnly.IsNone then
                found.Add(value, prefix, selection, recoveredAt fallback at)

            recoverCallSources recovery value transfers priorPayloads (prefix, selection, at, fallback, visiting)
        // An allocator source is a physical value too. Recover its reaching
        // parameter/store before reporting a scalar leaf; replaying the same
        // load as a root producer would lose its authentic entry authority.
        | _ when reportsAllocator value && isStoredPlace value ->
            match value.Kind with
            | MirLoadLocal local -> recoverLoadedLocal recovery value local (prefix, selection, at, fallback, visiting)
            | _ -> recoverAggregate recovery value (prefix, selection, at, fallback, visiting)
        | _ when reportsCall value || reportsAllocator value ->
            found.Add(value, prefix, selection, recoveredAt fallback at)
        | _, MirLoadLocal local when canCarryBorrow Set.empty value.Type ->
            recoverLoadedLocal recovery value local (prefix, selection, at, fallback, visiting)
        | _ when canCarryBorrow Set.empty value.Type ->
            recoverAggregate recovery value (prefix, selection, at, fallback, visiting)
        | _ -> ()

    // A call's sources: the arguments its result carries (BA1 transfers, backing, the T2.12b
    // undescribed backing and failure backing) and, under FN2, the payload each Change token's
    // referent held before the call exchanged it, read where the call read it.
    and private recoverCallSources
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        transfers
        priorPayloads
        (prefix, selection, at, fallback, visiting)
        =
        if not (List.isEmpty transfers) then
            recoverTransfers recovery value transfers (prefix, selection, at, fallback, visiting)

        let producedAt =
            if Option.isSome at then
                valueProducerPoint recovery.Graph at value
            else
                at

        // The call's own write into the token's referent follows its read of the prior
        // payload (BP-R255): its other inputs are exempt from that read.
        let writtenArguments =
            match BorrowForms.call value with
            | ValueCall.DirectCall(_, arguments)
            | ValueCall.InterfaceCall(_, _, _, arguments, _) -> Some arguments
            | ValueCall.ScopeCall _
            | ValueCall.CallableCall _
            | ValueCall.InvokedCall _
            | ValueCall.NotACall -> None

        let exempt =
            Option.map2 (fun point arguments -> point, arguments) producedAt writtenArguments

        for operand in priorPayloads do
            recoverPayloadRead recovery false exempt (prefix, selection, producedAt, fallback, visiting) operand

    // The arguments a transferring call's result carries (BA1), each followed at the result
    // part's carrier: through the same path when the source part has the result part's
    // shape (sameShape), and as a whole otherwise (recoverCoarseTransfer, FR1 B4).
    and private recoverTransfers
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        transfers
        (prefix, selection, at, fallback, visiting)
        =
        let context = recovery.Facts

        // A transferring call read its arguments at its producing terminator, before a
        // Take there moved them (FR1 B2: `Box.Create(Node { Next: .Some(take tail) })`
        // read after the call found `tail` moved and lost what it carried). A point-free
        // recovery stays point-free: forwarding reads the argument places themselves.
        let producedAt =
            if at.IsSome then
                valueProducerPoint recovery.Graph at value
            else
                at

        let push (argument, prefix, selection) =
            pushStep recovery recovery.StepSite (argument, prefix, selection, producedAt, fallback, visiting)

        // The carrier the source part lands on: the selected part of the result, or the
        // rest of the result path below a shorter selection.
        let carrierOf resultPath =
            if startsWith resultPath selection then
                Some prefix
            else
                selectedCarrier prefix selection resultPath

        for resultPath, argument, argumentPath in transfers do
            if sameShape context value resultPath argument argumentPath then
                if startsWith resultPath selection then
                    push (argument, prefix, argumentPath @ List.skip resultPath.Length selection)
                else
                    carrierOf resultPath
                    |> Option.iter (fun prefix -> push (argument, prefix, argumentPath))
            else
                carrierOf resultPath
                |> Option.iter (fun carrier ->
                    recoverCoarseTransfer recovery producedAt visiting carrier argument argumentPath)

    // A transfer whose source part does not have the result part's shape (sameShape)
    // carries that part's dependencies as a whole: each origin its own recovery finds lands
    // on the carrier, never on a path of the source's type, which the result does not have
    // (FR1 B4). The nested walk inherits `visiting`, so a loop through the source stops.
    and private recoverCoarseTransfer
        (recovery: BorrowValueRecovery)
        at
        visiting
        carrier
        (argument: MirValue)
        argumentPath
        =
        let context = recovery.Facts

        let source =
            projectedValue context.Boundary.Calls.Definitions context.Boundary.FixedArrays argument argumentPath
            |> Option.defaultValue argument

        let whole =
            recoverValuesWith
                recovery.Flattened
                recovery.DerivedJoins
                visiting
                context
                recovery.AllocationBackingOnly
                recovery.FollowsViewedBacking
                recovery.ProducersOnly
                recovery.ReportsCall
                recovery.ActiveFunctions
                recovery.Work
                recovery.Graph
                at
                recovery.ReadPoint
                source

        for nested, _, nestedSelection, origin in whole do
            recovery.Found.Add(nested, carrier, nestedSelection, origin)

    // An operation that backs its result (a retained claim, a weak reference, an
    // upgraded claim, a list taken over by an array, a Box's moved-out payload) names
    // its operand's allocation, and follows the operand when it preserves its payload.
    and private recoverOperationBacking
        (recovery: BorrowValueRecovery)
        (value: MirValue)
        operatorValue
        (backing: MirOperationBacking)
        push
        (prefix, selection, at, fallback)
        =
        let context = recovery.Facts
        let found = recovery.Found
        let canCarryBorrow _ typeId = carriesBacking recovery typeId
        let appendProjections = appendProjections context.Boundary.Calls.Definitions

        let path =
            match backing.ResultPath with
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
                || (backing.PreservePayloadDependencies && canCarryBorrow Set.empty value.Type)

            if followsOperand then
                MirOperation.valueClassification context.Boundary.Calls.Definitions operatorValue
                |> Option.iter (fun usage ->
                    if startsWith path selection then
                        push (usage.Operand, prefix, List.skip path.Length selection)
                    else
                        selectedCarrier prefix selection path
                        |> Option.iter (fun prefix -> push (usage.Operand, prefix, [])))
        | None -> ()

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

        let storedViewPaths = storedViewPaths (carriesBacking recovery) typeDefinitions None

        let found = recovery.Found

        let push (child, prefix, selection) =
            pushStep recovery recovery.StepSite (child, prefix, selection, at, fallback, visiting)

        // Backing recovery selects every carried field, including owners beside
        // views. Keeping the remaining aggregate as one entry source would replay
        // an overwritten view field through an unchanged sibling after a callback.
        let paths =
            typeAtPlace value.Type selection
            |> Option.map (storedViewPaths Set.empty)
            |> Option.defaultValue [ [] ]

        match at, paths with
        | Some _, paths when paths <> [ [] ] && not paths.IsEmpty ->
            for path in paths do
                push (value, prefix @ path, selection @ path)
        // A growing cycle through a recursive type is cut where it returns (RS1 Step 5),
        // keeping every loan the local can carry (FR1 B2): the local's whole value is
        // recovered once per load, without the cycle's selection, and each origin found
        // there lands on this value's carrier path. A list popped in a loop can hand any
        // node's view to the value, so no node's loan may be lost; making the load its own
        // origin issued none. The same growth met again inside that recovery stops.
        | Some at, _ when
            growthCycle typeDefinitions context.Boundary.FixedArrays visiting at local value.Type selection
            ->
            if recovery.Flattened.Add(recovery.Graph.FunctionBody.FunctionId, at, local) then
                let whole =
                    recoverValuesWith
                        recovery.Flattened
                        recovery.DerivedJoins
                        Set.empty
                        context
                        recovery.AllocationBackingOnly
                        recovery.FollowsViewedBacking
                        recovery.ProducersOnly
                        recovery.ReportsCall
                        recovery.ActiveFunctions
                        recovery.Work
                        recovery.Graph
                        (Some at)
                        recovery.ReadPoint
                        value

                for nested, _, nestedSelection, origin in whole do
                    found.Add(nested, prefix, nestedSelection, origin)
        // A load already expanded for the same carrier, selection and fallback (reached
        // again on another path, so with other `visiting` entries) adds nothing, in every
        // body, cyclic ones included. Its first expansion pushed every reaching definition
        // and mutation; a step that expansion later cut by `visiting` is an ancestor on its
        // path, whose own expansion pushed all of its definitions, so by induction over the
        // walk nothing reachable from the load is left out (the FR-14 revisit rule below).
        // Only a real expansion is recorded: a load cut by `visiting` or by a growth cycle
        // is not, so a later path still expands it. Without this, a chain of calls each
        // backed by two copies of the previous link (`let p2 = Choose(c, p1, p1)`) doubles
        // the work at every link; the pending-step `taken` set above cannot dedup a cyclic
        // body, where `visiting` cuts depend on the path (FfiTests alias-diamond-loop).
        | Some at, _ when
            not (Set.contains (at, local, selection) visiting)
            && recovery.Expanded.Add((at, local, prefix, selection, fallback))
            ->
            let definitions, unknown, incoming, mutations, _ =
                storesReaching recovery.Graph at local selection

            // An unknown reaching definition keeps every loan that reaches the loaded place
            // (FR1 B3). A path that meets a move of the local before any definition (a
            // container's rejected value, read on the rejection edge after the terminator
            // that took it) also follows the definitions the local held before that move, so
            // their loans stay. Every other producer of `unknown` (MirStoreRecovery.reaching)
            // leaves no loan unnamed: an unknown mutation keeps walking to the previous
            // definitions and reports its own stores (the mutations below, and the carriers a
            // retention puts into the local); a point without predecessors starts no
            // execution; and a path that reaches the local's declaration, storage end or
            // retirement, or the entry of a non-parameter, holds no value of it there, so it
            // carries no loan (verified MIR never loads a local on such a path: MIR032
            // availability and definite assignment are must-facts). The load stays an origin.
            let definitions =
                if unknown then
                    let moved, _, _, _, _ =
                        storesReachingThroughMoves context recovery.Graph at local selection

                    definitions
                    @ (moved
                       |> List.filter (fun definition -> not (List.contains definition definitions)))
                else
                    definitions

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
                    pushStep
                        recovery
                        recovery.StepSite
                        (initializer,
                         prefix,
                         selection,
                         Some definitionPoint,
                         Some(value, prefix, selection),
                         Set.add (at, local, selection) visiting)
                | None -> ()

            for mutationPoint, completed, _ in mutations do
                recoverCallbackStores recovery local (prefix, selection, at, fallback, visiting) mutationPoint completed

                if
                    recovery.Graph.FunctionBody.FunctionId <> context.Function.FunctionId
                    || recovery.AllocationBackingOnly
                then
                    recoverCallRetentions
                        recovery
                        local
                        value.Type
                        (prefix, selection, at, fallback, visiting)
                        mutationPoint

            if recovery.AllocationBackingOnly then
                recoverDerivedWrites recovery local fallback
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
        completed
        =
        let context = recovery.Facts
        let recoveryProblem = context.Problem

        let stores =
            callbackStores
                context
                recovery.AllocationBackingOnly
                recovery.ProducersOnly
                recovery.ReportsCall
                recovery.ActiveFunctions
                recovery.Work
                recovery.Graph
                mutationPoint
                (Some completed)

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
                                pushStep
                                    recovery
                                    recovery.StepSite
                                    (capture,
                                     prefix,
                                     projections @ originSelection @ suffix,
                                     Some mutationPoint,
                                     fallback,
                                     Set.add (at, local, selection) visiting)
                            | Some(prefix, suffix), CallerView view ->
                                pushStep
                                    recovery
                                    recovery.StepSite
                                    (view.Provenance,
                                     prefix,
                                     originSelection @ suffix,
                                     Some mutationPoint,
                                     fallback,
                                     Set.add (at, local, selection) visiting)
                            // An origin the caller cannot name (a view of a callee-local
                            // value, or of a capture through a computed operand) fails
                            // closed as the escape it may be.
                            | Some _, UnnamedOrigin ->
                                RecoveryProblem.setRule
                                    recoveryProblem
                                    (BorrowRecoveryFacts.violation
                                        context
                                        (BorrowedResultEscape BorrowEscapeWitness.unnamed)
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
        localType
        (prefix, selection, at: PointId, fallback, visiting)
        mutationPoint
        =
        let context = recovery.Facts
        let graph = recovery.Graph
        let instruction, roots = graph.Entries[mutationPoint]
        let terminator = DenseMap.tryFind mutationPoint graph.Terminators |> Option.flatten

        let argumentPlace =
            retentionTargetPlace graph.BlocksById (place context.Boundary.Calls.Definitions [])

        for signature, pairs, _, arguments in retainingCalls context.Boundary instruction roots terminator do
            for target, source in pairs do
                let item boundary =
                    BoundarySignature.item signature.HasReceiver boundary arguments

                match item target |> Option.bind argumentPlace, item source with
                | Some(destination: Place), Some value when destination.Root = local ->
                    match storedSelection prefix selection destination.Projections with
                    | Some(storePrefix, storeSelection) ->
                        // A retention between parts of the arguments keeps the source's
                        // whole value in the selected carrier, and so does one that adds the
                        // value as a part of the destination (an element a container keeps,
                        // BP-R160): the selection names the destination's shape, not the
                        // retained value's.
                        let destinationType =
                            typeAtPlace
                                context.Boundary.Calls.Definitions
                                context.Boundary.FixedArrays
                                localType
                                destination.Projections

                        let wholeValue = destinationType = Some value.Type

                        // A value added as one element of the destination (`outer.AddReserved(take
                        // inner)`) is that element: the selection past the element projection
                        // selects inside it (rev-c1-2 F2), so a nested collection keeps EB(C)'s
                        // element reading instead of its whole value.
                        let elementValue =
                            match storeSelection, destinationType with
                            | (RangeProjection _ | IndexProjection _ | AffineIndexProjection _ | AffineRangeProjection _) :: _,
                              Some container ->
                                let element =
                                    match Map.tryFind container context.Boundary.FixedArrays with
                                    | Some array -> Some array.ElementTypeId
                                    | None ->
                                        match
                                            Map.tryFind container context.Boundary.Calls.Definitions
                                            |> Option.map _.Kind
                                        with
                                        | Some(MirList element | MirOwnedArray element | MirSmallList(element, _, _)) ->
                                            Some element
                                        | _ -> None

                                element = Some value.Type
                            | _ -> false

                        let storeSelection =
                            if target.Path.IsEmpty && source.Path.IsEmpty && wholeValue then
                                storeSelection
                            elif target.Path.IsEmpty && source.Path.IsEmpty && elementValue then
                                List.tail storeSelection
                            else
                                []

                        pushStep
                            recovery
                            recovery.StepSite
                            (value,
                             storePrefix,
                             storeSelection,
                             Some mutationPoint,
                             fallback,
                             Set.add (at, local, selection) visiting)
                    | None -> ()
                | _ -> ()

    // BP-R211: what the body writes into a local's storage through a token derived from it
    // (`h.GetMutChecked(0).Replace(take t)`, `Put(token, take t)`) is no store of the local,
    // so storesReaching never names it, yet a value moved out of that storage later can be
    // it. The backing recovery of the local therefore joins, flow-insensitively, the
    // incoming value of every payload write and every store through a token (a field path
    // that passes a token-typed place: `a.B = t`, `holder.V.B = t`; a store that replaces a
    // held token, `holder.V = w`, writes the holder, not a referent), and every other input
    // of each call or closure that receives a token
    // (BorrowIssue.writeTokenRetentions' shape). Calls are read by their form, resolved or
    // not, so an unknown callable or interface call joins too. Only a direct token whose
    // element storage resolves to another storage-owning local is excluded; a token stored
    // into an aggregate or a container, captured, returned by an unknown call, or resolved
    // through another view joins (fail closed).
    //
    // The join lands on the whole carrier (the empty prefix), which every carrier path of
    // the local includes. It is computed once per query (BP-R238), not once per recovery: a
    // nested walk (a coarse transfer's source, a growth cut) starts a recovery of its own,
    // and a per-recovery join repeated the body scan and its walk at every nesting level,
    // exponentially in the number of writes. Each (body, local, fallback) is joined once in
    // a nested recovery of the query (joinDerivedWrites) and every requester receives its
    // origins. A nested walk of the join's own inputs that meets the local again receives
    // what the join found so far, and the join is then taken again until such a meeting adds
    // no origin: the origins only grow, within the finite origins of the body, and the
    // query's one work count and recovery nesting depth bound every pass (the located capacity
    // refusal, exceedRecovery). The key space is the
    // body's locals, so no growing carrier prefix can restart it (BP-R225).
    //
    // A view or token local owns no storage: what is written through it lands in its
    // referent's owner, whose own recovery (or, for a parameter's referent, the boundary's
    // write-token retentions) joins it, so a view local joins nothing here.
    and private recoverDerivedWrites (recovery: BorrowValueRecovery) local fallback =
        let graph = recovery.Graph

        if not (viewLocal recovery local) && recovery.DerivedWrites.Add((local, fallback)) then
            let joins = recovery.DerivedJoins
            let key = graph.FunctionBody.FunctionId, local, fallback

            let replay () =
                match joins.Joined.TryGetValue key with
                | true, (entries, _, _) ->
                    chargeJoinWork recovery.Facts (entries.Count + 1)

                    for entry in List.ofSeq entries do
                        if recovery.Replayed.Add entry then
                            recovery.Found.Add entry
                | false, _ -> ()

            // One computation of the join in the current pass: its origins only grow.
            let compute () =
                let entries, known, previous =
                    match joins.Joined.TryGetValue key with
                    | true, (entries, known, _) -> entries, known, true
                    | false, _ ->
                        ResizeArray<MirValue * PlaceProjection list * PlaceProjection list * RecoveredOrigin>(),
                        HashSet(HashIdentity.Structural),
                        false

                joins.Computing[key] <- false
                let added = joinDerivedWrites recovery local fallback |> List.filter known.Add
                entries.AddRange added
                joins.Joined[key] <- (entries, known, joins.Pass)
                let met = joins.Computing[key]
                joins.Computing.Remove key |> ignore

                // A requester of this pass that met the join while it was computed, or one of
                // an earlier pass, received fewer origins than it has now.
                if not added.IsEmpty && (previous || met) then
                    joins.Grew <- true

            match joins.Computing.TryGetValue key, joins.Joined.TryGetValue key with
            // Met again while it is computed (a nested walk of its own inputs reaching the local):
            // what the join found by the previous pass lands here.
            | (true, _), _ ->
                joins.Computing[key] <- true
                replay ()
            | (false, _), (true, (_, _, pass)) when pass = joins.Pass -> replay ()
            | _ ->
                // The outermost join of the query takes passes until none of its joins grows:
                // each pass recomputes every join it meets, and a join met while computed
                // receives the previous pass's origins. The origins only grow, within the body's
                // finite origins; the query's one work count and its recovery nesting depth bound
                // every pass (the located capacity refusal, exceedRecovery).
                if joins.Computing.Count = 0 then
                    let mutable settled = false

                    while not settled do
                        joins.Grew <- false
                        compute ()

                        settled <- not joins.Grew || recovery.Work.Value > QueryLimits.defaults.MaxMirWork

                        if not settled then
                            joins.Pass <- joins.Pass + 1
                else
                    compute ()

                replay ()

    // One pass of a local's derived-write join (recoverDerivedWrites): each joined input, at
    // its own point, is pushed into a nested recovery of the query, whose origins land on the
    // requesting recovery's whole carrier. The nested walk starts without the requester's
    // `visiting`, so its origins do not depend on which recovery took the join first, and
    // every later requester of the query receives the same origins.
    and private joinDerivedWrites (requester: BorrowValueRecovery) local fallback =
        let recovery = nestedRecovery requester
        recovery.DerivedWrites.Add((local, fallback)) |> ignore

        for point, (value: MirValue), site in derivedWriteInputs recovery local do
            if carriesBacking recovery value.Type then
                pushStep recovery site (value, [], [], Some point, fallback, Set.empty)

        runRecovery recovery

    // The body scan of a local's derived-write join: the incoming value of every payload write
    // and every store through a token that may reach the local's storage, and every other input
    // of each call or closure that receives such a token, each at its point: taken once per body
    // and local in a query, for every pass and nested walk of it (BP-R238).
    and private derivedWriteInputs (recovery: BorrowValueRecovery) local =
        let graph = recovery.Graph
        let key = graph.FunctionBody.FunctionId, local

        match recovery.DerivedJoins.Inputs.TryGetValue key with
        | true, inputs -> inputs
        | false, _ ->
            chargeJoinWork
                recovery.Facts
                (graph.FunctionBody.Blocks
                 |> List.sumBy (fun block -> block.Instructions.Length + 1))

            let inputs =
                // A retaining call on the local itself is a mutation of it, which its store
                // recovery already follows at its point (flow-sensitively).
                derivedWriteSites recovery local
                |> List.filter (fun (_, kind, _, _) -> kind <> RetainedValue)
                |> List.collect (fun (point, _, incoming, token) ->
                    // The token a site writes through, named only when it is a plain
                    // place (diagnostics only, beside the input it may store).
                    let site =
                        token
                        |> Option.bind (place recovery.Facts.Boundary.Calls.Definitions [])
                        |> Option.map (fun tokenPlace -> point, tokenPlace.Root)

                    incoming |> List.map (fun value -> point, value, site))

            recovery.DerivedJoins.Inputs[key] <- inputs
            inputs

    // The Change captures of each closure invoked at a mutation point: the callee, the
    // invoking body's destination place, and the origins the callee's parameter holds
    // at each of its exits, named in the invoking body (CallbackOrigin). `origins` runs
    // the callee's recovery, so a consumer checks recursion before calling it.
    and private callbackStores
        (context: BorrowRecoveryFacts)
        allocationBackingOnly
        producersOnly
        reportsCall
        activeFunctions
        (work: int ref)
        (graph: BorrowStoreGraph)
        mutationPoint
        completed
        =
        let place = place context.Boundary.Calls.Definitions
        let graphFor = graphFor context.Boundary context.Graphs

        let query =
            { Context = context
              AllocationBackingOnly = allocationBackingOnly
              ProducersOnly = producersOnly
              ReportsCall = reportsCall
              Work = work }

        let namedOrigins = callbackNamedOrigins query

        [ for target, captures in DenseMap.tryFind mutationPoint graph.Environments |> Option.defaultValue [] do
              match context.Boundary.Calls.BodyAt target with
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
                              let repeated = Dictionary<PointId, bool>()

                              [ for exitPoint in
                                    callbackExits context graph mutationPoint completed calleeGraph captures do
                                    let value =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let activeFunctions = Set.add target activeFunctions

                                    for found in
                                        recoverValues
                                            context
                                            allocationBackingOnly
                                            producersOnly
                                            reportsCall
                                            activeFunctions
                                            work
                                            calleeGraph
                                            (Some exitPoint)
                                            (Some exitPoint)
                                            value do
                                        yield!
                                            namedOrigins
                                                calleeGraph
                                                captureMap
                                                activeFunctions
                                                repeated
                                                Set.empty
                                                (Some exitPoint)
                                                (Some exitPoint)
                                                found ]

                          yield target, destination, origins
                      | None -> ()
              | _ -> () ]


    // How a creator names what a closure body stored: a capture's own place, a view of
    // a capture the creator can rebuild, or nothing it can name.
    and private callbackNamed (query: CallbackOriginQuery) calleeGraph (captureMap: Map<LocalId, MirValue>) origin =
        let context = query.Context
        let place = place context.Boundary.Calls.Definitions
        let callerView = callerView (compilerKnownLoan context.Boundary.Calls.Definitions)

        match place [] origin with
        | Some source when captureMap.ContainsKey source.Root ->
            CapturedSource(captureMap[source.Root], source.Projections)
        | _ ->
            match callerView calleeGraph (fun local -> Map.tryFind local captureMap) origin with
            | Some view -> CallerView { View = view; Provenance = view }
            | None -> UnnamedOrigin

    // A borrowing call's result names what it borrows, as a direct store of it does
    // (BorrowForwarding.storesBorrowedResult): a view argument's own origins at the
    // call; an owner argument's storage is unnamed (G2c4). `visited` stops a call that
    // reaches itself through its argument (a loop's `t = Slice(t)`): its other
    // reaching definitions are already recovered.
    and private callbackNamedOrigins
        (query: CallbackOriginQuery)
        calleeGraph
        (captureMap: Map<LocalId, MirValue>)
        activeFunctions
        repeated
        visited
        point
        completedAt
        (origin, prefix, selection, recovered)
        =
        let context = query.Context
        let work = query.Work
        let reportsCall = query.ReportsCall
        let allocationBackingOnly = query.AllocationBackingOnly
        let producersOnly = query.ProducersOnly
        let named = callbackNamed query
        let namedOrigins = callbackNamedOrigins query

        let operationBacked (graph: BorrowStoreGraph) (value: MirValue) =
            let operatorValue =
                checkedPredecessorValue graph.BlocksById value |> Option.defaultValue value

            MirOperation.valueClassification context.Boundary.Calls.Definitions operatorValue
            |> Option.exists (fun usage -> usage.Classification.Backing.IsSome)

        let point =
            match recovered with
            | DefinedAt at -> Some at
            | RootOrigin
            | EntryOrigin -> point

        // An argument's passing form is how a call receives the value, not part of it: a
        // retained or borrowed argument (`l.AddReserved(a.AsSpan())`, `Id(a.AsSpan())`) is
        // named as the value it passes, as a store of that value is (BP-R271).
        let origin =
            match BorrowForms.passing origin with
            | ValuePassing.PassedArgument(value = passed) -> passed
            | ValuePassing.NoPassingForm -> origin

        // Nested producer recovery shares this query's work charge. Acyclic
        // view chains also have a depth ceiling, rather than resetting the
        // recovery budget every time another callback-local view is followed.
        work.Value <- work.Value + 1

        match projectedBorrowedArguments context.Boundary calleeGraph origin, point with
        | _ when
            work.Value > QueryLimits.defaults.MaxMirWork
            || Set.count visited >= QueryLimits.defaults.MaxDepth
            ->
            RecoveryProblem.set context.Problem
            <| Some "MIR061 callback origin recovery exceeds the bounded work or depth limit"

            [ UnnamedOrigin, prefix, selection ]
        | None, Some at when (compilerKnownLoan context.Boundary.Calls.Definitions origin).IsSome ->
            callbackViewOrigins
                query
                calleeGraph
                captureMap
                activeFunctions
                repeated
                visited
                at
                completedAt
                origin
                prefix
                selection
        | None, _ ->
            match named calleeGraph captureMap origin with
            // C33 (round-1 F1): the backing recovery follows an operation that backs its
            // result (a retained claim) into its operand (recoverOperationBacking), so the
            // operation names no allocation of its own: its operand's origins stand for it.
            | UnnamedOrigin when allocationBackingOnly && operationBacked calleeGraph origin -> []
            // In the backing recovery, a producer the closure body built (a fresh aggregate
            // stored into a Change capture), or a call result of the closure body that a
            // creator-side reading reported, is nothing the invoking body can interpret: it
            // names the allocation backing the value carries instead, recovered through the
            // same body with no call reported (its transfers, backed and undescribed
            // arguments, BA1/G10B).
            | UnnamedOrigin when
                allocationBackingOnly
                && (producersOnly || (resultCall context.Boundary calleeGraph origin).IsSome)
                && point.IsSome
                && not (Set.contains (point.Value, origin) visited)
                ->
                let at = point.Value
                let visited = Set.add (at, origin) visited

                [ for nested in
                      recoverValues
                          context
                          allocationBackingOnly
                          false
                          (fun _ -> false)
                          activeFunctions
                          work
                          calleeGraph
                          (Some at)
                          (Some at)
                          origin do
                      for named, _, nestedSelection in
                          namedOrigins
                              calleeGraph
                              captureMap
                              activeFunctions
                              repeated
                              visited
                              (Some at)
                              completedAt
                              nested do
                          yield named, prefix, nestedSelection ]
            | named -> [ named, prefix, selection ]
        | Some _, Some at when Set.contains (at, origin) visited -> []
        | Some arguments, Some at ->
            let visited = Set.add (at, origin) visited

            [ for (argument: MirValue) in arguments do
                  if canCarryView context argument.Type then
                      for nested in
                          recoverValues
                              context
                              allocationBackingOnly
                              producersOnly
                              reportsCall
                              activeFunctions
                              work
                              calleeGraph
                              (Some at)
                              (Some at)
                              argument do
                          for named, _, nestedSelection in
                              namedOrigins
                                  calleeGraph
                                  captureMap
                                  activeFunctions
                                  repeated
                                  visited
                                  (Some at)
                                  completedAt
                                  nested do
                              yield named, prefix, nestedSelection
                  else
                      // A view of an owner's storage (the closure's own or a captured
                      // one) has no loan this body can issue: the closure's own check
                      // rejects it (BorrowForwarding.storesBorrowedResult); fail closed.
                      yield UnnamedOrigin, prefix, [] ]
        | Some _, None -> [ UnnamedOrigin, prefix, selection ]

    // A compiler-known view a closure body produced: its operand is read where the view
    // was produced, and the creator names the view rebuilt over that operand's origins.
    and private callbackViewOrigins
        (query: CallbackOriginQuery)
        calleeGraph
        (captureMap: Map<LocalId, MirValue>)
        activeFunctions
        repeated
        visited
        at
        completedAt
        (origin: MirValue)
        prefix
        selection
        =
        let context = query.Context
        let place = place context.Boundary.Calls.Definitions
        let callerView = callerView (compilerKnownLoan context.Boundary.Calls.Definitions)
        let work = query.Work
        let reportsCall = query.ReportsCall
        let named = callbackNamed query
        let namedOrigins = callbackNamedOrigins query

        // The operand is read where this view was produced. A capture may
        // already have been replaced earlier in this callback; mapping its
        // entry value directly would resurrect that previous referent.
        let view =
            match origin.Kind with
            | MirUnary(operation, operand) ->
                Some(
                    operand,
                    fun value ->
                        { origin with
                            Kind = MirUnary(operation, value) }
                )
            | MirBinary(operand, operation, other) when calleeFree other ->
                Some(
                    operand,
                    fun value ->
                        { origin with
                            Kind = MirBinary(value, operation, other) }
                )
            | _ -> None

        match view with
        | Some _ when Set.contains (at, origin) visited -> []
        | Some(operand, rebuild) ->
            let visited = Set.add (at, origin) visited

            let physicalView =
                match place [] operand, completedAt with
                | Some source, Some completed when captureMap.ContainsKey source.Root ->
                    let reaching = storesReaching context calleeGraph at source.Root source.Projections
                    let definitions, unknown, _, mutations, _ = reaching

                    let repeatable =
                        (definitions
                         |> List.exists (fun (point, _, _) -> pointRepeats context.Problem repeated calleeGraph point))
                        || (mutations
                            |> List.exists (fun (point, _, _) ->
                                pointRepeats context.Problem repeated calleeGraph point))

                    if
                        not unknown
                        && not repeatable
                        && reaching = storesReaching context calleeGraph completed source.Root source.Projections
                    then
                        callerView calleeGraph (fun local -> Map.tryFind local captureMap) origin
                    else
                        None
                | _ -> None

            let operands =
                recoverValues context true true reportsCall activeFunctions work calleeGraph (Some at) (Some at) operand

            match physicalView with
            // A view of a captured owner (an array captured by reference) borrows
            // that owner's storage, which carries no origin of its own: the creator
            // names it as the same view of its captured place, so it issues that
            // place's loan into the destination (callbackStoredViews), exactly the
            // view BorrowForwarding admits through creatorNamesView.
            | Some view when operands.IsEmpty && not (canCarryLoan context Set.empty operand.Type) ->
                [ CallerView { View = view; Provenance = view }, prefix, selection ]
            | _ when operands.IsEmpty -> [ UnnamedOrigin, prefix, selection ]
            | _ ->
                [ for nested in operands do
                      for named, nestedPrefix, nestedSelection in
                          namedOrigins
                              calleeGraph
                              captureMap
                              activeFunctions
                              repeated
                              visited
                              (Some at)
                              completedAt
                              nested do
                          let value =
                              if not nestedPrefix.IsEmpty then
                                  None
                              else
                                  match named with
                                  | CapturedSource(capture, path) ->
                                      projectedValue
                                          context.Boundary.Calls.Definitions
                                          context.Boundary.FixedArrays
                                          capture
                                          (path @ nestedSelection)
                                  | CallerView value ->
                                      projectedValue
                                          context.Boundary.Calls.Definitions
                                          context.Boundary.FixedArrays
                                          value.Provenance
                                          nestedSelection
                                  | UnnamedOrigin -> None

                          yield
                              value
                              |> Option.map (fun operand ->
                                  let provenance = rebuild operand

                                  CallerView
                                      { View = physicalView |> Option.defaultValue provenance
                                        Provenance = provenance })
                              |> Option.defaultValue UnnamedOrigin,
                              prefix,
                              selection ]
        | None -> [ named calleeGraph captureMap origin, prefix, selection ]

    /// The borrow values a root carries at one point (recoverValues).
    let internal recoverBorrowValues context reportsCall activeFunctions graph at readPoint root =
        recoverValues context false false reportsCall activeFunctions (ref 0) graph at readPoint root

    /// Reaching value producers, using the same stores, callback edges and path
    /// recovery as loan collection. Boundary rules interpret the whole producer.
    let internal recoverBoundaryValues context reportsCall activeFunctions graph at readPoint root =
        recoverValues context true true reportsCall activeFunctions (ref 0) graph at readPoint root

    /// The compiler-known views each closure invoked at a point stores from a capture
    /// into one of its Change captures (`chosen = (change right)[0..1]`), named in the
    /// invoking body: the destination place, the view, and its prefix and selection in
    /// the stored value (callbackStores). BorrowIssue issues their loans there (G2c).
    let internal callbackStoredViews context reportsCall (graph: BorrowStoreGraph) point completed =
        let activeFunctions = Set.singleton context.Function.FunctionId

        // Issue the stored view's producer once. Its operand may itself hold a
        // previously produced view, whose loan is supported through the immediate
        // descriptor rather than issued again into this destination.
        [ for target, destination, origins in
              callbackStores context false true reportsCall activeFunctions (ref 0) graph point completed do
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

    // What each closure invoked at a point stores into one of its Change captures whose
    // invoking-body place `outlives` names, read by the backing recovery (callbackStores):
    // the destination and each named origin, or None for a recursive invocation's stores.
    let private callbackStoredOrigins context (graph: BorrowStoreGraph) (outlives: Place -> bool) point completed =
        let activeFunctions = Set.singleton context.Function.FunctionId

        // The backing recovery follows callables and owners as well as views.
        [ for target, destination, origins in
              callbackStores context true false (fun _ -> false) activeFunctions (ref 0) graph point completed do
              // A recursive invocation's stores have no origin this body can follow.
              if outlives destination && Set.contains target activeFunctions then
                  yield destination, None
              elif outlives destination then
                  for named, prefix, selection in origins () do
                      yield destination, Some(named, prefix, selection) ]

    /// The captured values each closure invoked at a point stores into one of its Change
    /// captures whose invoking-body place `outlives` names (callbackStores): the
    /// destination and the capture's value, or None for an origin the invoking body
    /// cannot name. A compiler-known view of a capture is callbackStoredViews' (G2c2).
    let internal callbackStoredCaptures context (graph: BorrowStoreGraph) (outlives: Place -> bool) point completed =
        callbackStoredOrigins context graph outlives point completed
        |> List.choose (fun (destination, stored) ->
            match stored with
            | Some(CapturedSource(capture, path), prefix, selection) ->
                Some(destination, Some(capture, prefix, path @ selection))
            | Some(CallerView _, _, _) -> None
            | Some(UnnamedOrigin, _, _)
            | None -> Some(destination, None))

    /// The values each closure invoked at a point stores into one of its Change captures
    /// whose invoking-body place `outlives` names, as this body names them: a capture's
    /// value, or a compiler-known view of a capture rebuilt over the captured value
    /// (callerView), wherever the closure put it (a store, a retaining call's argument, a
    /// write through a token derived from the capture); None for an origin the invoking
    /// body cannot name. Each is checked as this body's own store of it (BP-R271).
    let internal callbackStoredValues context (graph: BorrowStoreGraph) (outlives: Place -> bool) point completed =
        callbackStoredOrigins context graph outlives point completed
        |> List.map (fun (destination, stored) ->
            match stored with
            | Some(CapturedSource(capture, _), _, _) -> destination, Some capture
            | Some(CallerView view, _, _) -> destination, Some view.View
            | Some(UnnamedOrigin, _, _)
            | None -> destination, None)

    /// The allocation backing a root carries: as recoverBorrowValues, and an undescribed
    /// call's result is also followed into its allocation-backed arguments (G10B).
    let internal recoverAllocationBacking context reportsCall activeFunctions graph at readPoint root =
        recoverValues context true false reportsCall activeFunctions (ref 0) graph at readPoint root

    /// recoverAllocationBacking with its query's diagnostics-only origin sites (C9
    /// bp-r211): for each origin a derived write contributed, the first write-token
    /// site (its point and the token's local) whose input contributed it. The walk is
    /// recoverAllocationBacking's exactly; only the recording beside it is read back.
    let internal recoverAllocationBackingWithSites
        context
        reportsCall
        activeFunctions
        graph
        at
        readPoint
        (root: MirValue)
        =
        let joins: DerivedWriteJoins =
            { Joined = Dictionary(HashIdentity.Structural)
              Computing = Dictionary(HashIdentity.Structural)
              Inputs = Dictionary(HashIdentity.Structural)
              OriginSites = Dictionary(HashIdentity.Structural)
              Depth = 0
              Pass = 0
              Grew = false }

        let entries =
            recoverValuesWith
                (HashSet())
                joins
                Set.empty
                context
                true
                (not (canCarryView context root.Type))
                false
                reportsCall
                activeFunctions
                (ref 0)
                graph
                at
                readPoint
                root

        entries, joins.OriginSites
