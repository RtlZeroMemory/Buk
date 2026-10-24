// What this file is:
// BorrowForwarding owns loan forwarding along reaching stores and closure environments.
// What it does:
// Forwards issued loans to the locals, fields and results that later hold the borrowed value, through calls, closure environments and same-authority pairs, and rejects provenance the facts cannot follow.
// Why and how:
// Carrier propagation must see every store that moves a borrowed value (D3 module 8). forwardLoans runs its stages in order over one ForwardingContext (BORROW-SPLIT-002): carrier propagation to a fixpoint, source expansion, the provenance-drop check, and per entry the materialization and retention-escape checks.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowForwarding =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowRecovery
    open BorrowIssue

    /// One function's forwarding stage: the facts it reads and the issue buffers it
    /// extends.
    type private ForwardingContext =
        { Origins: BorrowOriginFacts
          Recovery: BorrowRecoveryFacts
          State: BorrowCollectedLoans
          ClosureCaptures: Map<FunctionId, Set<LocalId>>
          BoundaryViewTypes: Set<TypeId>
          RepeatedAllocations: Dictionary<PointId, bool>
          Entries: (PointId * PointId option * MirInstruction option * MirValue list) list
          Retentions: CallRetention list
          InvokedEnvironments: DenseMap<PointId, (FunctionId * MirValue list) list>
          // recursionCut's result per carrier place: a pure function of the context's local
          // types (State.LocalTypes) and boundary type facts (Origins.Boundary.Calls
          // .Definitions, Origins.Boundary.FixedArrays); a context is built once per body
          // (forwardLoans) and never copied.
          RecursionCuts: Dictionary<Place, Place> }

    /// The carrier-propagation records one fixpoint shares: the (point, place, kind,
    /// carrier) of every loan issued before it, where carrier locals received each
    /// loan, and the carrier guards forwarding into a mutable union needs.
    type private CarrierPropagation =
        { Reissued: HashSet<PointId * Place * LoanKind * Place>
          StoreOwners: Map<LocalId, Place>
          RetainedRoots: Set<LocalId>
          CarrierGuards: ResizeArray<Place * PointId> }

    /// The retention rule of one function's writable parameters: the (Change
    /// parameter, source parameter) pairs its relations admit.
    type private RetentionCheck =
        { Context: ForwardingContext
          RetainedFrom: Set<LocalId * LocalId> }

    let private canCarryBorrow (recovery: BorrowRecoveryFacts) (_: Set<TypeId>) typeId = canCarryView recovery typeId

    let private borrowResultValues (context: ForwardingContext) at root =
        let recovery = context.Recovery
        let function' = recovery.Function
        let graphFor = graphFor recovery.Boundary recovery.Graphs
        let recoverBorrowValues = recoverBorrowValues recovery (fun _ -> false)
        recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') at at root

    let private directBorrowResultValues (context: ForwardingContext) point root =
        let recovery = context.Recovery
        let function' = recovery.Function
        let graphFor = graphFor recovery.Boundary recovery.Graphs
        let recoverBorrowValues = recoverBorrowValues recovery (fun _ -> false)
        recoverBorrowValues (Set.singleton function'.FunctionId) (graphFor function') None (Some point) root

    // The place a stored or retained value names (BP-R253): a lent element view
    // (`ItemsB(arr[i])`, BP-R243) names its array's whole place, as at the call boundary
    // (MirFacts.lentArgumentStorage); every other value names the place `place` gives it.
    let private storedPlace (origins: BorrowOriginFacts) (value: MirValue) =
        let typeDefinitions = origins.Boundary.Calls.Definitions

        let storage =
            lentArgumentStorage
                typeDefinitions
                origins.Blocks
                (fun local -> Map.tryFind local origins.Initializers)
                value

        place typeDefinitions [] (storage |> Option.defaultValue value)

    let private forwardingSource context (nested: MirValue) prefix selection =
        let place =
            BorrowAffine.argumentPlace
                context.Origins.Boundary.Calls.Definitions
                context.Origins.Blocks
                context.Origins.Affine

        match place [] nested with
        | Some source ->
            Some(
                { source with
                    Projections = source.Projections @ selection },
                prefix,
                true
            )
        | None ->
            let operatorValue =
                checkedPredecessorValue context.Origins.Blocks nested
                |> Option.defaultValue nested

            // A result that can carry no loan (a Copy payload moved out of a Box by
            // IntoInner) has nothing to forward; canCarryLoan is the owner of that gate.
            MirOperation.valueClassification context.Origins.Boundary.Calls.Definitions operatorValue
            |> Option.filter (fun _ -> canCarryLoan context.Recovery Set.empty nested.Type)
            |> Option.bind (fun usage ->
                usage.Classification.Backing
                |> Option.bind (fun backing ->
                    let resultPath =
                        match backing.ResultPath with
                        | DirectOperationResult -> Some []
                        | OptionPayloadOperationResult ->
                            appendProjections
                                context.Origins.Boundary.Calls.Definitions
                                nested.Type
                                OptionSemanticRoles.payloadPath
                                []

                    resultPath
                    |> Option.bind (selectedCarrier prefix selection)
                    |> Option.bind (fun resultPrefix ->
                        BorrowAffine.argumentPlace
                            context.Origins.Boundary.Calls.Definitions
                            context.Origins.Blocks
                            context.Origins.Affine
                            []
                            usage.Operand
                        |> Option.map (
                            compilerKnownLoanSource
                                (BorrowAffine.affineValueFor context.Origins.Blocks context.Origins.Affine)
                                operatorValue
                        )
                        |> Option.map (fun source -> source, resultPrefix, backing.PreservePayloadDependencies))))

    // An owner-creation result can carry loans through its existing BackedBy
    // transfer contract even when the nominal owner type is not itself a view.
    let private hasTransferredResult (context: ForwardingContext) (value: MirValue) =
        resolvedCall context.Origins value
        |> Option.exists (resultTransfers >> List.isEmpty >> not)

    let private placeType (context: ForwardingContext) (source: Place) =
        let origins = context.Origins

        let typeAtPlace =
            typeAtPlace origins.Boundary.Calls.Definitions origins.Boundary.FixedArrays

        Map.tryFind source.Root context.State.LocalTypes
        |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)

    // A carrier extended along a recursive storage type comes back to a type it already
    // passed (a loop's `cursor = .Some(Box.Create(Node { Next: take rest }))` puts a
    // carrier one node deeper on every turn, so propagation would not end). It is cut at
    // the first such return (the walker rule of RS1 Step 5; FR1 B2): the shorter place
    // holds every deeper node, so the loan stays on all of them.
    let private recursionCutOf (context: ForwardingContext) (carrier: Place) =
        match Map.tryFind carrier.Root context.State.LocalTypes with
        | None -> carrier
        | Some rootType ->
            let types =
                [ 0 .. carrier.Projections.Length ]
                |> List.map (fun length ->
                    payloadTypeAt
                        context.Origins.Boundary.Calls.Definitions
                        context.Origins.Boundary.FixedArrays
                        rootType
                        (List.take length carrier.Projections))

            let returned =
                types
                |> List.indexed
                |> List.tryPick (fun (index, typeId) ->
                    typeId
                    |> Option.bind (fun typeId -> List.take index types |> List.tryFindIndex ((=) (Some typeId))))

            match returned with
            | Some earlier ->
                { carrier with
                    Projections = List.take earlier carrier.Projections }
            | None -> carrier

    let private recursionCut (context: ForwardingContext) (carrier: Place) =
        match context.RecursionCuts.TryGetValue carrier with
        | true, cut -> cut
        | _ ->
            let cut = recursionCutOf context carrier
            context.RecursionCuts[carrier] <- cut
            cut

    let private needsCarrierGuard (context: ForwardingContext) local =
        BorrowPlaces.needsCarrierGuard
            context.Origins.Boundary.Calls.Definitions
            context.State.LocalTypes
            context.Recovery.MutableLocals
            local

    let private tracksMutableCarrier (context: ForwardingContext) local =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        not (context.Recovery.MutableLocals.Contains local)
        || (Map.tryFind local context.State.LocalTypes
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition -> definition.Kind = MirViewStruct || MirTypeKind.isUnion definition.Kind))

    let private carrierPropagation (context: ForwardingContext) : CarrierPropagation =
        let storeOwners = elementStoreOwners context.Origins context.Entries
        // A store that recovers a loan through a loaded local re-issues it for its
        // own carrier (collectLoans), killed where that store executes again. The
        // loaded local's loan is not forwarded into the same carrier: its kill sits
        // at the local's own issue, so the carrier would stay borrowed after it is
        // overwritten (a join store behind a failure edge) or be released while it
        // still holds an older iteration's view.
        let reissued =
            context.State.Issues
            |> Seq.collect (fun (issue, carriers) ->
                carriers
                |> Seq.map (fun carrier -> issue.Point, issue.Place, issue.Kind, carrier))
            |> HashSet

        // Collection initialized physical occurrences before issuing copied
        // capture guards. Forwarding extends that same occurrence inventory.
        context.State.CarrierOrigins <-
            { StoreAt = context.State.CarrierOrigins.StoreAt
              IssuedCarriers =
                Dictionary(
                    context.State.Issues
                    |> Seq.map (fun (issue, carriers) -> KeyValuePair(issue.Loan, List.ofSeq carriers))
                )
              ForwardedAt = Dictionary<LoanId * LocalId, HashSet<PointId>>()
              EnteredEdges = context.State.CarrierOrigins.EnteredEdges
              ForwardedEdges = Dictionary<LoanId * LocalId, HashSet<PointId * PointId>>() }

        { Reissued = reissued
          StoreOwners = storeOwners
          RetainedRoots =
            context.Retentions
            |> List.map (fun retention -> retention.Target.Root)
            |> Set.ofList
          CarrierGuards = ResizeArray<Place * PointId>() }

    let private reachesLoad (context: ForwardingContext) (_: CarrierPropagation) issue source at =
        carrierReaches context.Recovery context.State.CarrierOrigins issue source at

    // A raw pointer's loan reaches only carriers that can hold a view (the raw pointer):
    // collections, owners and claims that are only allocation-backed never carry it
    // (G10B, ruling B3). Every other loan, a closure's capture loans included, follows
    // any carrier.
    let private carriesLoan (context: ForwardingContext) (issue: LoanIssue) (carrier: Place) =
        not (context.State.RawPointerLoans.Contains issue.Loan)
        || (placeType context carrier |> Option.exists (canCarryView context.Recovery))

    // Keep every entering occurrence even when this loan already names the carrier.
    // A second store after an overwrite reintroduces its provenance.
    let private recordCarrier (context: ForwardingContext) point edge loan (carriers: ResizeArray<Place>) carrier =
        let added =
            if carriers.Contains carrier then
                false
            else
                carriers.Add carrier
                true

        let entered =
            match edge with
            | None ->
                let forwarded = context.State.CarrierOrigins.ForwardedAt

                match forwarded.TryGetValue((loan, carrier.Root)) with
                | true, points -> points.Add point
                | _ ->
                    forwarded.Add((loan, carrier.Root), HashSet [ point ])
                    true
            | Some edge ->
                let forwarded = context.State.CarrierOrigins.ForwardedEdges

                match forwarded.TryGetValue((loan, carrier.Root)) with
                | true, points -> points.Add edge
                | _ ->
                    forwarded.Add((loan, carrier.Root), HashSet [ edge ])
                    true

        added || entered

    // A stored value that holds closures carries the loans its captured places and
    // its copied closure-holding places carry (BA2), wherever it holds them. A
    // copy's capture loans themselves were issued again for it (collectLoans).
    // A retention's target keeps them too (CARRIED-LOAN-CONTAINERS-001), except a token
    // input's referent backing (ReferentBacking), which keeps no loan of the input's own
    // (OD2b): a callable it leads to is the callee's escape (incomingDependencies).
    let private closureSources (context: ForwardingContext) =
        (context.Entries
         |> List.choose (fun (point, _, instruction, _) ->
             match instruction with
             | Some(MirSnapshotLocal(target, value))
             | Some((MirInitializeLocal(target, value) | MirStoreLocal(target, value))) ->
                 Some(point, { Root = target; Projections = [] }, value)
             | _ -> None))
        @ (context.Retentions
           |> List.filter (fun retention -> retention.Keeps <> RetainedDependencies.ReferentBacking)
           |> List.map (fun retention -> retention.Point, retention.Target, retention.Value))
        |> List.choose (fun (point, target, value) ->
            match captureDependenciesAt context.Recovery context.Origins (Some point) value with
            | [] -> None
            | dependencies -> Some(point, target, dependencies))

    let private forwardClosureSources (context: ForwardingContext) closureSources =
        let carrierGuardIds = context.State.CarrierGuardIds
        let carriesLoan = carriesLoan context
        let mutable changed = false

        // A frame environment has no source place: its loan is issued to the store's
        // target directly (issueCaptureDependencies).
        let sourceOf dependency (issue: LoanIssue) =
            match dependency with
            | CapturedPlace(source, _)
            | SnapshotPlace source -> Some(source, true)
            | CopiedCallablePlace source -> Some(source, not (carrierGuardIds.Contains issue.Loan))
            | FrameEnvironment -> None

        for point, rebased, dependencies in closureSources do
            for readPoint, dependency in dependencies do
                for issue, carriers in context.State.Issues do
                    match sourceOf dependency issue with
                    | None -> ()
                    | Some(source, carried) ->
                        if
                            carried
                            && carriesLoan issue rebased
                            && carriers
                               |> Seq.exists (fun carrier ->
                                   (carries carrier source || carries source carrier)
                                   && (match dependency with
                                       | SnapshotPlace _
                                       | CapturedPlace(_, Take)
                                       | CopiedCallablePlace _ ->
                                           readPoint
                                           |> Option.forall (
                                               carrierReaches
                                                   context.Recovery
                                                   context.State.CarrierOrigins
                                                   issue
                                                   carrier
                                           )
                                       | CapturedPlace(_, Look)
                                       | CapturedPlace(_, Change)
                                       | FrameEnvironment -> true))
                        then
                            if recordCarrier context point None issue.Loan carriers rebased then
                                changed <- true

        changed

    let private forwardCarrier
        (context: ForwardingContext)
        (propagation: CarrierPropagation)
        (pointId: PointId)
        (readAt: PointId)
        (enteredEdge: (PointId * PointId) option)
        (afterPoint: PointId option)
        (issue: LoanIssue)
        (carriers: ResizeArray<Place>)
        (sourceCarrier: Place)
        (source: Place)
        (rebased: Place)
        =
        let rebased = recursionCut context rebased
        let reissued = propagation.Reissued
        let carrierGuards = propagation.CarrierGuards
        let mutable changed = false
        let heldToken = context.State.HeldTokenLoans.Contains issue.Loan

        let forwardedPlace =
            if heldToken && carries source sourceCarrier then
                { issue.Place with
                    Projections =
                        issue.Place.Projections
                        @ List.skip sourceCarrier.Projections.Length source.Projections }
                |> fun selected ->
                    if placeType context selected |> Option.isSome then
                        selected
                    else
                        issue.Place
            else
                issue.Place

        let reissuedHere =
            afterPoint
            |> Option.exists (fun point -> reissued.Contains(point, forwardedPlace, issue.Kind, rebased))

        if
            not reissuedHere
            && carriesLoan context issue rebased
            && reachesLoad context propagation issue source readAt
        then
            if heldToken then
                // A moved reborrow keeps its original source but gets the
                // destination store's lifetime. Replaying the source store
                // must not kill a token carried outside that iteration.
                afterPoint
                |> Option.iter (fun point ->
                    let state = context.State
                    let loan = LoanId.create state.NextLoan
                    state.NextLoan <- state.NextLoan + 1
                    state.CarrierGuardIds.Add loan |> ignore
                    state.HeldTokenLoans.Add loan |> ignore

                    state.Issues.Add(
                        { issue with
                            Loan = loan
                            Place = forwardedPlace
                            Point = point },
                        ResizeArray [ rebased ]
                    )

                    state.LoanKills.Add(loan, pointId)
                    state.SameAuthorityLoans.Add(issue.Loan, loan)
                    state.CarrierOrigins.IssuedCarriers[loan] <- [ rebased ]

                    enteredEdge
                    |> Option.iter (fun edge ->
                        state.CarrierOrigins.EnteredEdges[(loan, rebased.Root)] <- HashSet [ edge ])

                    reissued.Add(point, forwardedPlace, issue.Kind, rebased) |> ignore
                    changed <- true)
            else
                changed <- recordCarrier context pointId enteredEdge issue.Loan carriers rebased

                if needsCarrierGuard context rebased.Root then
                    afterPoint |> Option.iter (fun point -> carrierGuards.Add(rebased, point))

        changed

    let private forwardStores (context: ForwardingContext) (propagation: CarrierPropagation) =
        let place = place context.Origins.Boundary.Calls.Definitions
        let canCarryBorrow = canCarryBorrow context.Recovery
        let tracksMutableCarrier = tracksMutableCarrier context
        let directBorrowResultValues = directBorrowResultValues context
        let hasTransferredResult = hasTransferredResult context
        let retainedRoots = propagation.RetainedRoots
        let mutable changed = false

        let graph =
            graphFor context.Recovery.Boundary context.Recovery.Graphs context.Recovery.Function

        // A stored call result read its arguments at the producing terminator, before
        // that call consumed a Take argument or the store replaced its carrier.
        let rec readPoint pointId (value: MirValue) =
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested) -> readPoint pointId nested
            | _ -> valueProducerPoint graph (Some pointId) value |> Option.defaultValue pointId

        for pointId, afterPoint, instruction, _ in context.Entries do
            let stored =
                match instruction |> Option.bind MirInstruction.store with
                | Some(MirInstructionStore.WholeLocal(target, value))
                | Some(MirInstructionStore.SnapshotLocal(target, value)) -> Some(target, [], value, true)
                | Some(MirInstructionStore.Field(target, path, value)) ->
                    let owner =
                        Map.tryFind target propagation.StoreOwners
                        |> Option.defaultValue { Root = target; Projections = [] }

                    let path = owner.Projections @ (path |> List.map (snd >> FieldProjection))
                    Some(owner.Root, path, value, false)
                | None -> None

            match stored with
            | Some(target, targetPath, value, wholeStore) when
                (tracksMutableCarrier target
                 || context.State.HeldTokenLoans.Count > 0
                 || not retainedRoots.IsEmpty
                 || hasTransferredResult value)
                && (canCarryBorrow Set.empty value.Type
                    || hasTransferredResult value
                    || (MirOperation.valueClassification context.Origins.Boundary.Calls.Definitions value
                        |> Option.exists (fun usage -> usage.Classification.Backing.IsSome)))
                ->
                for nested, prefix, selection, _ in directBorrowResultValues pointId value do
                    match forwardingSource context nested prefix selection with
                    | Some(source, carrierPrefix, preservePayloadDependencies) ->
                        for issue, carriers in context.State.Issues |> Seq.toList do
                            for carrier in carriers |> Seq.toList do
                                // A mutable target is otherwise re-issued its loans by
                                // recovery at the store; loans a retention put on the
                                // source, which recovery cannot see, are forwarded.
                                let retainedBacking =
                                    preservePayloadDependencies
                                    || context.State.AllocationBackingLoans.Contains issue.Loan

                                let heldToken = context.State.HeldTokenLoans.Contains issue.Loan

                                if
                                    carrier.Root = source.Root
                                    && retainedBacking
                                    && (heldToken
                                        || (wholeStore
                                            && (tracksMutableCarrier target
                                                || retainedRoots.Contains carrier.Root
                                                || hasTransferredResult value)))
                                then
                                    let path = selectedCarrier carrierPrefix source.Projections carrier.Projections

                                    match path with
                                    | Some path ->
                                        let rebased =
                                            { Root = target
                                              Projections = targetPath @ path }

                                        if
                                            forwardCarrier
                                                context
                                                propagation
                                                pointId
                                                (readPoint pointId value)
                                                None
                                                afterPoint
                                                issue
                                                carriers
                                                carrier
                                                source
                                                rebased
                                        then
                                            changed <- true
                                    | None -> ()
                    | None -> ()
            | Some _
            | None -> ()

        // A retiring transfer moves the already-established dependencies of an
        // owner even when its nominal type is not itself a borrow descriptor.
        // Keep those carriers attached through ordinary result/catch/local handoffs.
        for pointId, afterPoint, instruction, _ in context.Entries do
            match instruction |> Option.bind MirInstruction.wholeDefinition with
            | Some(target, ({ Kind = MirTransfer(true, _, _) } as value)) ->
                match place [] value with
                | Some source ->
                    for issue, carriers in context.State.Issues |> Seq.toList do
                        for carrier in carriers |> Seq.toList do
                            if carrier.Root = source.Root then
                                selectedCarrier [] source.Projections carrier.Projections
                                |> Option.iter (fun path ->
                                    let rebased = { Root = target; Projections = path }

                                    if
                                        forwardCarrier
                                            context
                                            propagation
                                            pointId
                                            (readPoint pointId value)
                                            None
                                            afterPoint
                                            issue
                                            carriers
                                            carrier
                                            source
                                            rebased
                                    then
                                        changed <- true)
                | None -> ()
            | Some _
            | None -> ()

        changed

    // A retention's target keeps what its source argument's places carry, as
    // a store's target does; it adds to the container, so nothing is replaced.
    let private forwardRetentions (context: ForwardingContext) (propagation: CarrierPropagation) =
        let carriesLoan = carriesLoan context
        let directBorrowResultValues = directBorrowResultValues context
        let reachesLoad = reachesLoad context propagation
        let reissued = propagation.Reissued
        let changed = ref false

        // What the retention keeps (RetainedDependencies): a type-directed token retention
        // forwards only the loans its referent can hold.
        let kept (retention: CallRetention) (issue: LoanIssue) preservePayloadDependencies =
            let backing = context.State.AllocationBackingLoans.Contains issue.Loan

            match retention.Keeps with
            | RetainedDependencies.Everything -> preservePayloadDependencies || backing
            | RetainedDependencies.ViewLoans -> preservePayloadDependencies && not backing
            | RetainedDependencies.AllocationBacking
            | RetainedDependencies.ReferentBacking -> backing

        let forward (retention: CallRetention) source preservePayloadDependencies =
            for issue, carriers in context.State.Issues do
                if
                    kept retention issue preservePayloadDependencies
                    && carriesLoan issue retention.Target
                    && not (reissued.Contains(retention.IssuePoint, issue.Place, issue.Kind, retention.Target))
                    && carriers
                       |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)
                    && reachesLoad issue source retention.Point
                then
                    if recordCarrier context retention.Point None issue.Loan carriers retention.Target then
                        changed.Value <- true

        for retention in context.Retentions do
            match retention.Keeps with
            // Another token input: the allocation backing that the places it views carry
            // (its referent's container's and contents'), never its own loans (OD2b, rulings
            // BP-R75, BP-R82).
            | RetainedDependencies.ReferentBacking ->
                // The token's dropped-step place and its held places
                // (heldTokenPlacesOf): for a token held in another token's
                // referent only the held place's view walk reaches the referent
                // storage whose places carry the backing.
                let tokenPlaces =
                    (place context.Origins.Boundary.Calls.Definitions [] retention.Value
                     |> Option.toList)
                    @ heldTokenPlacesOf context.Origins retention.Value

                for token in tokenPlaces do
                    for viewed in viewedAliases context.Origins token do
                        forward retention viewed false
            | RetainedDependencies.Everything
            | RetainedDependencies.ViewLoans
            | RetainedDependencies.AllocationBacking ->
                for nested, prefix, selection, _ in directBorrowResultValues retention.Point retention.Value do
                    match forwardingSource context nested prefix selection with
                    | Some(source, _, preservePayloadDependencies) ->
                        forward retention source preservePayloadDependencies
                    | None -> ()

        changed.Value

    let private forwardInvokedCaptures (context: ForwardingContext) propagation invokedCaptureStores =
        let mutable changed = false

        for point, after, destination, stored in invokedCaptureStores do
            match stored with
            | Some(value, prefix, selection) ->
                match forwardingSource context value prefix selection with
                | Some(source, carrierPrefix, _) ->
                    for issue, carriers in context.State.Issues |> Seq.toList do
                        for carrier in carriers |> Seq.toList do
                            if carrier.Root = source.Root then
                                selectedCarrier carrierPrefix source.Projections carrier.Projections
                                |> Option.iter (fun path ->
                                    let target =
                                        { destination with
                                            Projections = destination.Projections @ path }

                                    if
                                        forwardCarrier
                                            context
                                            propagation
                                            point
                                            point
                                            (Some(point, after))
                                            (Some after)
                                            issue
                                            carriers
                                            carrier
                                            source
                                            target
                                    then
                                        changed <- true)
                | None -> ()
            // Unknown origins remain a recovery violation at their consumer.
            | None -> ()

        changed

    // Carrier propagation to a fixpoint, then the carrier guards it needs.
    let private propagateCarriers (context: ForwardingContext) =
        let state = context.State
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds

        let graph =
            graphFor context.Recovery.Boundary context.Recovery.Graphs context.Recovery.Function

        let invokedCaptureStores =
            context.Entries
            |> List.collect (fun (point, after, _, _) ->
                valueCompletions graph point after
                |> List.collect (fun completed ->
                    callbackStoredCaptures context.Recovery graph (fun _ -> true) point (Some completed)
                    |> List.map (fun (destination, stored) -> point, completed, destination, stored)))

        let propagation = carrierPropagation context
        let mutable changed = true
        let closureSources = closureSources context

        while changed do
            changed <- false

            if forwardClosureSources context closureSources then
                changed <- true

            if forwardStores context propagation then
                changed <- true

            if forwardRetentions context propagation then
                changed <- true

            if forwardInvokedCaptures context propagation invokedCaptureStores then
                changed <- true

        for carrier, issuePoint in propagation.CarrierGuards |> Seq.distinct do
            let guard = LoanId.create state.NextLoan
            state.NextLoan <- state.NextLoan + 1
            carrierGuardIds.Add guard |> ignore

            issues.Add(
                { Loan = guard
                  Place = carrier
                  Kind = SharedLoan
                  Point = issuePoint },
                ResizeArray [ carrier ]
            )

    // A place whose type is not a view (a struct, array, collection, owner or claim)
    // holds storage a loan of it borrows; a view's loan reborrows its referent.
    let private ownsStorage (context: ForwardingContext) (place: Place) =
        let origins = context.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let builtins = context.Recovery.Builtins

        placeType context place
        |> Option.exists (fun typeId ->
            typeId <> builtins.StringView
            && (match Map.tryFind typeId typeDefinitions with
                | Some definition ->
                    not (
                        definition.Kind = MirViewStruct
                        || MirFacts.isViewDescriptor definition.Kind
                        || (match definition.Kind with
                            | MirRawPointer _ -> true
                            | _ -> false)
                    )
                | None -> origins.Boundary.FixedArrays.ContainsKey typeId))

    // The place a loan of `kind` borrows as storage of its own. An exclusive loan of a place
    // holding a shared view (a Span, View or StringView slot: `change ts[k]` over an array of
    // spans) borrows the slot to replace its view; a shared view grants no exclusive
    // authority over its referent to reborrow, so the slot's carried loans stay with the
    // slot, which keeps carrying them.
    let private borrowsSlot (context: ForwardingContext) (kind: LoanKind) (place: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        ownsStorage context place
        || (kind = ExclusiveLoan
            && placeType context place
               |> Option.exists (fun typeId ->
                   typeId = context.Recovery.Builtins.StringView
                   || (match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
                       | Some(MirView _ | MirSpan _) -> true
                       | _ -> false)))

    // Source expansion owns its bounded cache; a stable owner array's issue is
    // re-sourced to its one stable source.
    let private expandForwardedSources (context: ForwardingContext) =
        let state = context.State
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let recoveryProblem = context.Recovery.Problem
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let isArrayPlace (source: Place) =
            placeType context source
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stablePlaceSources at (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId ->
                stableOwnerSources
                    context.Recovery
                    context.RepeatedAllocations
                    at
                    { Kind = MirLoadLocal source.Root
                      Type = typeId }
                    source.Projections)

        let descriptors = Dictionary<LoanId, Place>()

        let resourceStableArrays () =
            for index = 0 to issues.Count - 1 do
                let issue, carriers = issues[index]

                if isArrayPlace issue.Place then
                    // A store's loans name what its value read before the store retired
                    // or replaced that array (`P { V: arr.AsSpan(), A: take arr }`).
                    let readAt =
                        match Map.tryFind issue.Point state.CarrierOrigins.StoreAt with
                        | Some((store, _) :: _) -> store
                        | _ -> issue.Point

                    match stablePlaceSources readAt issue.Place with
                    | Some [ source ] ->
                        if not (descriptors.ContainsKey issue.Loan) then
                            descriptors[issue.Loan] <- issue.Place

                        issues[index] <- { issue with Place = source }, carriers
                    | _ -> ()

        // Candidate loans name stable storage before expansion copies their places.
        resourceStableArrays ()

        let imported =
            issues
            |> Seq.filter (fun (issue, _) -> not (carrierGuardIds.Contains issue.Loan))
            |> Seq.toList

        let guards =
            issues
            |> Seq.filter (fun (issue, _) -> carrierGuardIds.Contains issue.Loan)
            |> Seq.toList

        let forwardedNextLoan, forwardingProblem, backingNotKept =
            expandLoanSources
                (borrowsSlot context)
                (placeType context >> Option.isSome)
                (carrierReaches context.Recovery state.CarrierOrigins)
                state.CarrierOrigins
                issues
                imported
                guards
                (guards |> List.filter (fun (issue, _) -> state.CaptureLoans.Contains issue.Loan))
                (descriptors |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq)
                state.SameAuthorityLoans
                state.NextLoan
                recoveryProblem.Problem

        state.NextLoan <- forwardedNextLoan
        RecoveryProblem.set recoveryProblem forwardingProblem

        // BP-R232: a reborrow that cannot keep its referent's backing is rejected at that
        // reborrow as the escape it may be, instead of an internal error (never an acceptance).
        match backingNotKept, forwardingProblem with
        | Some(point, carrier, upstream), Some problem ->
            RecoveryProblem.setRule
                recoveryProblem
                { BorrowRecoveryFacts.violation
                      context.Recovery
                      (BorrowedResultEscape
                          { Value = Some carrier
                            Destination = EscapesUnnamed })
                      (BorrowRecoveryFacts.locationOf context.Recovery point) with
                    SourceLocal = Some upstream }
                problem
        | _ -> ()

        resourceStableArrays ()

    let private ordinaryTarget (context: ForwardingContext) target =
        match context.Origins.Boundary.Calls.FunctionAt target with
        | Some callee -> not callee.UnsafeCallerObligation
        | None ->
            Map.tryFind target context.Origins.Boundary.Calls.Imports
            |> Option.exists (fun callee ->
                not callee.UnsafeCallerObligation
                && callee.Ffi.IsNone
                && callee.ConcurrencyPrimitive.IsNone
                && callee.RuntimeLinkRole.IsNone)

    let private callDropsProvenance
        (context: ForwardingContext)
        ordinary
        ((_, resultType, _, _, arguments: MirValue list) as call)
        =
        // Dropped provenance is about borrows: an allocation-backed result that holds no
        // view takes its arguments' allocation backing by the caller default (G10B).
        let canCarryBorrow _ typeId = canCarryView context.Recovery typeId

        let carriesImportedLoan = carriesImportedLoan context.Recovery context.State.Issues
        let borrowedArguments = arguments |> List.filter carriesImportedLoan

        not borrowedArguments.IsEmpty
        && (not (describesResult call)
            && (canCarryBorrow Set.empty resultType
                // Ordinary safe bodies and nominal implementations independently
                // reject incoming backing stored into Change state below. A
                // borrowed field alone does not imply retention (Writer may only
                // update a counter). Keep the conservative rule for unsafe,
                // foreign and runtime boundaries, and keep result/overlap checks.
                || (not ordinary
                    && arguments
                       |> List.exists (fun argument ->
                           canCarryBorrow Set.empty argument.Type
                           && (match argument.Kind with
                               | MirPass(_, Change, _, _, _) -> borrowedArguments |> List.contains argument |> not
                               | MirPass(_, Take, _, _, _) -> false
                               | _ -> false)))))

    // A call that drops the provenance of a borrowed argument, or a boundary
    // relation that needs a dedicated import, is not yet admitted.
    let private rejectDroppedProvenance (context: ForwardingContext) =
        let function' = context.Recovery.Function
        let recoveryProblem = context.Recovery.Problem
        let directCall = directCall context.Origins.Boundary
        let terminatorCall = terminatorCall context.Origins.Boundary
        let ordinaryTarget = ordinaryTarget context
        let callDropsProvenance = callDropsProvenance context

        let ordinaryValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, _) -> ordinaryTarget target
            | MirInterfaceCall _ -> true
            | _ -> false

        let ordinaryTerminator =
            function
            | Some(MirInvoke(target, _, _, _))
            | Some(MirInvokeNoPanic(target, _, _))
            | Some(MirInvokePanic(target, _, _, _))
            | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> ordinaryTarget target
            | Some(MirInterfaceInvoke _)
            | Some(MirInterfaceInvokeNoPanic _)
            | Some(MirInterfaceInvokePanic _)
            | Some(MirInterfaceInvokeFailurePanic _) -> true
            | _ -> false

        for _, _, _, roots in context.Entries do
            let calls = roots |> List.collect values |> List.choose directCall

            if List.exists unsupportedBoundary calls then
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            else
                match
                    roots
                    |> List.collect values
                    |> List.tryPick (fun value ->
                        directCall value |> Option.filter (callDropsProvenance (ordinaryValue value)))
                with
                | Some call ->
                    RecoveryProblem.set recoveryProblem
                    <| Some
                        $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
                | None -> ()

        for block in function'.Blocks do
            match terminatorCall block.Terminator with
            | Some call when unsupportedBoundary call ->
                RecoveryProblem.set recoveryProblem
                <| Some "MIR061 boundary relation requires dedicated import"
            | Some call when callDropsProvenance (ordinaryTerminator block.Terminator) call ->
                RecoveryProblem.set recoveryProblem
                <| Some
                    $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
            | _ -> ()

    // Retention (CARRIED-LOAN-CONTAINERS-001): the (Change parameter, source
    // parameter) pairs the function's relations state or its body's published
    // contract infers (RelationDescriptor.retentions). A store into a Change
    // parameter's storage is admitted only from these sources.
    let private retentionCheck (context: ForwardingContext) : RetentionCheck =
        let function' = context.Recovery.Function

        let retainedFrom =
            RelationDescriptor.retentions (functionSignature function') function'.Relations
            |> List.choose (fun (target, source) ->
                Option.map2
                    (fun (targetParameter: MirParameter) (sourceParameter: MirParameter) ->
                        targetParameter.LocalId, sourceParameter.LocalId)
                    (BoundarySignature.item function'.HasReceiver target function'.Parameters)
                    (BoundarySignature.item function'.HasReceiver source function'.Parameters))
            |> Set.ofList

        { Context = context
          RetainedFrom = retainedFrom }

    // A parameter whose value a retention may keep at this place: a Take input's
    // supplied value, or a Look input's value or a view of the referent it carries.
    // A Look write token lends its referent for the call only (OD2b), so nothing
    // derived from it is retained.
    let private retainedSource (check: RetentionCheck) target (source: Place) =
        let typeDefinitions = check.Context.Origins.Boundary.Calls.Definitions
        let fixedArrays = check.Context.Origins.Boundary.FixedArrays
        let function' = check.Context.Recovery.Function
        let retainedFrom = check.RetainedFrom
        let typeAtPlace = typeAtPlace typeDefinitions fixedArrays

        let isLookRetainable (parameter: MirParameter) =
            parameter.Mode = Look
            && not (MirParameterPassing.writeToken typeDefinitions parameter.Type)
            && (match typeAtPlace parameter.Type source.Projections with
                | Some selectedType -> not (MirParameterPassing.writeToken typeDefinitions selectedType)
                | None -> false)

        retainedFrom.Contains(target, source.Root)
        && (function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && (parameter.Mode = Take || isLookRetainable parameter)))

    // CRS1: a Change parameter a retention into `target` names keeps there only its
    // allocation backing (an allocation-backed owner retained or moved out of it), which
    // the caller then carries in the target's container. Its storage, views and captures
    // stay escapes: the view and capture rules never read this admission, and the callable
    // rule reads it only for a stored value that can hold no view and no callable
    // (incomingDependencies' storesOnlyBacking).
    let private retainedBacking (check: RetentionCheck) target (source: Place) =
        let typeDefinitions = check.Context.Origins.Boundary.Calls.Definitions

        check.RetainedFrom.Contains(target, source.Root)
        && (check.Context.Recovery.Function.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && parameter.Mode = Change
                && not (MirParameterPassing.writeToken typeDefinitions parameter.Type)))

    // Whether a place names a parameter's carried value rather than its storage: its
    // type is a view (or StringView), so a loan of it borrows the referent.
    let private viewPlace (context: ForwardingContext) (source: Place) =
        let origins = context.Origins
        let builtins = context.Recovery.Builtins

        let typeAtPlace =
            typeAtPlace origins.Boundary.Calls.Definitions origins.Boundary.FixedArrays

        context.Recovery.Function.Parameters
        |> List.exists (fun parameter ->
            parameter.LocalId = source.Root
            && (typeAtPlace parameter.Type source.Projections
                |> Option.exists (fun typeId ->
                    typeId = builtins.StringView || context.BoundaryViewTypes.Contains typeId)))

    // A parameter whose storage a store writes: a Change parameter, or a Look write
    // token (whose referent storage outlives the call but retains nothing, OD2b).
    let private writableParameter (context: ForwardingContext) local =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        context.Recovery.Function.Parameters
        |> List.exists (fun parameter ->
            parameter.LocalId = local
            && (parameter.Mode = Change
                || (parameter.Mode = Look
                    && MirParameterPassing.writeToken typeDefinitions parameter.Type)))

    // Whether a written place lies under a write token a parameter holds (FR1 B1): a
    // field or element of the parameter, or the parameter itself, is a MutView or
    // MutableSpan strictly above the place, or is the place itself when `whole` (a store
    // through that token rather than one that rebinds it). Whatever the parameter's mode
    // (a Take aggregate holding a token, a Take or Look token), a store through the token
    // lands on the caller's referent, which outlives the call, and a write token retains
    // nothing (OD2b). Rebinding a Take parameter's own token field writes its storage.
    // The written place comes from the view walk (BorrowIssue.valueViews), whose places
    // keep Box payloads transparent (a moved-out payload continues in its operand's place,
    // FR1 B1-R3), so its prefixes are typed the same way (payloadTypeAt).
    let private parameterTokenPlace (context: ForwardingContext) whole (written: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let last =
            if whole then
                written.Projections.Length
            else
                written.Projections.Length - 1

        context.Recovery.Function.Parameters
        |> List.exists (fun parameter -> parameter.LocalId = written.Root)
        && [ 0..last ]
           |> List.exists (fun length ->
               Map.tryFind written.Root context.State.LocalTypes
               |> Option.bind (fun rootType ->
                   payloadTypeAt
                       typeDefinitions
                       context.Origins.Boundary.FixedArrays
                       rootType
                       (List.take length written.Projections))
               |> Option.exists (MirParameterPassing.writeToken typeDefinitions))

    // Whether a local is a write token: a store into it writes its referent.
    let private tokenLocal (context: ForwardingContext) local =
        Map.tryFind local context.State.LocalTypes
        |> Option.exists (MirParameterPassing.writeToken context.Origins.Boundary.Calls.Definitions)

    // The parameter a store into a local writes: the local itself, or the parameter
    // an exclusive view local was taken from (an element or field reached through a
    // checked index or a mutable view, `cells[0] = s`, `hs[1].Last = s`), or whose held
    // write token a token local writes through (`vh.V.Set(s)`, FR1 B1).
    let private writtenParameter (context: ForwardingContext) local =
        let written = viewedPlace context.Origins { Root = local; Projections = [] }

        if
            writableParameter context written.Root
            || (tokenLocal context local && parameterTokenPlace context true written)
        then
            Some written.Root
        else
            None

    // Whether a store into `local` on `written` lands under a parameter's write token: the
    // local is a token (the store writes its referent) or the written place lies strictly
    // under a token the parameter holds.
    let private throughParameterToken (context: ForwardingContext) local written =
        (tokenLocal context local && parameterTokenPlace context true written)
        || parameterTokenPlace context false written

    // Whether a loan of a parameter place borrows the referent the parameter's value
    // carries (a view, a view struct, StringView) rather than storage the parameter
    // owns (an array, a collection): only a referent may be retained.
    let private referentPlace (context: ForwardingContext) (source: Place) =
        let origins = context.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let builtins = context.Recovery.Builtins
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        context.Recovery.Function.Parameters
        |> List.exists (fun parameter ->
            parameter.LocalId = source.Root
            && (typeAtPlace parameter.Type source.Projections
                |> Option.exists (fun typeId ->
                    typeId = builtins.StringView
                    || (Map.tryFind typeId typeDefinitions
                        |> Option.exists (fun definition ->
                            definition.Kind = MirViewStruct || MirFacts.isViewDescriptor definition.Kind)))))

    // The parameter place a store into `destination` replaces: a view local's store lands
    // on the place it views.
    let private writtenPlace (context: ForwardingContext) (destination: Place) =
        let viewed =
            viewedPlace
                context.Origins
                { Root = destination.Root
                  Projections = [] }

        { viewed with
            Projections = viewed.Projections @ destination.Projections }

    // The destination in held-token form: the held-token place of the local a store
    // writes into (BorrowIssue.heldTokenPlacesOf), with the store's own projections
    // appended. A local with several held places (a join of copies) keeps the
    // dropped-step place, which names no token below its first (fail closed).
    let private heldWrittenPlace (context: ForwardingContext) (destination: Place) =
        match Map.tryFind destination.Root context.State.LocalTypes with
        | Some typeId ->
            let heldPlaces =
                heldTokenPlacesOf
                    context.Origins
                    { Kind = MirLoadLocal destination.Root
                      Type = typeId }
                |> List.distinct

            match heldPlaces with
            | [ held ] ->
                { held with
                    Projections = held.Projections @ destination.Projections }
            | _ -> destination
        | None -> destination

    // The held form of a store whose written (dropped-step) place is `written`:
    // the destination's held place when it names the same root, else the written
    // place itself. A token local with no held place (an element token bound
    // from a checked-index result, `p.S.GetMutChecked(0)`) must not degrade the
    // destination below the written place the view walk already resolved
    // (`p.S`), which names the token whose referent the caller retains into.
    let private heldDestination (context: ForwardingContext) (destination: Place) (written: Place) =
        let held = heldWrittenPlace context destination

        if held.Root = written.Root then held else written

    // Whether a borrowed place is exactly the parameter place the store replaces, holding a
    // single referent: a self reslice stored back (`out = Slice(out)`, G2c4) or a token
    // field narrowed in place (`t.Other = (change t.Other)[0..2]`, G4B2C) replaces the token
    // it reads, so the place keeps only what the caller lent it and no second copy remains.
    // A whole view struct holds separate referents, so only a view descriptor or
    // StringView place qualifies.
    let private ownReferent (context: ForwardingContext) (destination: Place) (source: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        source = destination
        && context.Recovery.Function.Parameters
           |> List.exists (fun parameter -> parameter.LocalId = source.Root)
        && placeType context source
           |> Option.exists (fun typeId ->
               typeId = context.Recovery.Builtins.StringView
               || Map.tryFind typeId typeDefinitions
                  |> Option.exists (fun definition -> MirFacts.isViewDescriptor definition.Kind))

    // The type at a place below a type, reading through a view's payload where its own
    // type has no such projection (`a.B` through `a: MutView[VW]`), and through Box payloads
    // as the view walk's places do (payloadTypeAt).
    let rec private referentTypeAt (context: ForwardingContext) typeId (projections: PlaceProjection list) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let fixedArrays = context.Origins.Boundary.FixedArrays

        match projections with
        | [] -> Some typeId
        | projection :: rest ->
            let definition = Map.tryFind typeId typeDefinitions

            let box, view =
                match definition with
                | Some { Kind = MirBox payload } -> Some payload, None
                | Some { Kind = MirView payload }
                | Some { Kind = MirMutView payload } -> None, Some payload
                | _ -> None, None

            match box with
            | Some payload ->
                if payload <> typeId then
                    referentTypeAt context payload projections
                else
                    None
            | None ->
                match typeAtPlace typeDefinitions fixedArrays typeId [ projection ], view with
                | Some next, _ -> referentTypeAt context next rest
                | None, Some payload ->
                    if payload <> typeId then
                        referentTypeAt context payload projections
                    else
                        None
                | None, None -> None

    // The write tokens on a place's path: each prefix length whose type is a MutView or
    // MutableSpan, with that type.
    let private tokenPrefixes (context: ForwardingContext) (place: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        match Map.tryFind place.Root context.State.LocalTypes with
        | Some rootType ->
            [ 0 .. place.Projections.Length ]
            |> List.choose (fun length ->
                referentTypeAt context rootType (List.take length place.Projections)
                |> Option.filter (MirParameterPassing.writeToken typeDefinitions)
                |> Option.map (fun typeId -> length, typeId))
        | None -> []

    // The types whose values can hold a write token, a type parameter or an erased interface
    // (MirFacts.typesHoldingAny): a token whose referent has such a type reaches storage other
    // than its own referent through it (z1, z2, ruling BP-R92).
    let private tokenHolders (context: ForwardingContext) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let tokens =
            typeDefinitions
            |> Map.toSeq
            |> Seq.map fst
            |> Seq.filter (MirParameterPassing.writeToken typeDefinitions)
            |> Set.ofSeq

        MirFacts.typesHoldingAny
            ignore
            typeDefinitions
            context.Origins.Boundary.FixedArrays
            (Set.union tokens context.Recovery.TypeParameters)

    // The types whose values can hold a type parameter or an erased interface: a token
    // whose referent has such a type reaches storage this body cannot name (fail closed).
    let private tokenUnknowns (context: ForwardingContext) =
        MirFacts.typesHoldingAny
            ignore
            context.Origins.Boundary.Calls.Definitions
            context.Origins.Boundary.FixedArrays
            context.Recovery.TypeParameters

    // Whether a token on the place's path has a referent that can hold a write token (or
    // whose referent type is unknown): the place then reaches storage that no single token's
    // referent names.
    let private throughNestedToken (context: ForwardingContext) (holders: Lazy<Set<TypeId>>) (place: Place) =
        tokenPrefixes context place
        |> List.exists (fun (_, token) ->
            match Map.tryFind token context.Origins.Boundary.Calls.Definitions with
            | Some { Kind = MirMutView payload }
            | Some { Kind = MirMutableSpan payload } -> holders.Value.Contains payload
            | _ -> true)

    // A write token reached from a parameter by a chain the caller can name step by step
    // (BORROW-CLOSEOUT-001 CLOSEOUT-C plain held tokens; BORROW-CLOSEOUT-002 phase 3,
    // CO-R158: nested chains and Change roots): product field steps (struct, view struct
    // or tuple), MutView referent steps and MutableSpan element steps, every intermediate
    // referent type known (no type parameter or erased interface in it), whose path (or
    // any part of it) the body never rebinds (no store at or above the innermost token's
    // prefix, no Change pass or closure capture of the holder above it). The root is a
    // Take or Change parameter, or a write-token parameter itself; a Look holder never
    // qualifies (SEM202 by contract). Its caller retains its other inputs and the
    // holder's other parts into that referent as it does for a top-level token
    // (BorrowIssue.writeTokenRetentions for Take holders; the backed_by reading in
    // BorrowIssue.contractRetained for Change holders), so a store through it, or a
    // source read through it, is the caller's to check. A chain through a span element
    // of a Take holder is not admitted: the caller names no element token of a consumed
    // aggregate (fail closed). A closure's captures and a cleanup's receiver are not
    // passed through a call, so neither qualifies.
    let private retainedChain (context: ForwardingContext) (unknowns: Lazy<Set<TypeId>>) (place: Place) length =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let fixedArrays = context.Origins.Boundary.FixedArrays
        let function' = context.Recovery.Function

        let rootParameter =
            function'.Parameters
            |> List.tryFind (fun parameter -> parameter.LocalId = place.Root)

        // Span element steps are caller-nameable only below a Change root (the backed_by
        // reading reaches the span's referent) or a token root (the token argument
        // itself is the writeTokenRetentions target).
        let elementSteps =
            rootParameter
            |> Option.exists (fun parameter ->
                parameter.Mode = Change
                || MirParameterPassing.writeToken typeDefinitions parameter.Type)

        // The prefix walks product fields and token referents only, in the step grammar
        // the caller's landing walk resolves (BorrowIssue.heldTokenPlace): a MutView
        // referent step consumes no projection, a MutableSpan element step consumes its
        // element projection (only where `elementSteps` admits it).
        let rec chain typeId (projections: PlaceProjection list) =
            match projections with
            | [] -> MirParameterPassing.writeToken typeDefinitions typeId
            | projection :: rest ->
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = MirMutView payload } ->
                    match typeAtPlace typeDefinitions fixedArrays typeId [ projection ] with
                    | Some next -> chain next rest
                    | None -> payload <> typeId && chain payload projections
                | Some { Kind = MirMutableSpan _ } ->
                    // An element step must end the chain at the element token: a token
                    // inside a span element's fields has no caller-named place (fail
                    // closed).
                    elementSteps
                    && rest.IsEmpty
                    && (match projection with
                        | IndexProjection _
                        | RangeProjection _
                        | AffineIndexProjection _
                        | AffineRangeProjection _ ->
                            typeAtPlace typeDefinitions fixedArrays typeId [ projection ]
                            |> Option.exists (fun next -> chain next rest)
                        | FieldProjection _
                        | CaseFieldProjection _ -> false)
                | Some({ Kind = MirStruct | MirViewStruct | MirTuple _ } as definition) ->
                    match projection with
                    | FieldProjection fieldId ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.FieldId = fieldId)
                        |> Option.exists (fun field -> chain field.Type rest)
                    | _ -> false
                | _ -> false

        let knownChain =
            tokenPrefixes context place
            |> List.forall (fun (_, token) ->
                match Map.tryFind token typeDefinitions with
                | Some { Kind = MirMutView payload }
                | Some { Kind = MirMutableSpan payload } -> not (unknowns.Value.Contains payload)
                | _ -> false)

        let rebound (prefix: PlaceProjection list) =
            let atOrAbove (projections: PlaceProjection list) =
                projections.Length <= prefix.Length
                && List.take projections.Length prefix = projections

            let holderAbove (value: MirValue) =
                BorrowPlaces.place typeDefinitions [] value
                |> Option.exists (fun source -> source.Root = place.Root && atOrAbove source.Projections)

            let rec rebinds (value: MirValue) =
                (match BorrowForms.passing value with
                 | ValuePassing.PassedArgument(_, Change, _, _, nested) -> holderAbove nested
                 | ValuePassing.PassedArgument _
                 | ValuePassing.NoPassingForm -> false)
                || (match BorrowForms.parts value with
                    | ValueParts.Captures captured ->
                        captured
                        |> List.exists (fun captured ->
                            BorrowPlaces.place typeDefinitions [] captured
                            |> Option.exists (fun source -> source.Root = place.Root))
                    | ValueParts.Wrapped _
                    | ValueParts.Product _
                    | ValueParts.NoParts -> false)
                || MirValue.children value |> List.exists rebinds

            function'.Blocks
            |> List.exists (fun block ->
                (block.Instructions
                 |> List.exists (fun instruction ->
                     let rebindsHere =
                         match instruction with
                         | MirInitializeLocal(local, _)
                         | MirStoreLocal(local, _) -> local = place.Root
                         | MirStoreField(local, path, _) ->
                             local = place.Root && atOrAbove (path |> List.map (snd >> FieldProjection))
                         | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                             captures |> List.exists (fun (local, _, _, _) -> local = place.Root)
                         | MirRegisterCleanup _
                         | MirDeclareLocal _
                         | MirSnapshotLocal _
                         | MirEvaluate _
                         | MirRunCleanups _
                         | MirRetireLocal _
                         | MirStorageDead _
                         | MirReserveArgument _
                         | MirReleaseArgument _
                         | MirStorageReclaim _
                         | MirCancellationSnapshot _
                         | MirSuspendPoint _ -> false

                     rebindsHere || MirInstruction.values instruction |> List.exists rebinds))
                || MirTerminator.blockValues block.Terminator |> List.exists rebinds)

        let prefix = List.take length place.Projections

        not function'.IsCleanup
        && not (Map.containsKey function'.FunctionId context.ClosureCaptures)
        && rootParameter
           |> Option.exists (fun parameter ->
               MirParameterPassing.writeToken typeDefinitions parameter.Type
               || parameter.Mode = Take
               || parameter.Mode = Change)
        && (Map.tryFind place.Root context.State.LocalTypes
            |> Option.exists (fun rootType -> chain rootType prefix))
        && knownChain
        && not (rebound prefix)

    // A place reached through the innermost token of a retained held-token chain: the
    // place's own deepest token prefix names its innermost token.
    let private retainedHeldToken (context: ForwardingContext) (unknowns: Lazy<Set<TypeId>>) (place: Place) =
        match tokenPrefixes context place |> List.tryLast with
        | Some(length, _) when length > 0 -> retainedChain context unknowns place length
        | _ -> false

    // A source place in the dropped-step form (`place` names a read through a held
    // token by the outer token alone) is retained when every token the read could
    // name below its deepest named token is a retained chain: each write-token path
    // of that token's referent type (BorrowIssue.writeTokenPaths, the landing walk's
    // own enumeration), or the named token itself when its referent holds no token.
    let private retainedThroughToken (context: ForwardingContext) (unknowns: Lazy<Set<TypeId>>) (source: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        match tokenPrefixes context source |> List.tryLast with
        | Some(length, tokenType) ->
            let prefix =
                { source with
                    Projections = List.take length source.Projections }

            match Map.tryFind tokenType typeDefinitions with
            | Some { Kind = MirMutView payload }
            | Some { Kind = MirMutableSpan payload } ->
                let paths = writeTokenPaths context.Origins payload

                let candidates =
                    if paths.IsEmpty then
                        [ prefix, length ]
                    else
                        paths
                        |> List.map (fun path ->
                            { prefix with
                                Projections = prefix.Projections @ path },
                            length + path.Length)

                candidates
                |> List.forall (fun (candidate, candidateLength) ->
                    retainedChain context unknowns candidate candidateLength)
            | _ -> false
        | None -> false

    // Whether a source lies in the storage a store through a token lands in, so no retention
    // is needed for it: the target parameter's own place, except for a store through a token
    // an aggregate holds (retainedHeldToken), where only the innermost token's own referent
    // qualifies; the holder's other parts are inputs like any other (their backing the caller
    // retains, BP-R176; their views and callables escape).
    let private ownStoreRoot (context: ForwardingContext) unknowns target (destination: Place) (source: Place) =
        source.Root = target
        && (destination.Root <> target
            || not (retainedHeldToken context unknowns destination)
            || (match tokenPrefixes context destination |> List.tryLast with
                | Some(length, _) ->
                    source.Projections.Length >= length
                    && List.take length source.Projections = List.take length destination.Projections
                | None -> false))

    // How a store through a write token lands (rulings BP-R46 B, BP-R89 to BP-R92;
    // phase 3 CO-R158 for retained chains). The caller retains its other arguments into
    // a top-level token parameter's referent (BorrowIssue.writeTokenRetentions), so a
    // store whose only token is that parameter, whose referent holds no token, is
    // `CallerRetained`; so is a store through a retained held-token chain
    // (retainedHeldToken: a token held inside an aggregate parameter, `vh.V`, or reached
    // through another token's referent, `a.B`), whose referent the caller retains into
    // by the same landing walk. Any other store through a token is `HeldToken` with the
    // token's path: no retention reaches that referent, so the store fails closed: only
    // a value read out of that same token's own referent, through no nested token, is
    // admitted. The token is the longest token-typed prefix of the written place (None
    // when the place cannot be typed: nothing is admitted).
    [<RequireQualifiedAccess>]
    type private TokenStore =
        | NotThroughToken
        | CallerRetained
        | HeldToken of token: PlaceProjection list option

    let private tokenStore (context: ForwardingContext) holders unknowns target throughToken (destination: Place) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let topLevelToken =
            context.Recovery.Function.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = target
                && MirParameterPassing.writeToken typeDefinitions parameter.Type)

        let tokens =
            if destination.Root = target then
                tokenPrefixes context destination
            else
                []

        if not throughToken then
            TokenStore.NotThroughToken
        elif
            topLevelToken
            && (tokens |> List.map fst) = [ 0 ]
            && not (throughNestedToken context holders destination)
        then
            TokenStore.CallerRetained
        elif destination.Root = target && retainedHeldToken context unknowns destination then
            TokenStore.CallerRetained
        else
            TokenStore.HeldToken(
                tokens
                |> List.tryLast
                |> Option.map (fun (length, _) -> List.take length destination.Projections)
            )

    // The source text of a held token's path below its holder parameter (`V`, `0`, `A.B`),
    // from the field names of the types along the path; an element is `[]`.
    let private tokenPathText (context: ForwardingContext) (destination: Place) (token: PlaceProjection list) =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        let rec fieldName visited typeId fieldId =
            match Map.tryFind typeId typeDefinitions with
            | Some definition when not (Set.contains typeId visited) ->
                match
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)
                    |> List.tryFind (fun field -> field.FieldId = fieldId)
                with
                | Some field -> Some field.Name
                | None ->
                    match definition.Kind with
                    | MirBox payload
                    | MirView payload
                    | MirMutView payload -> fieldName (Set.add typeId visited) payload fieldId
                    | _ -> None
            | _ -> None

        match Map.tryFind destination.Root context.State.LocalTypes with
        | Some rootType ->
            token
            |> List.indexed
            |> List.map (fun (index, projection) ->
                let owner = referentTypeAt context rootType (List.take index token)

                match projection, owner with
                | FieldProjection fieldId, Some owner
                | CaseFieldProjection(_, fieldId), Some owner ->
                    fieldName Set.empty owner fieldId |> Option.defaultValue "?"
                | _ -> "[]")
            |> String.concat "."
        | None -> ""

    // The input a leaf was read through (`source.GetChecked(0)`, then `r.State.Retain()`),
    // with the input place read: directly, through a view local of it, or through a local copy
    // of an input view (a `Span`), whose entry origin the recovery names at the leaf's
    // definition. The leaf is defined in this body, yet its allocation backing is that input's.
    let private inputRead (context: ForwardingContext) pointId origin (nested: MirValue) =
        let function' = context.Recovery.Function
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions

        let parameterOf (source: Place) =
            function'.Parameters
            |> List.tryFind (fun (parameter: MirParameter) -> parameter.LocalId = source.Root)
            |> Option.map (fun parameter -> parameter, source)

        compilerKnownOperandPlace
            typeDefinitions
            place
            (BorrowAffine.affineValueFor context.Origins.Blocks context.Origins.Affine)
            nested
        |> Option.toList
        |> List.collect (fun source ->
            let viewed = viewedPlace context.Origins { Root = source.Root; Projections = [] }

            [ source
              { viewed with
                  Projections = viewed.Projections @ source.Projections } ])
        |> List.tryPick parameterOf
        |> Option.orElseWith (fun () ->
            let at =
                match origin with
                | DefinedAt point -> point
                | _ -> pointId

            compilerKnownLoan typeDefinitions nested
            |> Option.bind (fun (operand, _, _) ->
                borrowResultValues context (Some at) operand
                |> List.tryPick (fun (view, _, selection, viewOrigin) ->
                    if viewOrigin = EntryOrigin then
                        storedPlace context.Origins view
                        |> Option.bind (fun source ->
                            parameterOf
                                { source with
                                    Projections = source.Projections @ selection })
                    else
                        None)))

    // FR-04: the type a selection into an input's storage reaches (an element read keeps what
    // the element keeps, not the input's own allocation); an unresolved step keeps the
    // input's type (fail closed).
    let private selectedElementType
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        typeId
        (selection: PlaceProjection list)
        =
        let step typeId projection =
            match projection with
            | IndexProjection _
            | RangeProjection _
            | AffineIndexProjection _
            | AffineRangeProjection _ ->
                match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
                | Some(MirList element)
                | Some(MirSpan element)
                | Some(MirMutableSpan element)
                | Some(MirOwnedArray element) -> Some element
                | _ -> Map.tryFind typeId fixedArrays |> Option.map _.ElementTypeId
            | FieldProjection _
            | CaseFieldProjection _ -> typeAtPlace typeDefinitions fixedArrays typeId [ projection ]

        selection
        |> List.fold
            (fun typeId projection -> typeId |> Option.bind (fun typeId -> step typeId projection))
            (Some typeId)
        |> Option.defaultValue typeId

    // A stored value that can hold neither a view nor a callable keeps, of a callable
    // it was computed through (a call's result is backed by the callee callable's
    // environment), only that environment's allocation backing: no capture and no loan
    // of it can be stored there. A Change input's retention covers that backing (CRS1,
    // ruling BP-R229): the caller carries the callable's captures through the
    // retention, so a scratch-allocated capture is rejected at the caller (SEM329).
    // Storing the callable itself, or a view, stays the capture and view rules' escape.
    let private storesOnlyBacking (recovery: BorrowRecoveryFacts) (value: MirValue) =
        not (canCarryView recovery value.Type)
        && not (recovery.CallableTypes.Contains value.Type)

    // Whether a value stored into a writable parameter holds a callable another
    // parameter supplied that no retention names (G2c2): it carries its caller's
    // capture loans, which this body cannot see, so a callable moved between two Change
    // parameters (directly, through a local or an aggregate) escapes as a view does
    // (BoundarySignature.isRetentionSource). The allocation-backing recovery follows
    // callables to the parameters they come from. A closure's captures stored into
    // each other are its creator's to check.
    // C33 (BA8, ruling BP-R21 B): allocation backing is a dependency too. A value that
    // carries another Change input's allocation backing (a Shared claim retained from
    // it, though it lends nothing of it, or an owner moved out of it) is derived from
    // that input, and a Change input is never a retention source, so storing it into
    // this Change input escapes: the caller cannot see that its container now lives in
    // the other argument's allocations (a scratch region's, c3). Whatever the source's
    // mode: a Look or Take input's allocation backing is kept only within the stated or
    // inferred retention (`retainedSource`), so a stated contract that does not name it
    // cannot hide the store (round-1 F2, ruling BP-R27).
    // A store through a write-token parameter (`slot.Replace(take next)`, throughToken with
    // the target a MutView or MutableSpan parameter) lands in the caller's referent, which
    // no contract can name as a retention target (OD2b): the caller's call retains every
    // argument into that referent (BorrowIssue.writeTokenRetentions, rulings BP-R46 B and
    // BP-R74), a callable with its capture loans included, and checks them there, so an
    // input's allocation backing or callable stored through it is admitted. Another token
    // input keeps only its referent's backing there (OD2b, ruling BP-R75): an owner or claim
    // moved or read out of it is admitted, a callable it leads to stays an escape, and so
    // does a callee-local region's backing (storesLocalAllocation).
    // A store through a token held inside an aggregate parameter (a Take struct or tuple,
    // `vh.V.Set(take h)`) or reached through another token's referent (`a.B.Set(take h)`,
    // a token whose referent holds tokens) has no caller retention (TokenStore.HeldToken,
    // rulings BP-R89 to BP-R92), so it fails closed. Only a value read out of that token's
    // own referent, through no nested token, is admitted; any other input's value (a sibling
    // field of the same aggregate, another token's referent) and any value this body read
    // through an input escapes, whatever retention, closure capture or contract it has, since
    // none of them reaches that referent. Likewise a value read through a token another
    // parameter holds inside an aggregate or through a nested token: the caller keeps only a
    // top-level token's own referent backing.
    // The result: each offending parameter, and whether the stored value is its callable.
    // CRS1's admission keeps a Change source's allocation backing only: a stored value
    // that also carries a loan of that source's storage (a lending item, a Span of its
    // buffer) is a view of it, which stays a callee escape (SEM351). An instance sees
    // that loan; a template whose stored value comes from an unselected slot does not,
    // and is decided at each instance (BP-R251a).
    let private lendsStorage (context: ForwardingContext) pointId value (source: Place) =
        let place = place context.Origins.Boundary.Calls.Definitions

        let storedRoots =
            borrowResultValues context (Some pointId) value
            |> List.choose (fun (nested, _, _, _) -> place [] nested)
            |> List.map _.Root
            |> Set.ofList

        context.State.Issues
        |> Seq.exists (fun (issue, carriers) ->
            (issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan)
            && issue.Place.Root = source.Root
            && carriers |> Seq.exists (fun carrier -> storedRoots.Contains carrier.Root))

    // A place under the held token itself, through no nested token: its own referent.
    let private ownTokenReferentPlace context holders target (heldToken: PlaceProjection list option option) heldDestination (source: Place) =
        source.Root = target
        && heldToken
           |> Option.flatten
           |> Option.exists (fun token ->
               source.Projections.Length >= token.Length
               && List.take token.Length source.Projections = token)
        && not (throughNestedToken context holders heldDestination)
        && not (throughNestedToken context holders source)

    // A source the caller's retention does not cover: read through a token held
    // inside an aggregate, or through a nested token, whose chain is not a retained
    // held-token chain. A Change-rooted chain source into a token referent stays
    // uncovered: no retention pair names a token-referent target, and the
    // writeTokenRetentions source list names no token a Change input holds (fail
    // closed); into a Change destination its backed_by pair covers it.
    let private uncoveredTokenSource
        (context: ForwardingContext)
        holders
        unknowns
        typeDefinitions
        (function': MirFunction)
        tokenReferent
        (source: Place)
        =
        let changeHolderRoot =
            function'.Parameters
            |> List.exists (fun parameter ->
                parameter.LocalId = source.Root
                && parameter.Mode = Change
                && not (MirParameterPassing.writeToken typeDefinitions parameter.Type))

        ((tokenPrefixes context source |> List.exists (fun (length, _) -> length > 0))
         || throughNestedToken context holders source)
        && not (
            retainedThroughToken context unknowns source
            && not (tokenReferent && changeHolderRoot)
        )

    // `heldDestination` is the destination in held-token form (BorrowIssue.heldTokenPlacesOf:
    // the steps through a held token kept), not the dropped-step form (`a.B` writes at
    // `a`): tokenStore classifies the store by the held form, so the innermost token it
    // names is the one whose referent the caller retains into.
    let private incomingDependencies
        (check: RetentionCheck)
        target
        throughToken
        (heldDestination: Place)
        pointId
        value
        =
        let context = check.Context
        let recovery = context.Recovery
        let function' = recovery.Function
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions
        let holders = lazy (tokenHolders context)
        let unknowns = lazy (tokenUnknowns context)

        let store = tokenStore context holders unknowns target throughToken heldDestination
        let tokenReferent = (store = TokenStore.CallerRetained)

        let heldToken =
            match store with
            | TokenStore.HeldToken token -> Some token
            | TokenStore.NotThroughToken
            | TokenStore.CallerRetained -> None

        let ownTokenReferent =
            ownTokenReferentPlace context holders target heldToken heldDestination

        let uncoveredSource =
            uncoveredTokenSource context holders unknowns typeDefinitions function' tokenReferent

        let closureCapturesOfThis =
            Map.tryFind function'.FunctionId context.ClosureCaptures
            |> Option.defaultValue Set.empty

        let capturedTogether (source: Place) =
            closureCapturesOfThis.Contains target
            && closureCapturesOfThis.Contains source.Root

        let graph = graphFor recovery.Boundary recovery.Graphs function'

        let inputRead = inputRead context pointId

        // Another token input a leaf was read through: a top-level token's referent backing
        // the caller retains (ruling BP-R75); only its callable escapes. A token held inside
        // another parameter, or a nested token, has no caller retention, so its allocation
        // backing escapes too (rulings BP-R91 n5, BP-R92).
        let tokenInput callable origin (nested: MirValue) =
            inputRead origin nested
            |> Option.filter (fun (parameter: MirParameter, source) ->
                not (ownStoreRoot context unknowns target heldDestination source)
                && holdsWriteToken context.Origins parameter.Type
                && (callable
                    || uncoveredSource source
                    || (not (MirParameterPassing.writeToken typeDefinitions parameter.Type)
                        && not (retainedHeldToken context unknowns source))))
            |> Option.map fst

        let lendsStorage = lendsStorage context pointId value

        recoverAllocationBacking
            recovery
            (fun _ -> false)
            (Set.singleton function'.FunctionId)
            graph
            (Some pointId)
            (Some pointId)
            value
        |> List.choose (fun (nested: MirValue, _, selection, origin) ->
            let callable = recovery.CallableTypes.Contains nested.Type

            let selectedType =
                selectedElementType typeDefinitions context.Origins.Boundary.FixedArrays nested.Type selection

            let allocationBacked = recovery.AllocationBackedTypes.Contains selectedType

            // A held token's referent keeps a parameter allocator's backing too: the caller
            // may pass a scratch allocator, and retains it nowhere there (z6).
            let heldAllocator = heldToken.IsSome && nested.Type = recovery.Builtins.Allocator

            if origin = EntryOrigin && (callable || allocationBacked || heldAllocator) then
                storedPlace context.Origins nested
                |> Option.bind (fun source ->
                    let source =
                        { source with
                            Projections = source.Projections @ selection }

                    let parameter =
                        function'.Parameters
                        |> List.tryFind (fun (parameter: MirParameter) -> parameter.LocalId = source.Root)

                    // A callable another token input leads to: a caller or a closure's
                    // creator retains only that token's referent backing (ruling BP-R75),
                    // never the capture loans of a callable kept there.
                    let tokenCallable =
                        tokenReferent
                        && callable
                        && parameter
                           |> Option.exists (fun parameter -> holdsWriteToken context.Origins parameter.Type)

                    if heldToken.IsSome then
                        // No retention reaches the held token's referent (BP-R89, BP-R92).
                        if ownTokenReferent source then
                            None
                        else
                            parameter |> Option.map (fun parameter -> parameter, callable)
                    elif
                        not (ownStoreRoot context unknowns target heldDestination source)
                        && (tokenCallable || not (capturedTogether source))
                        && not (retainedSource check target source)
                        && not (
                            (not callable || storesOnlyBacking recovery value)
                            && not tokenReferent
                            && retainedBacking check target source
                            && not (lendsStorage source)
                        )
                    then
                        parameter
                        |> Option.filter (fun _ -> not tokenReferent || tokenCallable || uncoveredSource source)
                        |> Option.map (fun parameter -> parameter, callable)
                    else
                        None)
            // Read through an input here and stored through a held token (BP-R91 n1, n3,
            // n4): nothing retains it there, unless it was read out of that token's own
            // referent.
            elif heldToken.IsSome && (callable || allocationBacked) then
                inputRead origin nested
                |> Option.filter (fun (_, source) -> not (ownTokenReferent source))
                |> Option.map (fun (parameter, _) -> parameter, callable)
            // Read through another token input here (`source.GetChecked(0)`, then a claim
            // or a callable of its element): its allocation backing is that token's
            // referent backing, which the caller retains (ruling BP-R75) for a top-level
            // token; a callable, or a token held inside an aggregate or nested, escapes.
            elif tokenReferent && (callable || allocationBacked) then
                tokenInput callable origin nested
                |> Option.map (fun parameter -> parameter, callable)
            else
                None)

    // A Change parameter that carries the allocation backing of a local allocator (a
    // scratch block's) outlives that allocation (G10B2), and one carrying a parameter
    // allocator's backing its contract does not retain breaks that contract
    // (G10B2B): the store or retention that
    // put an owner allocated there into the parameter escapes.
    let private storesLocalAllocation (check: RetentionCheck) parameterAllocationBacking target pointId =
        let context = check.Context
        let recovery = context.Recovery
        let function' = recovery.Function
        let issues = context.State.Issues
        let graph = graphFor recovery.Boundary recovery.Graphs function'

        issues
        |> Seq.exists (fun (issue, carriers) ->
            check.Context.State.AllocationBackingLoans.Contains issue.Loan
            && not (parameterAllocationBacking issue)
            && carriers
               |> Seq.exists (fun carrier ->
                   carrier.Root = target
                   && (((Map.tryFind issue.Point context.State.CarrierOrigins.StoreAt
                         |> Option.defaultValue []
                         |> List.contains (pointId, target))
                        && (match context.State.CarrierOrigins.IssuedCarriers.TryGetValue issue.Loan with
                            | true, initial -> initial |> List.exists (fun initial -> initial.Root = target)
                            | _ -> false))
                       || (match context.State.CarrierOrigins.ForwardedAt.TryGetValue((issue.Loan, target)) with
                           | true, entered -> entered.Contains pointId
                           | _ -> false))
                   && graph.Exits
                      |> List.exists (fun exit ->
                          carrierReaches recovery context.State.CarrierOrigins issue carrier exit)))

    // A closure stored into writable storage keeps its captured places borrowed: a
    // Look or Change capture refers to storage the store outlives. A copied
    // closure-holding place carries its closures' capture loans, unless it is a
    // retained source's value (a Take callable parameter); another parameter's
    // callable is incomingDependencies'.
    let private storesCaptureLoan (check: RetentionCheck) target closureCapturesOfThis issues carrierGuardIds (value: MirValue) =
        let context = check.Context

        let capturedTogether (source: Place) =
            closureCapturesOfThis |> Set.contains target && closureCapturesOfThis |> Set.contains source.Root

        captureDependencies context.Recovery context.Origins value
        |> List.exists (function
            | CapturedPlace(_, Take)
            | SnapshotPlace _ -> false
            | FrameEnvironment -> true
            | CapturedPlace(source, _) -> not (capturedTogether source)
            | CopiedCallablePlace source ->
                not (retainedSource check target source)
                && issues
                   |> Seq.exists (fun (issue, carriers) ->
                       carrierGuardIds.Contains issue.Loan
                       && carriers
                          |> Seq.exists (fun carrier -> carries carrier source || carries source carrier)))

    // A value stored into a writable parameter's storage (a field, element or whole
    // store, or a call's retention into it) keeps its dependencies past the call.
    // Each must be a retained source's value (above); an incoming borrow from any
    // other parameter, a view of local storage, a closure's capture or a loan of a
    // local escapes (SEM351). A local that received retentions stands for the
    // values retained into it (checked in turn).
    let rec private unretained
        (check: RetentionCheck)
        visited
        target
        (throughToken: bool)
        destination
        heldDestination
        pointId
        (value: MirValue)
        =
        let context = check.Context
        let origins = context.Origins
        let recovery = context.Recovery
        let function' = recovery.Function
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let issues = context.State.Issues
        let carrierGuardIds = context.State.CarrierGuardIds
        let closureCaptures = context.ClosureCaptures
        let retainedSource = retainedSource check
        let viewPlace = viewPlace context
        let referentPlace = referentPlace context
        let writableParameter = writableParameter context
        let storedValues = borrowResultValues context (Some pointId) value

        let storedPlaces incoming =
            storedValues
            |> List.choose (fun (nested, _, selection, origin) ->
                (if incoming = (origin = EntryOrigin) then
                     storedPlace origins nested
                 else
                     None)
                |> Option.map (fun source ->
                    { source with
                        Projections = source.Projections @ selection }))

        let closureCapturesOfThis =
            Map.tryFind function'.FunctionId closureCaptures
            |> Option.defaultValue Set.empty

        let capturedTogether (source: Place) =
            closureCapturesOfThis.Contains target
            && closureCapturesOfThis.Contains source.Root

        let unknowns = lazy (tokenUnknowns context)

        let storesIncomingBorrow =
            storedPlaces true @ storedPlaces false
            |> List.exists (fun source ->
                not (ownStoreRoot context unknowns target heldDestination source)
                && not (capturedTogether source)
                && viewPlace source
                && not (retainedSource target source))

        // A closure's view through one view capture stored into another capture stays
        // in the creating frame: the creator names it as the same view of the captured
        // value, issues its loan at each invocation (BorrowRecovery.callbackStoredViews)
        // and checks where it flows from there. A captured owner borrowed by reference
        // has the same named creator place; its scope and later uses bound that loan.
        let storesDirectBorrow =
            storedValues
            |> List.exists (fun (nested, prefix, selection, _) ->
                match compilerKnownLoan typeDefinitions nested with
                | Some(operand, _, path) ->
                    (appendProjections typeDefinitions nested.Type path []
                     |> Option.bind (selectedCarrier prefix selection)
                     |> Option.isSome)
                    && not (
                        place [] operand
                        |> Option.exists (fun source ->
                            (capturedTogether source
                             && creatorNamesView recovery closureCapturesOfThis nested)
                            || (referentPlace source
                                && (retainedSource target source || ownReferent context destination source)))
                    )
                | None ->
                    match nested.Kind with
                    | MirBinary(_, (MirMutableSpanSplitAt | MirMutableSpanGetDisjointMut), _) -> true
                    | _ -> false)

        // Only a writable parameter's storage, or a referent a parameter's write token
        // views, outlives the call. Local field stores are authenticated by carrier
        // liveness and returned-boundary checks.
        let writable = writableParameter target || throughToken

        // The allocation backing of a parameter's allocator outlives the body: the
        // caller supplies that allocator. A local may hold an owner allocated there; a
        // writable parameter only when the contract retains the allocator (G10B2B:
        // inferRetentions states it, and the caller's callRetentions issues its
        // scratch allocator's backing into the target).
        let parameterAllocationBacking (issue: LoanIssue) =
            check.Context.State.AllocationBackingLoans.Contains issue.Loan
            && (function'.Parameters
                |> List.exists (fun parameter -> parameter.LocalId = issue.Place.Root))
            && (not writable || retainedSource target issue.Place)

        let storesCarriedLoan =
            issues
            |> Seq.filter (fun (issue, _) -> not (parameterAllocationBacking issue))
            |> Seq.exists (fun (issue, carriers) ->
                carriers
                |> Seq.exists (fun carrier ->
                    storedPlaces false
                    |> List.exists (fun source ->
                        source.Root = carrier.Root
                        && selectCarrierPath source.Projections carrier.Projections |> Option.isSome
                        && carrierReaches recovery context.State.CarrierOrigins issue source pointId))
                && (carrierGuardIds.Contains issue.Loan
                    || not (
                        referentPlace issue.Place
                        && (retainedSource target issue.Place || ownReferent context destination issue.Place)
                    )))

        let storesCapture =
            storesCaptureLoan check target closureCapturesOfThis issues carrierGuardIds value

        (writable && storesIncomingBorrow)
        || storesDirectBorrow
        || storesCarriedLoan
        || (writable && storesCapture)
        || (writable
            && not (incomingDependencies check target throughToken heldDestination pointId value).IsEmpty)
        || (writable
            && storesRetainedValue
                check
                visited
                target
                throughToken
                destination
                heldDestination
                pointId
                (storedPlaces false))
        || (writable
            && storesBorrowedResult check visited target throughToken destination heldDestination pointId value)
        || (writable
            && storesLocalAllocation check parameterAllocationBacking target pointId)

    // A local that received retentions stands for the values retained into it: each is
    // checked as stored here in turn.
    and private storesRetainedValue
        (check: RetentionCheck)
        visited
        target
        throughToken
        destination
        heldDestination
        pointId
        (storedPlaces: Place list)
        =
        let context = check.Context
        let writableParameter = writableParameter context

        let graph =
            graphFor context.Recovery.Boundary context.Recovery.Graphs context.Recovery.Function

        storedPlaces
        |> List.map _.Root
        |> List.distinct
        |> List.filter (fun local -> not (writableParameter local) && not (Set.contains local visited))
        |> List.exists (fun local ->
            check.Context.Retentions
            |> List.filter (fun retention ->
                retention.Keeps <> RetainedDependencies.ReferentBacking
                && retention.Target.Root = local
                && storedPlaces
                   |> List.exists (fun source ->
                       source.Root = local
                       && MirStoreRecovery.originReaches
                           (fun at selection ->
                               storesReachingWithEntries
                                   context.Recovery
                                   graph
                                   [ retention.Point ]
                                   at
                                   local
                                   selection)
                           ((=) retention.Point)
                           (fun _ _ -> false)
                           pointId
                           source.Projections))
            |> List.distinctBy (fun retention -> retention.Point, retention.Value)
            |> List.exists (fun retention ->
                unretained
                    check
                    (Set.add local visited)
                    target
                    throughToken
                    destination
                    heldDestination
                    retention.Point
                    retention.Value))

    // A borrowing call's result stored here keeps what the call borrows (G2c3), as the
    // same result held in a local and stored from there does (storesCarriedLoan): a view
    // argument's referent is checked as a stored value; an owner argument's storage is
    // a view of it (storesDirectBorrow), an escape unless it is the target's own. A
    // captured owner's storage escapes too, as a compiler-known view of it does: its
    // creator has no loan of it to issue for the capture it lands in (G2c4).
    and private storesBorrowedResult
        (check: RetentionCheck)
        visited
        target
        throughToken
        destination
        heldDestination
        pointId
        value
        =
        let context = check.Context

        // A call result passed straight on (`l.AddReserved(ItemsB(b))`, a container
        // mutator's or a call's retained argument) is that result (BP-R256), as the same
        // result held in a local and passed from there is.
        let value =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(value = passed) -> passed
            | ValuePassing.NoPassingForm -> value

        // A projection of a call result (`Pk(a.AsSpan()).X`, a view read or Look pass of
        // one) keeps what the result lends at the paths its field selection overlaps
        // (BP-R265), read through the one projection chain (MirFacts.projectionChain). A
        // result path that names no place of the result type keeps its source (fail closed).
        // A projection that can hold no view keeps no borrow (BP-R254's plain-data reading).
        let value, selection =
            if canCarryBorrow context.Recovery Set.empty value.Type then
                projectionChain value
            else
                value, []

        let selection = selection |> List.map FieldProjection

        // A backed result is a transfer or an allocation's backing: the recovery follows
        // the first, storesLocalAllocation checks the second.
        match resolvedCall context.Origins value with
        | Some((_, resultType, _, _, _) as call) ->
            projectedResultBorrowSources context.Origins.Boundary.Calls.Definitions resultType selection call
            |> List.exists (fun argument ->
                if canCarryBorrow context.Recovery Set.empty argument.Type then
                    unretained check visited target throughToken destination heldDestination pointId argument
                else
                    storedPlace context.Origins argument
                    |> Option.exists (fun source ->
                        not (ownStoreRoot context (lazy (tokenUnknowns context)) target heldDestination source)))
        | None -> false

    let private rejectUnretainedStore
        (check: RetentionCheck)
        target
        throughToken
        written
        heldWritten
        pointId
        (value: MirValue)
        destination
        =
        let recovery = check.Context.Recovery
        let function' = recovery.Function
        let recoveryProblem = recovery.Problem

        if unretained check Set.empty target throughToken written heldWritten pointId value then
            // A stored closure whose environment lives in this frame is named as such (G12).
            let stored = valuePlaces recovery.Boundary.Calls.Definitions value

            let frameEnvironment =
                captureDependencies recovery check.Context.Origins value
                |> List.contains FrameEnvironment
                || check.Context.State.Issues
                   |> Seq.exists (fun (issue, carriers) ->
                       issue.Place = frameEnvironmentPlace
                       && carriers
                          |> Seq.exists (fun carrier ->
                              stored
                              |> List.exists (fun source ->
                                  carries carrier source
                                  && carrierReaches recovery check.Context.State.CarrierOrigins issue source pointId)))

            // A value that keeps another input's allocation backing lends nothing: its
            // escape names both inputs (C33, round-1 P1).
            let allocationBacking =
                if frameEnvironment || not (throughToken || writableParameter check.Context target) then
                    None
                else
                    incomingDependencies check target throughToken heldWritten pointId value
                    |> List.tryFind (fun (_, callable) -> not callable)
                    |> Option.map fst

            // A stored value backed by a scratch region of this body names the region (C33,
            // round-1 P1), as an exit past the region does.
            let localRegion =
                if frameEnvironment || allocationBacking.IsSome then
                    None
                else
                    check.Context.State.Issues
                    |> Seq.tryPick (fun (issue, carriers) ->
                        if
                            check.Context.State.AllocationBackingLoans.Contains issue.Loan
                            && (MirFacts.functionStructures () function').ScratchLocals.Contains issue.Place.Root
                            && carriers
                               |> Seq.exists (fun carrier ->
                                   stored
                                   |> List.exists (fun source ->
                                       carries carrier source
                                       && carrierReaches
                                           recovery
                                           check.Context.State.CarrierOrigins
                                           issue
                                           source
                                           pointId))
                        then
                            Some issue.Place.Root
                        else
                            None)

            // The place a plainly borrowed stored value borrows from: the first issued loan
            // (in issue order) whose carrier reaches the stored value (DIAG-003 item 10).
            let borrowedSource () =
                check.Context.State.Issues
                |> Seq.tryPick (fun (issue, carriers) ->
                    if
                        carriers
                        |> Seq.exists (fun carrier ->
                            stored
                            |> List.exists (fun source ->
                                carries carrier source
                                && carrierReaches recovery check.Context.State.CarrierOrigins issue source pointId))
                    then
                        Some issue.Place.Root
                    else
                        None)

            RecoveryProblem.setRule
                recoveryProblem
                { Rule =
                    match allocationBacking, localRegion with
                    | _ when frameEnvironment -> FrameEnvironmentEscape
                    | Some parameter, _ ->
                        if throughToken then
                            // Through a write token: no contract can name its referent (OD2b), so the
                            // escape names the token and its holder (rulings BP-R89, BP-R92).
                            let holders = lazy (tokenHolders check.Context)
                            let unknowns = lazy (tokenUnknowns check.Context)

                            let path =
                                match tokenStore check.Context holders unknowns target throughToken heldWritten with
                                | TokenStore.HeldToken(Some token) -> tokenPathText check.Context heldWritten token
                                | _ -> ""

                            let nested = throughNestedToken check.Context holders heldWritten

                            let holderMode =
                                function'.Parameters
                                |> List.tryFind (fun candidate -> candidate.LocalId = target)
                                |> Option.map _.Mode
                                |> Option.defaultValue Look

                            AllocationBackingEscape(ThroughWriteToken(target, path, nested, parameter.Mode, holderMode))
                        else
                            AllocationBackingEscape(IntoChangeInput(target, parameter.Mode))
                    | None, Some _ -> AllocationBackingEscape PastScratchRegion
                    | None, None ->
                        BorrowedResultEscape
                            { Value = stored |> List.tryHead |> Option.map _.Root
                              Destination = EscapesIntoPlace target }
                  FunctionId = function'.FunctionId
                  Location =
                    recovery.PointIds
                    |> Seq.tryFind (fun pair -> pair.Value = pointId)
                    |> Option.map _.Key
                  SourceLocal =
                    allocationBacking
                    |> Option.map _.LocalId
                    |> Option.orElse localRegion
                    |> Option.orElse (if frameEnvironment then None else borrowedSource ()) }
                $"MIR061 borrowed result cannot escape into {destination}"

    // A call result whose only dependency is the storage of this body's own allocator
    // parameters (`Inner(take a)` allocating in the caller-supplied `storage`) borrows
    // nothing the body owns: that storage outlives the body, so the result needs no
    // exact materialization (RuntimeCancellationTests box-in-box).
    let private backedOnlyByParameterAllocators
        (context: ForwardingContext)
        ((signature: BoundarySignature), _, relations, _, arguments: MirValue list)
        =
        let recovery = context.Recovery

        let parameterAllocator (source: BoundaryPlace) =
            source.Path.IsEmpty
            && (BoundarySignature.item signature.HasReceiver source arguments
                |> Option.exists (fun argument ->
                    argument.Type = recovery.Builtins.Allocator
                    && (place recovery.Boundary.Calls.Definitions [] argument
                        |> Option.exists (fun place ->
                            place.Projections.IsEmpty
                            && recovery.Function.Parameters
                               |> List.exists (fun parameter -> parameter.LocalId = place.Root)))))

        let results =
            RelationDescriptor.lending signature relations
            |> RelationDescriptor.relations
            |> List.choose (function
                | BackedBy({ Root = ResultRoot }, sources) -> Some(Some sources)
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> Some None
                | _ -> None)

        not results.IsEmpty
        && results
           |> List.forall (function
               | Some sources -> sources |> List.forall parameterAllocator
               | None -> false)

    let rec private materializedBorrowedCalls (context: ForwardingContext) (value: MirValue) =
        let materializedBorrowedCalls = materializedBorrowedCalls context

        match resolvedCall context.Origins value with
        | Some call when borrowsResult call && not (backedOnlyByParameterAllocators context call) -> [ value ]
        | Some(_, _, _, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
        | _ ->
            match value.Kind with
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirField(nested, _)
            | MirCasePayload(nested, _, _, _) -> materializedBorrowedCalls nested
            | MirProduct(_, fields) -> fields |> List.collect (snd >> materializedBorrowedCalls)
            | MirFixedArrayValue values -> values |> List.collect materializedBorrowedCalls
            | MirFixedArrayRepeat(value, _) -> materializedBorrowedCalls value
            | MirSumCase(_, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
            | MirBinary(left, _, right) -> materializedBorrowedCalls left @ materializedBorrowedCalls right
            | _ -> []

    let private scalarProjectionOf (context: ForwardingContext) borrowed (value: MirValue) =
        let canCarryBorrow = canCarryBorrow context.Recovery

        // A scalar projection passed on (`l.AddReserved(Pk(a.AsSpan()).Y)`, a Take or Look
        // pass of it) is that projection (BP-R265a), as the same value held in a local and
        // passed from there is: the callee receives a copy that keeps no borrow.
        let passed (value: MirValue) =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(mode = (Take | Look); value = passed) -> passed
            | ValuePassing.PassedArgument(mode = Change)
            | ValuePassing.NoPassingForm -> value

        // Only the projected leaf must hold no view: the field and case-payload reads under it
        // (`Pq(a.AsSpan()).P.Y`, whose `.P` is a Pair) are read, not kept, so they may carry
        // borrows (rev-fix-36 F5). A leaf that can hold a view keeps the result's borrow.
        let rec reaches (value: MirValue) =
            let value = passed value

            value = borrowed
            || (match value.Kind with
                | MirField(nested, _)
                | MirCasePayload(nested, _, _, _) -> reaches nested
                | _ -> false)

        let leaf = passed value
        not (canCarryBorrow Set.empty leaf.Type) && reaches leaf

    // A call's transfer argument is carried by its result (BA1), as a field
    // of a product is.
    let rec private directlyCarries (context: ForwardingContext) (borrowed: MirValue) (value: MirValue) =
        let directlyCarries = directlyCarries context

        value = borrowed
        || (match value.Kind with
            | MirPass(_, Look, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested) -> directlyCarries borrowed nested
            | MirProduct(_, fields) -> fields |> List.exists (snd >> directlyCarries borrowed)
            | MirSumCase(_, _, values)
            | MirFixedArrayValue values -> values |> List.exists (directlyCarries borrowed)
            | MirFixedArrayRepeat(value, _) -> directlyCarries borrowed value
            // A component moved out of the call result (`var s = MkH(change b).Span`) is
            // that result's own storage: the store carries what the component holds.
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) -> directlyCarries borrowed receiver
            | _ ->
                resolvedCall context.Origins value
                |> Option.exists (
                    resultTransfers
                    >> List.exists (fun (_, _, argument) ->
                        match argument.Kind with
                        | MirPass(_, Take, _, _, nested) -> directlyCarries borrowed nested
                        | _ -> directlyCarries borrowed argument)
                ))

    // A returned value that is the borrowed call result, or a field or case payload of it
    // (`return GetB(s).X`): the export check authenticates such a return against the
    // function's result relation as it does the whole result
    // (BorrowExports.authenticatesReturnedLoan).
    let rec private returnedProjection (context: ForwardingContext) (borrowed: MirValue) (value: MirValue) =
        directlyCarries context borrowed value
        || ((value.Kind.IsMirField || value.Kind.IsMirCasePayload)
            && MirValue.children value |> List.exists (returnedProjection context borrowed))

    // The block whose terminator sits at this point.
    let private terminatorBlockAt (context: ForwardingContext) pointId (block: MirBlock) =
        context.Recovery.PointIds[(block.Id, block.Instructions.Length)] = pointId

    let private argumentsConsumeByLook (context: ForwardingContext) (borrowed: MirValue) (arguments: MirValue list) =
        let valuePlaces = valuePlaces context.Origins.Boundary.Calls.Definitions
        let borrowedPlaces = valuePlaces borrowed

        let conflicts =
            arguments
            |> List.exists (fun argument ->
                match argument.Kind with
                | MirPass(_, (Change | Take), _, _, nested) ->
                    valuePlaces nested
                    |> List.exists (fun changed -> borrowedPlaces |> List.exists (Relations.placeOverlaps changed))
                | _ -> false)

        not conflicts
        && (arguments
            |> List.exists (fun argument ->
                match argument.Kind with
                | MirPass(_, Look, _, _, nested) -> directlyCarries context borrowed nested
                | _ -> false))

    let private scalarBorrowedSource (context: ForwardingContext) borrowed =
        let canCarryBorrow = canCarryBorrow context.Recovery
        let valuePlaces = valuePlaces context.Origins.Boundary.Calls.Definitions
        let issues = context.State.Issues

        resolvedCall context.Origins borrowed
        |> Option.exists (fun ((_, _, _, _, arguments) as call) ->
            // An owner moved by Take into a result path the call's relations state
            // (resultTransfers) carries its allocation backing into that path; the return's
            // authentication checks that backing (BorrowExports.returnedCallPaths, R4).
            let transferred =
                resultTransfers call |> List.map (fun (_, _, argument) -> argument)

            arguments
            |> List.exists (fun argument ->
                not (canCarryBorrow Set.empty argument.Type)
                && not (argument.Kind.IsMirPass && List.contains argument transferred)
                && (valuePlaces argument
                    |> List.exists (fun source ->
                        issues
                        |> Seq.exists (fun (_, carriers) ->
                            carriers
                            |> Seq.exists (fun carrier ->
                                carrier.Root = source.Root && startsWith carrier.Projections source.Projections))))))

    let private initializationResult (context: ForwardingContext) pointId borrowed =
        let typeDefinitions = context.Origins.Boundary.Calls.Definitions

        context.Origins.Blocks
        |> Map.values
        |> Seq.exists (fun block ->
            terminatorBlockAt context pointId block
            && (initializationDescriptor typeDefinitions block.Terminator
                |> Option.exists (fun (_, _, _, descriptor) ->
                    descriptor = borrowed
                    && (resolvedCall context.Origins borrowed
                        |> Option.exists (fun (_, _, relations, _, _) ->
                            RelationDescriptor.relations relations
                            |> List.exists (function
                                | ExclusiveBorrow _ -> true
                                | _ -> false)
                            |> not)))))

    let private noFailureEdge =
        function
        | Some(MirInvokeNoPanic _)
        | Some(MirInvokePanic _)
        | Some(MirInterfaceInvokeNoPanic _)
        | Some(MirInterfaceInvokePanic _)
        | Some(MirCallableInvoke(_, _, _, None, _)) -> true
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some(MirBranch _)
        | Some(MirTryResult _)
        | Some(MirInvoke _)
        | Some(MirInvokeFailurePanic _)
        | Some(MirInterfaceInvoke _)
        | Some(MirInterfaceInvokeFailurePanic _)
        | Some(MirBoxCreate _)
        | Some(MirSystemBoxAllocate _)
        | Some(MirListReserve _)
        | Some(MirSystemListReserve _)
        | Some(MirSmallListAdd _)
        | Some(MirSmallListSet _)
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        | Some(MirCallableInvoke _)
        | Some MirPanic
        | Some MirTrap
        | Some(MirGoto _)
        | Some MirUnreachable
        | None -> false

    let private failureDispositionsDischarge (dispositions: TakeFailureDisposition list option) =
        match dispositions with
        | Some dispositions when not dispositions.IsEmpty ->
            dispositions
            |> List.forall (function
                | Discharged _
                | EnvironmentDischarged _ -> true
                | Returned
                | Transferred _
                | Committed _
                // A compiler reclaim proves no discharge of the borrows the owner carries.
                | Reclaimed _
                | Invoked _ -> false)
        | _ -> false

    // A Take argument consumes a borrowed result the callee neither transfers nor
    // retains, or one it retains where the call's retention (callRetentions) issues
    // the result's loans into the retaining target (G10B2: an allocation-backed owner
    // stored by a helper into a Change parameter), or one it transfers into a result
    // whose consumers materialize the borrowed result again (`transferMaterialized`,
    // DQ-13), so that their own entries check it.
    let private argumentConsumesTake
        (directlyCarries: MirValue -> MirValue -> bool)
        (recordedRetention: MirValue -> bool)
        (transferMaterialized: MirValue -> bool)
        (borrowed: MirValue)
        (signature: BoundarySignature)
        (relations: RelationDescriptor)
        (arguments: MirValue list)
        (failureDischarges: int -> bool)
        =
        let consumes argumentIndex argument =
            let namesInput (_, source) =
                BoundarySignature.argumentIndex signature source = Some argumentIndex

            let transfers =
                RelationDescriptor.transfers signature relations |> List.exists namesInput

            let retained =
                RelationDescriptor.retentions signature relations |> List.exists namesInput

            (not transfers || transferMaterialized argument)
            && (not retained || recordedRetention argument)

        arguments
        |> List.indexed
        |> List.exists (fun (index, argument) ->
            match BorrowForms.passing argument with
            | ValuePassing.PassedArgument(_, Take, _, _, nested) ->
                directlyCarries borrowed nested
                && consumes index argument
                && failureDischarges index
            | ValuePassing.PassedArgument(_, Look, _, _, _)
            | ValuePassing.PassedArgument(_, Change, _, _, _)
            | ValuePassing.NoPassingForm -> false)

    let private consumedByTakeAtCall
        (context: ForwardingContext)
        (directlyCarries: MirValue -> MirValue -> bool)
        (recordedRetention: MirValue -> bool)
        (borrowed: MirValue)
        (candidate: MirValue)
        =
        let noFailure =
            match BorrowForms.call candidate with
            | ValueCall.InvokedCall predecessor ->
                Map.tryFind predecessor context.Origins.Blocks
                |> Option.exists (_.Terminator >> noFailureEdge)
            | ValueCall.DirectCall _
            | ValueCall.ScopeCall _
            | ValueCall.InterfaceCall _
            // MirCallableCall is a non-failing value form; fallible callables use
            // MirCallableInvoke and are authenticated from their terminator.
            | ValueCall.CallableCall _ -> true
            | ValueCall.NotACall -> false

        resolvedCall context.Origins candidate
        |> Option.exists (fun (signature, _, relations, _, arguments) ->
            let failureDischarges argumentIndex =
                noFailure
                || (BorrowCalls.takeFailureDispositions context.Origins candidate argumentIndex
                    |> failureDispositionsDischarge)

            argumentConsumesTake
                directlyCarries
                recordedRetention
                (fun _ -> false)
                borrowed
                signature
                relations
                arguments
                failureDischarges)

    let private consumedByTakeAtTerminator
        (context: ForwardingContext)
        (directlyCarries: MirValue -> MirValue -> bool)
        (recordedRetention: MirValue -> bool)
        (borrowed: MirValue)
        (block: MirBlock)
        =
        let terminator = block.Terminator
        let call = terminatorCall context.Origins.Boundary terminator

        // An invoke's result is read through its success value: the transferred borrowed
        // result is materialized again by every entry that reads that value
        // (materializedBorrowedCalls follows a call result that lends nothing into its
        // arguments), so those entries check it.
        let transferMaterialized (_: MirValue) =
            match call with
            | Some(_, resultType, _, _, _) ->
                materializedBorrowedCalls
                    context
                    { Kind = MirInvokeSuccess block.Id
                      Type = resultType }
                |> List.contains borrowed
            | None -> false

        call
        |> Option.map (fun (signature, _, relations, _, arguments) -> signature, relations, arguments)
        |> Option.orElseWith (fun () -> MirFacts.mutatorRetention terminator)
        |> Option.exists (fun (signature, relations, arguments) ->
            let failureDischarges argumentIndex =
                noFailureEdge terminator
                || (match terminator with
                    | Some(MirCheckedBinary(_, operation, _, _, _, _)) ->
                        MirOperation.binaryEffect operation = PrimitiveEffect.CheckedCapacity
                    | _ -> false)
                || (BorrowCalls.terminatorTakeFailureDispositionsAt context.Origins terminator argumentIndex
                    |> failureDispositionsDischarge)

            argumentConsumesTake
                directlyCarries
                recordedRetention
                transferMaterialized
                borrowed
                signature
                relations
                arguments
                failureDischarges)

    // Whether every borrowing call result an entry materializes is consumed
    // exactly: stored directly, projected to a scalar, returned directly, passed
    // on by Look, or an initializer's non-exclusive result.
    let private exactMaterialization
        (context: ForwardingContext)
        pointId
        (instruction: MirInstruction option)
        (roots: MirValue list)
        (borrowedCalls: MirValue list)
        =
        let blocks = context.Origins.Blocks
        let resolvedCall = resolvedCall context.Origins
        let terminatorCall = terminatorCall context.Origins.Boundary
        let scalarProjectionOf = scalarProjectionOf context
        let directlyCarries = directlyCarries context
        let argumentsConsumeByLook = argumentsConsumeByLook context
        let scalarBorrowedSource = scalarBorrowedSource context
        let initializationResult = initializationResult context pointId
        let terminatorBlockAt = terminatorBlockAt context pointId

        let returnedProjection = returnedProjection context

        // A return or (decision FR1) a fail exit of the borrowed value itself: the export
        // check authenticates either exit. At a fail exit it checks both the stated failure
        // set of an explicit contract (empty: an owned payload, BP-R228) and the frame:
        // against the published failure facts as a return, or, without any, fail-closed
        // (authenticateFailure, BP-R233).
        let returnedDirectly borrowed =
            blocks
            |> Map.values
            |> Seq.exists (fun block ->
                terminatorBlockAt block
                && (match block.Terminator with
                    | Some(MirReturn value)
                    | Some(MirFail value) -> returnedProjection borrowed value
                    | _ -> false))

        let consumedByLook (borrowed: MirValue) (value: MirValue) =
            values value
            |> List.exists (fun candidate ->
                resolvedCall candidate
                |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments))

        let consumedByTerminatorLook borrowed =
            blocks
            |> Map.values
            |> Seq.exists (fun block ->
                terminatorBlockAt block
                && (terminatorCall block.Terminator
                    |> Option.exists (fun (_, _, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)))

        let recordedRetention argument =
            context.Retentions
            |> List.exists (fun retention -> retention.Point = pointId && retention.Value = argument)

        let consumedByTake borrowed (value: MirValue) =
            values value
            |> List.exists (fun candidate ->
                consumedByTakeAtCall context directlyCarries recordedRetention borrowed candidate)

        let consumedByTerminatorTake borrowed =
            blocks
            |> Map.values
            |> Seq.exists (fun block ->
                terminatorBlockAt block
                && consumedByTakeAtTerminator context directlyCarries recordedRetention borrowed block)

        match instruction, borrowedCalls with
        | None, [ borrowed ] when initializationResult borrowed -> true
        | Some(MirSnapshotLocal(_, value)), [ borrowed ]
        | Some((MirInitializeLocal(_, value) | MirStoreLocal(_, value))), [ borrowed ]
        | Some(MirStoreField(_, _, value)), [ borrowed ] ->
            consumedByLook borrowed value
            || directlyCarries borrowed value
            || consumedByTake borrowed value
            || scalarProjectionOf borrowed value
        | None, [ borrowed ] when returnedDirectly borrowed && not (scalarBorrowedSource borrowed) -> true
        | None, _ when borrowedCalls |> List.forall consumedByTerminatorTake -> true
        | None, _ when borrowedCalls |> List.forall consumedByTerminatorLook -> true
        // A scalar projection of the result read beside operands that do not hold it (`x +
        // A(a, b).Value` as a checked `+`'s operands, BP-R22 plus-chain): the result dies there.
        | _, [ borrowed ] when
            roots |> List.exists (scalarProjectionOf borrowed)
            && roots
               |> List.forall (fun root ->
                   scalarProjectionOf borrowed root
                   || not (List.contains borrowed (materializedBorrowedCalls context root)))
            ->
            true
        | _ when
            borrowedCalls
            |> List.forall (fun borrowed ->
                roots
                |> List.exists (fun root -> consumedByLook borrowed root || consumedByTake borrowed root))
            ->
            true
        | _ -> false

    let private rejectInexactMaterialization (context: ForwardingContext) pointId instruction roots =
        let recovery = context.Recovery
        let function' = recovery.Function
        let recoveryProblem = recovery.Problem
        let borrowedCalls = roots |> List.collect (materializedBorrowedCalls context)

        if
            not borrowedCalls.IsEmpty
            && not (exactMaterialization context pointId instruction roots borrowedCalls)
        then
            RecoveryProblem.setRule
                recoveryProblem
                { Rule = BorrowedResultEscape BorrowEscapeWitness.unnamed
                  FunctionId = function'.FunctionId
                  Location =
                    recovery.PointIds
                    |> Seq.tryFind (fun pair -> pair.Value = pointId)
                    |> Option.map _.Key
                  SourceLocal = None }
                $"MIR061 borrowed result requires direct immutable storage in function #{FunctionId.value function'.FunctionId} at point {PointId.value pointId}"

    // Stores into a writable parameter's storage: field and element stores
    // (through a view of the parameter included), whole stores, and retentions.
    // The field, element and whole stores at one point that escape into a
    // writable parameter's storage (rejectEscapingStores).
    let private escapingStoreAt (context: ForwardingContext) pointId (instruction: MirInstruction option) =
        let writtenParameter = writtenParameter context
        let writableParameter = writableParameter context

        match instruction with
        | Some(MirStoreField(local, path, value)) ->
            match writtenParameter local with
            | Some parameter ->
                let destination =
                    { Root = local
                      Projections = path |> List.map (snd >> FieldProjection) }

                let written = writtenPlace context destination

                [ parameter,
                  written,
                  heldDestination context destination written,
                  throughParameterToken context local written,
                  pointId,
                  value,
                  "field storage" ]
            | None ->
                let written =
                    { Root = local
                      Projections = path |> List.map (snd >> FieldProjection) }

                let throughToken = throughParameterToken context local written

                if not throughToken then
                    // A field store into a local holder (FIELD-STORE-LOAN-001): the stored
                    // value's loans are issued on the holder's field place (collectLoans), so
                    // the solve keeps them live while that place is, an overwrite of the field
                    // ends them, and a later conflicting write is SEM202 there. A holder that
                    // escapes carries them into the returned-boundary, Change-store, retention
                    // and capture checks, as a whole-local store does.
                    []
                elif
                    path.IsEmpty
                    && (context.Retentions
                        |> List.exists (fun retention ->
                            retention.Point = pointId
                            && retention.Value = value
                            && retention.Target.Root <> local
                            && not (writableParameter retention.Target.Root)))
                then
                    // A resolved local referent keeps the stored value's loans through its
                    // retention carrier. The borrow solve checks its lifetime and later escapes.
                    []
                else
                    [ local,
                      written,
                      heldWrittenPlace context written,
                      throughToken,
                      pointId,
                      value,
                      "field storage" ]
        | Some((MirInitializeLocal(local, value) | MirStoreLocal(local, value))) when writableParameter local ->
            [ local,
              { Root = local; Projections = [] },
              { Root = local; Projections = [] },
              false,
              pointId,
              value,
              "whole Change storage" ]
        | _ -> []

    // A retention into a parameter's token place whose value holds no write token
    // stores through the token (`vh.V.Replace(take h)`, FR1 B1); a token retained
    // there rebinds it (a Repoint call), which writes the parameter's own storage.
    // A token input's referent backing is no stored value: the caller retains it
    // (ruling BP-R75).
    let private retainedStoresAt (context: ForwardingContext) pointId =
        let writtenParameter = writtenParameter context

        let pointRetentions =
            context.Retentions
            |> List.filter (fun retention ->
                retention.Point = pointId
                && retention.Keeps <> RetainedDependencies.ReferentBacking)

        // One store's retentions name the receiver local and each alias of its
        // dropped-step place (BorrowIssue.payloadRetained): the alias records of a
        // nested-token store name the outer token alone, whose held place only the
        // receiver record carries. Every record of one store (same value, same
        // written parameter root) shares that one held place when exactly one is
        // named; several (one value stored through two tokens at one point) keep
        // each record's own place (fail closed). A candidate is a held place
        // that names a token below its first token (a token prefix past the
        // root): the coarse alias records name only the outer token, so they
        // are not candidates — counting them would make every nested-token
        // store look like two. One store's records name its value in its
        // passing form and bare (a
        // contract pair's argument, a payload write's incoming value), so the
        // grouping reads through the passing form, as storesBorrowedResult
        // does (BP-R256).
        let storedValue (value: MirValue) =
            match BorrowForms.passing value with
            | ValuePassing.PassedArgument(value = passed) -> passed
            | ValuePassing.NoPassingForm -> value

        let heldWritten (retention: CallRetention) =
            let written = writtenPlace context retention.Target

            let candidates =
                pointRetentions
                |> List.filter (fun other -> storedValue other.Value = storedValue retention.Value)
                |> List.map (fun other ->
                    let dropped = writtenPlace context other.Target
                    heldDestination context other.Target dropped, dropped)
                |> List.choose (fun (held, _) ->
                    if
                        held.Root = written.Root
                        && (tokenPrefixes context held |> List.exists (fun (length, _) -> length > 0))
                    then
                        Some held
                    else
                        None)
                |> List.distinct

            match candidates with
            | [ held ] -> held
            | _ -> heldDestination context retention.Target written

        pointRetentions
        |> List.choose (fun retention ->
            let written = writtenPlace context retention.Target

            let throughToken =
                throughParameterToken context retention.Target.Root written
                || (parameterTokenPlace context true written
                    && not (holdsWriteToken context.Origins retention.Value.Type))

            let target =
                match writtenParameter retention.Target.Root with
                | Some parameter -> Some parameter
                | None when throughToken -> Some written.Root
                | None -> None

            target
            |> Option.map (fun parameter ->
                parameter,
                written,
                heldWritten retention,
                throughToken,
                retention.Point,
                retention.Value,
                "Change storage"))
        |> List.distinctBy (fun (target, written, heldWritten, _, _, value, _) ->
            target, written, heldWritten, value)


    let private rejectEscapingStores (check: RetentionCheck) pointId (instruction: MirInstruction option) =
        let context = check.Context
        let recovery = context.Recovery
        let canCarryBorrow = canCarryBorrow recovery
        let writtenParameter = writtenParameter context
        let writableParameter = writableParameter context

        let escapingStore = escapingStoreAt context pointId instruction
        let retainedStores = retainedStoresAt context pointId
        // An allocation-backed owner carries its allocation's backing loans (G10B2): a
        // scratch allocation stored into a Change parameter escapes the block. A retained
        // allocator argument is checked too (G10B2B): a body's own scratch allocator
        // retained into a Change parameter escapes it.
        let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

        // One reaching walk from every exit decides most stores; MirStoreRecovery.survivesExits
        // keeps the per-exit answer exactly (PERF-IDENTITY-001 T4.11(d)).
        let survivesBoundary target point =
            MirStoreRecovery.survivesExits
                (fun () -> storesReachingAnyWithEntries recovery graph [ point ] graph.Exits target [])
                (fun at selection -> storesReachingWithEntries recovery graph [ point ] at target selection)
                ((=) point)
                graph.Exits

        // A store through a parameter's write token lands on the caller's referent, which
        // no later store in this body replaces.
        for target, written, heldWritten, throughToken, point, value, destination in escapingStore @ retainedStores do
            if
                (throughToken || survivesBoundary target point)
                && (canCarryBorrow Set.empty value.Type
                    || recovery.CallableTypes.Contains value.Type
                    || recovery.AllocationBackedTypes.Contains value.Type
                    || value.Type = recovery.Builtins.Allocator)
            then
                rejectUnretainedStore check target throughToken written heldWritten point value destination

    // A closure invoked here that stores a captured value, or a compiler-known view of a
    // capture, into a Change capture naming a writable parameter's storage stores it there
    // as this body would (G2c2, BP-R271): each such value is checked as a direct store (a
    // view of local storage, a Change parameter's view or callable escape, SEM351), however
    // the closure put it there (a store, a retaining call, a write through a token derived
    // from the capture), and an origin this body cannot name fails closed.
    // forwardInvokedCaptures carries the loans; BorrowIssue.issueCallbackStoredViews issues
    // a view's loans.
    let private rejectInvokedCaptureStores (check: RetentionCheck) pointId =
        let context = check.Context
        let recovery = context.Recovery

        if DenseMap.containsKey pointId context.InvokedEnvironments then
            let graph = graphFor recovery.Boundary recovery.Graphs recovery.Function

            // A whole capture store re-points the creator's local (a view local stays a
            // local); a store into part of it writes what the local views, as a field
            // store does (rejectEscapingStores).
            let written (destination: Place) =
                if destination.Projections.IsEmpty then
                    Some destination.Root |> Option.filter (writableParameter context)
                else
                    writtenParameter context destination.Root

            let outlives destination = (written destination).IsSome

            for destination, stored in callbackStoredValues recovery graph outlives pointId None do
                match written destination, stored with
                | Some target, Some value ->
                    let written = writtenPlace context destination

                    rejectUnretainedStore
                        check
                        target
                        (throughParameterToken context destination.Root written)
                        written
                        (heldDestination context destination written)
                        pointId
                        value
                        "Change storage"
                | Some _, None
                | None, _ ->
                    RecoveryProblem.setRule
                        recovery.Problem
                        (BorrowRecoveryFacts.violation
                            recovery
                            (BorrowedResultEscape BorrowEscapeWitness.unnamed)
                            (BorrowRecoveryFacts.locationOf recovery pointId))
                        "MIR061 callback store origin is not admitted"

    // Carrier propagation and provenance rejection share the original issue buffers.
    // Source expansion owns its bounded cache; this stage preserves all checks before
    // returned-boundary authentication and access construction.
    let internal forwardLoans
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (closureCaptures: Map<FunctionId, Set<LocalId>>)
        (boundaryViewTypes: Set<TypeId>)
        repeatedAllocations
        entries
        (retentions: CallRetention list)
        (invokedEnvironments: DenseMap<PointId, (FunctionId * MirValue list) list>)
        =
        let context: ForwardingContext =
            { Origins = origins
              Recovery = recovery
              State = state
              ClosureCaptures = closureCaptures
              BoundaryViewTypes = boundaryViewTypes
              RepeatedAllocations = repeatedAllocations
              Entries = entries
              Retentions = retentions
              InvokedEnvironments = invokedEnvironments
              RecursionCuts = Dictionary() }

        propagateCarriers context
        expandForwardedSources context
        rejectDroppedProvenance context
        let check = retentionCheck context

        for pointId, _, instruction, roots in entries do
            rejectInexactMaterialization context pointId instruction roots
            rejectEscapingStores check pointId instruction
            rejectInvokedCaptureStores check pointId
