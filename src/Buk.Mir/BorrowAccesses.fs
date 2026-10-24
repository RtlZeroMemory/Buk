// What this file is:
// BorrowAccesses owns access generation for the borrow solve.
// What it does:
// Generates the accesses of every MIR form, applies callee access summaries, kills loans at overwrites and actual scope ends, adds structured-child reservations, argument windows and suspension and crossing demands, for BorrowSolve.solveAccesses, which runs this generation and then solves.
// Why and how:
// The solver can only see what this module generates (D3 module 10). One function per access family (BORROW-SPLIT-002): each pass reads the one AccessPass of a function and appends to its loan and access collections in the original order; BorrowSolve builds the relation input from the result.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowAccesses =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowCalls
    open BorrowAffine
    open BorrowRecovery
    open BorrowIssue

    /// One function's access pass: the completed loan facts it consumes, its point
    /// adjacency, the accesses and demands it generates, and the one work budget that
    /// bounds its point walks (reservations, loan uses, loop declarations, structured
    /// shared loan uses, affine staleness) and the indexed-consumer value scan.
    type internal AccessPass =
        {
            Origins: BorrowOriginFacts
            Recovery: BorrowRecoveryFacts
            State: BorrowCollectedLoans
            AccessFacts: BorrowAccessFacts
            Entries: (PointId * PointId option * MirInstruction option * MirValue list) list
            SuccessorsByPoint: DenseMap<PointId, PointId list>
            PredecessorsByPoint: DenseMap<PointId, PointId list>
            TerminatorsByPoint: DenseMap<PointId, MirTerminator option>
            Accesses: ResizeArray<Access>
            CrossingDemands: ResizeArray<CrossingDemand>
            /// The named places an owner creation takes as its payload, by creation point.
            OwnerCreationPayloads: HashSet<PointId * Place>
            SuspensionDemands: ResizeArray<SuspensionDemand>
            mutable ReservationWork: int
        }

    /// What access generation hands the solve (BorrowSolve.solveAccesses).
    type internal GeneratedAccesses =
        {
            Pass: AccessPass
            /// The solver's loan uses: at a loan's own kill point, only a use before that
            /// kill (BorrowAccesses.usesBeforeKill).
            LoanUses: (LoanId * PointId) list
            /// The carrier each loan use reads (the first that overlaps the use), for the
            /// witness a diagnostic names (BORROW-WITNESS-001 T3.1); no verdict reads it.
            UseCarriers: Lazy<IReadOnlyDictionary<LoanId * PointId, Place>>
            SharedBackingReleases: ResizeArray<PointId * Place * Place * BackingId>
            CrossingEvidence: CrossingEvidence list
        }

    /// The rules one function's call accesses read: the Take classifier (D-2) and the
    /// closures structured child starts hand to their children (by reference), whose
    /// captures the child reservations hold.
    type private CallAccessRules =
        { Pass: AccessPass
          TakeClassifier: BorrowClassifier
          StructuredWork: HashSet<MirValue> }

    let private accessPass
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        entries
        : AccessPass =
        let function' = recovery.Function

        let graph = graphFor origins.Boundary recovery.Graphs function'

        let successorsByPoint = graph.FlowSuccessors
        let predecessorsByPoint = graph.FlowPredecessors
        let terminatorsByPoint = graph.Terminators

        { Origins = origins
          Recovery = recovery
          State = state
          AccessFacts = accessFacts
          Entries = entries
          SuccessorsByPoint = successorsByPoint
          PredecessorsByPoint = predecessorsByPoint
          TerminatorsByPoint = terminatorsByPoint
          Accesses = ResizeArray<Access>()
          CrossingDemands = ResizeArray<CrossingDemand>()
          OwnerCreationPayloads = HashSet<PointId * Place>()
          SuspensionDemands = ResizeArray<SuspensionDemand>()
          ReservationWork = 0 }

    // One work budget bounds the point walks of the reservation, loan-use and
    // loop-declaration passes below; `pass` names the one that exhausts it.
    let private reachableIn (accessPass: AccessPass) pass adjacency stop start =
        let recoveryProblem = accessPass.Recovery.Problem
        let seen = HashSet<PointId>()
        let pending = Stack<PointId>()
        pending.Push start

        while pending.Count > 0 && recoveryProblem.Problem.IsNone do
            let current = pending.Pop()

            if seen.Add current then
                accessPass.ReservationWork <- accessPass.ReservationWork + 1

                if accessPass.ReservationWork > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some $"MIR061 {pass} exceeds the bounded work limit"
                elif not (stop current) then
                    DenseMap.tryFind current adjacency
                    |> Option.defaultValue []
                    |> List.iter pending.Push

        seen |> Set.ofSeq

    let rec private unwrapped (value: MirValue) =
        match value.Kind with
        | MirTransfer(_, _, nested) -> unwrapped nested
        | _ -> value

    // Only an immutable checked-index address with one immediate place
    // consumer receives two-phase authority. Retained/general MutViews keep
    // their ordinary exclusive loan. The CFG boundary ends reservations on
    // every failed-argument edge before cleanup, without activating them.
    let private indexedConsumer (accessPass: AccessPass) carrier =
        let origins = accessPass.Origins
        let recovery = accessPass.Recovery
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let place = place typeDefinitions
        let recoveryProblem = recovery.Problem
        let terminatorsByPoint = accessPass.TerminatorsByPoint

        let indexed =
            Map.tryFind carrier origins.Initializers
            |> Option.map unwrapped
            // A constant in-bounds index (BA13) is an inline address, not a checked terminator.
            |> Option.map (fun value -> checkedPredecessorValue blocks value |> Option.defaultValue value)
            |> Option.exists (fun value ->
                match value.Kind with
                | MirBinary(_, MirFixedArrayIndex, _) ->
                    Map.tryFind value.Type typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirMutView _ -> true
                        | _ -> false)
                | _ -> false)

        if indexed && not (recovery.MutableLocals.Contains carrier) then
            let contains (value: MirValue) =
                let nested = values value
                accessPass.ReservationWork <- accessPass.ReservationWork + nested.Length

                if accessPass.ReservationWork > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"

                nested |> List.exists (fun value -> value.Kind = MirLoadLocal carrier)

            let rec changeConsumer (value: MirValue) =
                if not (contains value) then
                    true
                else
                    match value.Kind with
                    | MirPass(_, Change, false, None, passed) ->
                        place [] passed |> Option.exists (fun source -> source.Root = carrier)
                    | MirCall _
                    | MirCallableCall _
                    | MirInterfaceCall _ -> MirValue.children value |> List.forall changeConsumer
                    | _ -> false

            let uses =
                accessPass.Entries
                |> List.choose (fun (at, _, instruction, roots) ->
                    let stored =
                        instruction
                        |> Option.bind MirInstruction.fieldStore
                        |> Option.exists (fun (local, _, _) -> local = carrier)

                    if stored || List.exists contains roots then
                        let allowed =
                            if stored then
                                roots |> List.forall (contains >> not)
                            else
                                match DenseMap.tryFind at terminatorsByPoint |> Option.flatten with
                                | Some(MirCheckedBinary(left, MirFixedArrayIndex, right, _, _, _)) ->
                                    (place [] left |> Option.exists (fun source -> source.Root = carrier))
                                    && not (contains right)
                                | _ -> roots |> List.forall changeConsumer

                        Some(at, allowed)
                    else
                        None)

            match uses with
            | [ consumer, true ] -> Some consumer
            | _ -> None
        else
            None

    let private indexedConsumers (accessPass: AccessPass) =
        let recoveryProblem = accessPass.Recovery.Problem
        let indexedConsumers = ResizeArray<LoanIssue * LocalId * PointId>()

        for issue, carriers in accessPass.State.Issues do
            if
                recoveryProblem.Problem.IsNone
                && issue.Kind = ExclusiveLoan
                && carriers.Count = 1
                && carriers[0].Projections.IsEmpty
            then
                let carrier = carriers[0].Root

                indexedConsumer accessPass carrier
                |> Option.iter (fun consumer -> indexedConsumers.Add(issue, carrier, consumer))

        indexedConsumers

    // A nested checked address refines the selected place. Keep every parent
    // reservation through the final store/call, including the child's RHS.
    // A retained or multiply consumed child cannot authenticate this chain.
    let private addIndexedReservations
        (accessPass: AccessPass)
        (indexedConsumers: ResizeArray<LoanIssue * LocalId * PointId>)
        =
        let origins = accessPass.Origins
        let blocks = origins.Blocks
        let pointIds = accessPass.Recovery.PointIds
        let point block index = pointIds[(block, index)]
        let recoveryProblem = accessPass.Recovery.Problem
        let terminatorsByPoint = accessPass.TerminatorsByPoint
        let successorsByPoint = accessPass.SuccessorsByPoint
        let predecessorsByPoint = accessPass.PredecessorsByPoint
        let edges = accessPass.AccessFacts.Edges
        let structuredReservations = accessPass.State.StructuredReservations
        let loanKills = accessPass.State.LoanKills
        let reachableIn = reachableIn accessPass

        let consumersByCarrier =
            indexedConsumers
            |> Seq.map (fun (_, carrier, consumer) -> carrier, consumer)
            |> Map.ofSeq

        let childCarriersByPoint =
            origins.Initializers
            |> Map.toList
            |> List.choose (fun (local, value) ->
                match (unwrapped value).Kind with
                | MirInvokeSuccess predecessor ->
                    Map.tryFind predecessor blocks
                    |> Option.map (fun block -> point predecessor block.Instructions.Length, local)
                | _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd)

        let finalConsumer initial =
            let visited = HashSet<PointId>()
            let mutable current = Some initial
            let mutable result = None

            while current.IsSome && recoveryProblem.Problem.IsNone do
                let at = current.Value
                current <- None
                accessPass.ReservationWork <- accessPass.ReservationWork + 1

                if accessPass.ReservationWork > QueryLimits.defaults.MaxMirWork then
                    RecoveryProblem.set recoveryProblem
                    <| Some "MIR061 indexed reservation recovery exceeds the bounded work limit"
                elif visited.Add at then
                    match DenseMap.tryFind at terminatorsByPoint |> Option.flatten with
                    | Some(MirCheckedBinary(_, MirFixedArrayIndex, _, _, _, _)) ->
                        match Map.tryFind at childCarriersByPoint |> Option.defaultValue [] with
                        | [ child ] -> current <- Map.tryFind child consumersByCarrier
                        | _ -> ()
                    | _ -> result <- Some at

            result

        for issue, _, immediate in indexedConsumers do
            match finalConsumer immediate with
            | Some consumer ->
                let reachable = reachableIn "indexed reservation recovery"
                let backwards = reachable predecessorsByPoint (fun _ -> false) consumer
                let forwards = reachable successorsByPoint ((=) consumer) issue.Point
                let region = Set.intersect backwards forwards

                if region.Contains issue.Point && region.Contains consumer then
                    structuredReservations.Add
                        { Loan = issue.Loan
                          Place = issue.Place
                          ReservedAt = issue.Point
                          ActivatedAt = Some consumer
                          CompletedAt = None }

                    for source, target in edges do
                        if region.Contains source && (source = consumer || not (region.Contains target)) then
                            loanKills.Add(issue.Loan, target)
            | None -> ()

    let private carriesLifetime kind =
        kind = SharedLoan || kind = ExclusiveLoan || kind = BackingLoan

    // The places whose uses keep a loan live: its carriers, and the carriers of every
    // loan later issued on a place one of them holds (a view derived from the carrier).
    // A carrier guard is held by its carrier alone, except a held-token reborrow
    // (OD2b): a view of the carrier's token place (the checked element `s.A[0]` of a
    // whole-holder alias) reaches the same token, so its uses keep the reborrow live.
    let private useCarriers (accessPass: AccessPass) (issue: LoanIssue) carriers =
        let issues = accessPass.State.Issues
        let carrierGuardIds = accessPass.State.CarrierGuardIds
        let heldTokenLoans = accessPass.State.HeldTokenLoans

        let derivedUsesCarry (parent: LoanIssue) =
            not (carrierGuardIds.Contains parent.Loan)
            || heldTokenLoans.Contains parent.Loan

        let visited = HashSet<LoanId>()
        let pending = Stack<_>()
        let result = ResizeArray<LoanIssue * Place>()
        pending.Push(issue, carriers)

        while pending.Count > 0 do
            let parent, carriers = pending.Pop()

            if visited.Add parent.Loan then
                for carrier in carriers do
                    result.Add(parent, carrier)

                if carriesLifetime parent.Kind && derivedUsesCarry parent then
                    for child, childCarriers in issues do
                        if
                            carriesLifetime child.Kind
                            && not (carrierGuardIds.Contains child.Loan)
                            && preserves parent.Kind child.Kind
                            && (carriers
                                |> Seq.exists (fun carrier ->
                                    Relations.placeOverlaps carrier child.Place
                                    && (not (heldTokenLoans.Contains parent.Loan) || carries carrier child.Place)
                                    && carrierReaches
                                        accessPass.Recovery
                                        accessPass.State.CarrierOrigins
                                        parent
                                        carrier
                                        child.Point))
                        then
                            pending.Push(child, childCarriers)

        result |> Seq.distinct |> Seq.toList

    // The locals each point moves out whole (BorrowForms.movedLocal at any depth).
    let private movedWholeLocals (accessPass: AccessPass) =
        let rec moved (value: MirValue) =
            (BorrowForms.movedLocal value |> Option.toList)
            @ (MirValue.children value |> List.collect moved)

        accessPass.Entries
        |> List.choose (fun (pointId, _, _, roots) ->
            match roots |> List.collect moved with
            | [] -> None
            | locals -> Some(pointId, Set.ofList locals))
        |> Map.ofList

    // A result carrier guard (issueResultCarrierGuard) is a shared loan of its own
    // carrier. Moving the carrier out whole carries the guarded payload, with the loans
    // that recovery issues again for the destination, so the move is not a use of the
    // guard and ends it (A26: `var u = Make(); Eat(take u)` was SEM202).
    let private selfGuard (state: BorrowCollectedLoans) (issue: LoanIssue) (carriers: Place seq) =
        state.CarrierGuardIds.Contains issue.Loan
        && not (state.HeldTokenLoans.Contains issue.Loan)
        && not (state.CaptureLoans.Contains issue.Loan)
        && Seq.contains issue.Place carriers

    let private valueCallArguments call =
        match call with
        | ValueCall.DirectCall(_, arguments)
        | ValueCall.InterfaceCall(_, _, _, arguments, _)
        | ValueCall.ScopeCall(_, arguments) -> arguments
        | ValueCall.CallableCall(callable, arguments) -> callable :: arguments
        | ValueCall.InvokedCall _
        | ValueCall.NotACall -> []

    // Whether a value reads the local, an invoked call's result through its invoke
    // terminator's operands (rev-c4-1 P3-2: `m = Same(m)` lowered to an invoke).
    let rec private valueReadsLocal blocks local (value: MirValue) =
        value.Kind = MirLoadLocal local
        || MirValue.children value |> List.exists (valueReadsLocal blocks local)
        || match BorrowForms.call value with
           | ValueCall.InvokedCall predecessor ->
               Map.tryFind predecessor blocks
               |> Option.bind _.Terminator
               |> Option.map (BorrowForms.terminatorCall >> valueCallArguments)
               |> Option.defaultValue []
               |> List.exists (valueReadsLocal blocks local)
           | ValueCall.DirectCall _
           | ValueCall.InterfaceCall _
           | ValueCall.CallableCall _
           | ValueCall.ScopeCall _
           | ValueCall.NotACall -> false

    // BA16b (BP-R167, BP-R184, BP-R221): a whole store to a write-token local `m` retires
    // the loans of `m` that only describe its old referent. Such a loan (`let r =
    // m.AsSpan()`) is carried by values that cannot hold a view of a value of `m`'s type, so none of
    // its carriers reaches `m`'s own storage; what it protects is `m`'s old referent, and the
    // loans `m` held for that referent keep the restriction for as long as the loan's
    // carriers and the views derived from them live (useCarriers follows them from the
    // loan's issue, whatever `m` holds later). The store and every later access to `m`'s
    // new value therefore no longer conflict with it. Fail closed: a parameter or capture
    // (its old value is the caller's), a store whose value reads `m` (its new value may
    // alias the old referent), a carrier rooted at `m` or able to hold a view of `m`'s type
    // (a view of `m` itself), and guard, capture, raw-pointer, partition, allocation and structured
    // loans keep today's conflict.
    let private tokenOverwriteKills (accessPass: AccessPass) =
        let state = accessPass.State

        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        let fixedArrays = accessPass.Origins.Boundary.FixedArrays

        let parameters =
            accessPass.Recovery.Function.Parameters |> List.map _.LocalId |> Set.ofList

        let structured = state.StructuredReservations |> Seq.map _.Loan |> Set.ofSeq

        let readsLocal = valueReadsLocal accessPass.Origins.Blocks

        // The stores of each token local whose stored value does not read the local.
        let freshStores =
            lazy
                (accessPass.Entries
                 |> List.choose (fun (pointId, _, instruction, _) ->
                     instruction
                     |> Option.bind MirInstruction.wholeDefinition
                     |> Option.bind (fun (local, value) ->
                         if readsLocal local value then
                             None
                         else
                             Some(local, pointId)))
                 |> List.groupBy fst
                 |> Map.ofList
                 |> Map.map (fun _ -> List.map snd >> Set.ofList))

        let tokenLocal local =
            not (parameters.Contains local)
            && Map.tryFind local state.LocalTypes
               |> Option.exists (MirParameterPassing.writeToken typeDefinitions)

        let excluded loan =
            state.CarrierGuardIds.Contains loan
            || state.HeldTokenLoans.Contains loan
            || state.CaptureLoans.Contains loan
            || state.LiteralCaptureLoans.Contains loan
            || state.RawPointerLoans.Contains loan
            || state.SourceGuards.Contains loan
            || state.AllocationBackingLoans.Contains loan
            || state.StructuredSharedLoans.Contains loan
            || structured.Contains loan

        let typeParameter = accessPass.Recovery.TypeParameters.Contains
        let viewHolders = Dictionary<TypeId, Set<TypeId>>()

        // Whether a carrier of this type may hold a view of the token local's own storage.
        let mayView tokenType typeId =
            typeParameter typeId
            || (match viewHolders.TryGetValue tokenType with
                | true, holders -> holders
                | _ ->
                    let holders =
                        MirFacts.viewHoldingTypes ignore typeDefinitions fixedArrays typeParameter tokenType

                    viewHolders[tokenType] <- holders
                    holders)
                .Contains
                typeId

        let throughToken (issue: LoanIssue) (carriers: ResizeArray<Place>) =
            let local = issue.Place.Root
            let tokenType = state.LocalTypes[local]

            carriers.Count > 0
            && carriers
               |> Seq.forall (fun carrier ->
                   carrier.Root <> local
                   && Map.tryFind carrier.Root state.LocalTypes
                      |> Option.bind (fun typeId -> typeAtPlace typeDefinitions fixedArrays typeId carrier.Projections)
                      |> Option.exists (mayView tokenType >> not))

        // The values each point evaluates, and the roots of the places of the loans issued at
        // each point (a loan is issued where its instruction has completed: at the
        // instruction's successors).
        let valuesAt =
            lazy
                (accessPass.Entries
                 |> List.map (fun (pointId, _, _, roots) -> pointId, roots)
                 |> Map.ofList)

        let issuedAt =
            lazy
                (state.Issues
                 |> Seq.map (fun (issue, _) -> issue.Point, issue.Place.Root)
                 |> Seq.groupBy fst
                 |> Seq.map (fun (point, roots) -> point, roots |> Seq.map snd |> Set.ofSeq)
                 |> Map.ofSeq)

        let reachable = reachableIn accessPass "token overwrite copy points"

        // A copy or derivation of the old reborrow made after the overwrite (`r3 = r`, `h.S =
        // r`, `Id(r)`, `r.Prefix(2)`, iterating `r`) re-issues its loans by resolving the place
        // `m` it borrows, which now names `m`'s new referent: it would not keep the old referent
        // restricted (rev-c4-1 F1, CO-R137). So a loan is not retired at a store from which a
        // point reading one of its carriers (or of the views derived from it) issues a loan of
        // any other place. Fail closed: derivation the loan facts do not record keeps the conflict.
        let copiedAfter (issue: LoanIssue) (carriers: ResizeArray<Place>) store =
            let roots =
                useCarriers accessPass issue carriers |> List.map (snd >> _.Root) |> Set.ofList

            reachable accessPass.SuccessorsByPoint (fun _ -> false) store
            |> Set.exists (fun point ->
                let values = Map.tryFind point valuesAt.Value |> Option.defaultValue []

                roots |> Set.exists (fun local -> values |> List.exists (readsLocal local))
                && DenseMap.tryFind point accessPass.SuccessorsByPoint
                   |> Option.defaultValue []
                   |> List.exists (fun issuedPoint ->
                       Map.tryFind issuedPoint issuedAt.Value
                       |> Option.defaultValue Set.empty
                       |> Set.exists (roots.Contains >> not)))

        [ for issue, carriers in state.Issues do
              if
                  (issue.Kind = SharedLoan
                   || issue.Kind = ExclusiveLoan
                   || issue.Kind = BackingLoan)
                  && tokenLocal issue.Place.Root
                  && not (excluded issue.Loan)
                  && throughToken issue carriers
              then
                  for store in Map.tryFind issue.Place.Root freshStores.Value |> Option.defaultValue Set.empty do
                      if not (copiedAfter issue carriers store) then
                          yield issue.Loan, store ]

    // Overwriting a whole carrier ends the loans that it alone holds for its
    // old value. Store recovery issued again, for the copy's own carrier,
    // every loan that a copy of that value still needs; a loan that also
    // reaches another carrier (a derived view) is kept. Uses of the carrier
    // after such a store belong to its new value.
    let private addStoreKills (accessPass: AccessPass) =
        let entries = accessPass.Entries
        let state = accessPass.State
        let issues = state.Issues
        let carrierGuardIds = state.CarrierGuardIds
        let loanKills = state.LoanKills
        let useCarriers = useCarriers accessPass

        let wholeStores =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                instruction
                |> Option.bind MirInstruction.wholeDefinition
                |> Option.map (fun (local, _) -> local, pointId))
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        // A partition's guard of its span (SourceGuards) protects access through
        // the span's current value only: a whole store of the span or the end of
        // its scope ends it, while the halves keep the span's own loans.
        let scopeEnds =
            entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                instruction
                |> Option.bind MirInstruction.storageEnd
                |> Option.map (fun local -> local, pointId))
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let movedWholeLocals = movedWholeLocals accessPass

        let storeKills =
            issues
            |> Seq.choose (fun (issue, carriers) ->
                if selfGuard state issue carriers then
                    let roots = carriers |> Seq.map _.Root |> Set.ofSeq

                    let moves =
                        movedWholeLocals
                        |> Map.filter (fun _ locals -> not (Set.intersect locals roots).IsEmpty)
                        |> Map.keys
                        |> Set.ofSeq

                    if moves.IsEmpty then None else Some(issue.Loan, moves)
                elif
                    carrierGuardIds.Contains issue.Loan
                    && not (state.HeldTokenLoans.Contains issue.Loan)
                    && not (state.CaptureLoans.Contains issue.Loan)
                then
                    None
                elif state.SourceGuards.Contains issue.Loan then
                    let root = issue.Place.Root

                    Some(
                        issue.Loan,
                        Set.union
                            (Map.tryFind root wholeStores |> Option.defaultValue Set.empty)
                            (Map.tryFind root scopeEnds |> Option.defaultValue Set.empty)
                    )
                else
                    match useCarriers issue carriers |> List.map (snd >> _.Root) |> List.distinct with
                    | [ root ] -> Map.tryFind root wholeStores |> Option.map (fun stores -> issue.Loan, stores)
                    | _ -> None)
            |> Map.ofSeq

        for loan, stores in Map.toSeq storeKills do
            for store in stores do
                loanKills.Add(loan, store)

        storeKills

    // The places one point uses for a loan: its values' places (`rootPlaces`, the same
    // for every loan) and its instruction's implicit use. Reclaim reads the captured
    // allocator, not borrowed payload elements: only allocation backing stays live
    // through cleanup. A place rooted in `moved` (a self guard's carrier moved out whole
    // here, selfGuard) is not a use.
    let private pointUses
        (accessPass: AccessPass)
        (issue: LoanIssue)
        (moved: Set<LocalId>)
        instruction
        (rootPlaces: Place list)
        =
        let implicitUse =
            match instruction with
            | Some(MirStoreField(local, _, _)) -> Some { Root = local; Projections = [] }
            | Some(MirStorageReclaim place) when accessPass.State.AllocationBackingLoans.Contains issue.Loan ->
                Some
                    { Root = place.Root
                      Projections = place.FieldPath |> List.map (snd >> FieldProjection) }
            | Some(MirStorageReclaim _)
            | Some(MirDeclareLocal _)
            | Some((MirInitializeLocal _ | MirStoreLocal _))
            | Some(MirSnapshotLocal _)
            | Some(MirEvaluate _)
            | Some(MirRegisterCleanup _)
            | Some(MirRunCleanups _)
            | Some(MirRetireLocal _)
            | Some(MirStorageDead _)
            | Some(MirReserveArgument _)
            | Some(MirReleaseArgument _)
            | Some(MirCancellationSnapshot _)
            | Some(MirSuspendPoint _)
            | None -> None

        rootPlaces @ (implicitUse |> Option.toList)
        |> List.filter (fun place -> not (moved.Contains place.Root))

    // The places a point that also kills the loan uses before that kill
    // (COINCIDENT-USE-LIVENESS-001: a point's issues, then its uses, then its kill, then its
    // own accesses). They are the instruction's value operands (`rootPlaces`): a kill of any
    // kind (a store's, a StoredInto carrier's, a scope end's) happens after the instruction
    // has read its operands, so a read of any carrier of the loan there (`s = Pass(s)`,
    // `h.S = F(h.S)`, `h.S = h.Pick(..)`, `s = F(v)` for a copy `v`) keeps the loan live up to
    // the point. The
    // instruction's implicit use (the local a field store writes through, a reclaim's
    // backing) is its own effect and follows the kill.
    let private usesBeforeKill (moved: Set<LocalId>) (rootPlaces: Place list) =
        rootPlaces |> List.filter (fun place -> not (moved.Contains place.Root))

    let private loanUses
        (accessPass: AccessPass)
        (selected: LoanId -> bool)
        (lifetimeKills: Map<LoanId, Set<PointId>>)
        =
        let issues = accessPass.State.Issues
        let carrierGuardIds = accessPass.State.CarrierGuardIds
        let successorsByPoint = accessPass.SuccessorsByPoint
        let valuePlaces = valuePlaces accessPass.Origins.Boundary.Calls.Definitions
        let useCarriers = useCarriers accessPass
        let reachable = reachableIn accessPass "loan use recovery"
        let movedWholeLocals = movedWholeLocals accessPass

        // Each entry's value places, computed once for every loan and only when a loan
        // reaches the entry.
        let entries =
            accessPass.Entries
            |> List.map (fun (pointId, _, instruction, roots) ->
                pointId, instruction, lazy (roots |> List.collect valuePlaces))

        let uses =
            [ for issue, carriers in issues |> Seq.filter (fst >> _.Loan >> selected) do
                  let movedCarrierEndsGuard = selfGuard accessPass.State issue carriers
                  let carriers = useCarriers issue carriers
                  // A derived loan may reuse a mutable local that held an older
                  // value. Only uses reachable after this issue belong to the
                  // new authority; earlier reads are uses of that older value.
                  let reachableUses =
                      let kills = Map.tryFind issue.Loan lifetimeKills |> Option.defaultValue Set.empty
                      reachable successorsByPoint kills.Contains issue.Point
                  // Reassigned carriers have uses of older values before this issue.
                  // Such uses do not belong to the new captured-place guard.
                  let guardReachable =
                      if carrierGuardIds.Contains issue.Loan then
                          Some(reachable successorsByPoint (fun _ -> false) issue.Point)
                      else
                          None

                  for pointId, instruction, rootPlaces in entries do
                      if
                          reachableUses.Contains pointId
                          && (guardReachable |> Option.forall (Set.contains pointId))
                      then
                          let moved =
                              if movedCarrierEndsGuard then
                                  Map.tryFind pointId movedWholeLocals |> Option.defaultValue Set.empty
                              else
                                  Set.empty

                          let usedCarrier (used: Place list) =
                              carriers
                              |> Seq.tryPick (fun (supportingIssue, carrier) ->
                                  if
                                      used |> List.exists (Relations.placeOverlaps carrier)
                                      && carrierReaches
                                          accessPass.Recovery
                                          accessPass.State.CarrierOrigins
                                          supportingIssue
                                          carrier
                                          pointId
                                  then
                                      Some carrier
                                  else
                                      None)

                          match usedCarrier (pointUses accessPass issue moved instruction rootPlaces.Value) with
                          | Some carrier ->
                              let killed =
                                  Map.tryFind issue.Loan lifetimeKills |> Option.exists (Set.contains pointId)

                              let beforeKill =
                                  not killed || (usedCarrier (usesBeforeKill moved rootPlaces.Value)).IsSome

                              yield issue.Loan, pointId, beforeKill, carrier
                          | None -> () ]

        uses

    // A loan a token overwrite retires (tokenOverwriteKills) stays live up to that
    // overwrite when one of its carriers is used after it: the old referent is still read
    // there, so a write through `m` before the overwrite still conflicts. The overwrite is
    // then the loan's use at its own kill point (read before the kill, so the store itself
    // does not conflict), witnessed by the carrier of the later use. Only an overwrite the
    // loan reaches from its issue is such a use.
    let private overwrittenTokenUses
        (accessPass: AccessPass)
        (otherKills: Map<LoanId, Set<PointId>>)
        (lifetimeKills: Map<LoanId, Set<PointId>>)
        (tokenKills: (LoanId * PointId) list)
        =
        if tokenKills.IsEmpty then
            []
        else
            let retired = tokenKills |> List.map fst |> Set.ofList
            let reachable = reachableIn accessPass "token overwrite use recovery"
            let successors = accessPass.SuccessorsByPoint

            let issuedAt =
                accessPass.State.Issues
                |> Seq.filter (fst >> _.Loan >> retired.Contains)
                |> Seq.map (fun (issue, _) -> issue.Loan, issue.Point)
                |> Map.ofSeq

            let laterUses =
                loanUses accessPass retired.Contains otherKills
                |> List.groupBy (fun (loan, _, _, _) -> loan)
                |> Map.ofList

            let killsIn (kills: Map<LoanId, Set<PointId>>) loan =
                Map.tryFind loan kills |> Option.defaultValue Set.empty

            [ for loan, store in tokenKills do
                  let uses = Map.tryFind loan laterUses |> Option.defaultValue []

                  if
                      not uses.IsEmpty
                      && (reachable successors (killsIn lifetimeKills loan).Contains issuedAt[loan]).Contains store
                  then
                      let afterStore = reachable successors (killsIn otherKills loan).Contains store

                      match uses |> List.tryFind (fun (_, point, _, _) -> afterStore.Contains point) with
                      | Some(_, _, _, carrier) -> yield loan, store, true, carrier
                      | None -> () ]

    // Ending the storage of every carrier ends that loan's lifetime. The same
    // lowering-owned event handles ordinary exits and cyclic redeclaration:
    // a later declaration starts fresh storage, rather than killing an old loan
    // merely because another trip happens to declare a local with the same ID.
    let private addScopeKills (accessPass: AccessPass) =
        let issues = accessPass.State.Issues
        let loanKills = accessPass.State.LoanKills
        let successorsByPoint = accessPass.SuccessorsByPoint
        let useCarriers = useCarriers accessPass
        let reachable = reachableIn accessPass "scope-end loan kill recovery"

        let scopeEnds =
            accessPass.Entries
            |> List.choose (fun (pointId, _, instruction, _) ->
                instruction
                |> Option.bind MirInstruction.storageEnd
                |> Option.map (fun local -> local, pointId))

        let endingPoints =
            scopeEnds
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let beforeEnd = Dictionary<PointId * LocalId, Set<PointId>>()

        let reachableBeforeEnd issuePoint root =
            match beforeEnd.TryGetValue((issuePoint, root)) with
            | true, points -> points
            | _ ->
                let ends = Map.tryFind root endingPoints |> Option.defaultValue Set.empty
                let points = reachable successorsByPoint ends.Contains issuePoint
                beforeEnd.Add((issuePoint, root), points)
                points

        for issue, carriers in issues do
            let roots = useCarriers issue carriers |> List.map (snd >> _.Root) |> List.distinct

            for local, ending in scopeEnds do
                if
                    List.contains local roots
                    && (reachableBeforeEnd issue.Point local).Contains ending
                    && roots
                       |> List.forall (fun root ->
                           root = local || not ((reachableBeforeEnd issue.Point root).Contains ending))
                then
                    loanKills.Add(issue.Loan, ending)

    // The child's reservation of one place: exclusive (a Change) or shared.
    let private reserveStructuredChild (accessPass: AccessPass) pointId afterPoint exclusive source =
        let state = accessPass.State
        let issues = state.Issues
        let structuredReservations = state.StructuredReservations
        let structuredSharedLoans = state.StructuredSharedLoans
        let loan = LoanId.create state.NextLoan
        state.NextLoan <- state.NextLoan + 1

        if exclusive then
            structuredReservations.Add
                { Loan = loan
                  Place = source
                  ReservedAt = pointId
                  ActivatedAt = afterPoint |> Option.orElse (Some pointId)
                  CompletedAt = None }
        else
            structuredSharedLoans.Add loan |> ignore

            issues.Add(
                { Loan = loan
                  Place = source
                  Kind = SharedLoan
                  Point = pointId },
                ResizeArray [ source ]
            )

        loan

    let private carrying (accessPass: AccessPass) (captured: Place) =
        accessPass.State.Issues
        |> Seq.filter (fun (_, carriers) ->
            carriers
            |> Seq.exists (fun carrier -> carries carrier captured || carries captured carrier))
        |> Seq.map fst
        |> Seq.toList

    // G1b (RR-09, WC-08): Scope joins a structured child only after the scope body
    // returns, so the child outlives the function that starts it. A place the child
    // borrows (a Look or Change capture, which holds the captured place's address, the
    // loans a capture carries, and a Take-captured parameter value's incoming borrow)
    // outlives that function only when it is a Look or Change capture of the scope body
    // that starts the child on its own scope parameter (or the incoming borrow of any of
    // its captures): the scope's caller holds the body closure, and so the places its
    // by-address captures name, until the join. A Take or copy capture lives in the
    // body's frame. Any other borrowed place (a local, a parameter of a
    // helper the scope is passed to, a capture of a body starting a child on an outer
    // scope) escapes (SEM351): a boundary relation cannot carry it to the caller.
    let private rejectEscapingChildBorrows
        (accessPass: AccessPass)
        pointId
        (scope: MirValue)
        (work: MirValue)
        captures
        =
        let recovery = accessPass.Recovery
        let state = accessPass.State
        let place = place accessPass.Origins.Boundary.Calls.Definitions
        let carrying = carrying accessPass

        let parameters = recovery.Function.Parameters |> List.map _.LocalId |> Set.ofList

        let canCarry typeId =
            typeId = recovery.Builtins.StringView
            || recovery.BorrowTypes.Contains typeId
            || recovery.CallableTypes.Contains typeId

        // Only a Look or Change capture holds the address of the caller's place. A Take
        // (or copy) capture is a value in the body's own frame, which dies before the
        // join: only its incoming borrow (the caller's place it lends) outlives the body.
        let byAddress =
            recovery.Function.Parameters
            |> List.filter (fun parameter ->
                match parameter.Mode with
                | Look
                | Change -> true
                | Take -> false)
            |> List.map _.LocalId
            |> Set.ofList

        let held =
            match recovery.ScopeBodyCaptures, place [] scope with
            | Some bodyCaptures, Some scopePlace when
                parameters.Contains scopePlace.Root
                && not (bodyCaptures.Contains scopePlace.Root)
                ->
                fun (borrowed: Place, incoming) ->
                    bodyCaptures.Contains borrowed.Root
                    && (incoming || byAddress.Contains borrowed.Root)
            | Some _, _
            | None, _ -> fun _ -> false

        // The caller supplies a parameter's allocator and answers for its lifetime (as
        // for a store into a Change parameter, BorrowForwarding).
        let carried captured =
            carrying captured
            |> List.filter (fun issue ->
                not (
                    state.AllocationBackingLoans.Contains issue.Loan
                    && parameters.Contains issue.Place.Root
                ))
            |> List.map (fun issue -> issue.Place, false)

        // A taken value lends what it carries, and a parameter's value its incoming
        // borrow (flagged true); a Look or Change capture also borrows the captured place
        // itself, by its address.
        let taken (value: MirValue) =
            place [] value
            |> Option.map (fun captured ->
                (if canCarry value.Type && parameters.Contains captured.Root then
                     [ captured, true ]
                 else
                     [])
                @ carried captured)
            |> Option.defaultValue []

        let borrowed (capture: MirValue) =
            match BorrowForms.passing capture with
            | ValuePassing.PassedArgument(_, (Look | Change), _, _, passed) ->
                place [] passed
                |> Option.map (fun captured -> (captured, false) :: carried captured)
                |> Option.defaultValue []
            | ValuePassing.PassedArgument(_, Take, _, _, passed) -> taken passed
            | ValuePassing.NoPassingForm -> []

        // A closure literal's captures, or a named closure taken whole (its captures
        // were loaned where it was stored, and it carries those loans).
        let borrowedPlaces =
            match captures with
            | Some captures -> captures |> List.collect (snd >> borrowed)
            | None -> taken work

        // The trusted Spawn declaration's own body hands its parameters to the primitive:
        // that is the primitive's definition, and every use is checked where it is bound.
        let primitiveDefinition =
            recovery.Function.ConcurrencyPrimitive = Some StructuredChildStart

        if not primitiveDefinition && borrowedPlaces |> List.exists (held >> not) then
            RecoveryProblem.setRule
                recovery.Problem
                (BorrowRecoveryFacts.violation
                    recovery
                    (BorrowedResultEscape BorrowEscapeWitness.unnamed)
                    (BorrowRecoveryFacts.locationOf recovery pointId))
                "MIR061 a structured child borrows a place that does not outlive the scope's join"

    // A structured child start reserves each place its closure captures, until Scope
    // joins the child. Returns the closures the starts hand to their children (by
    // reference): their captures have this one owner, so the closure-literal capture
    // accesses (addCallAndCaptureAccesses) skip them.
    let private addStructuredChildReservations (accessPass: AccessPass) =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        let state = accessPass.State
        let place = place typeDefinitions
        let carrying = carrying accessPass
        let structuredWork = HashSet<MirValue>(HashIdentity.Reference)

        for pointId, afterPoint, _, roots in accessPass.Entries do
            let reserve = reserveStructuredChild accessPass pointId afterPoint

            for value in roots |> List.collect values do
                match value.Kind with
                | MirBinary(scope, MirStructuredChildStart _, ({ Kind = MirClosedThunk(_, captures, _, _, _) } as work)) ->
                    structuredWork.Add work |> ignore
                    rejectEscapingChildBorrows accessPass pointId scope work (Some captures)

                    for _, capture in captures do
                        match capture.Kind with
                        // A Look or Change capture holds the captured place itself (a
                        // later write or reassignment of it in the body meets the child)
                        // and the loan it carries: shared for Look, the carried exclusive
                        // loan's place for Change.
                        | MirPass(_, (Look | Change as mode), _, _, passed) ->
                            let mode = captureAuthority typeDefinitions mode passed

                            place [] passed
                            |> Option.iter (fun captured ->
                                let carried =
                                    carrying captured
                                    |> List.tryFind (fun issue -> mode <> Change || issue.Kind = ExclusiveLoan)
                                    |> Option.map _.Place

                                captured :: Option.toList carried
                                |> List.distinct
                                |> List.iter (reserve (mode = Change) >> ignore))
                        // A Take capture transfers the taken value into the child (BA1):
                        // the child holds every dependency the value carries, so each
                        // lending loan it carries is reserved for the child, exclusively
                        // when it is exclusive, as one authority with that loan. Another
                        // dependency (backing, an event) rides with a lending loan of the
                        // same place, or else is held shared. A value that carries no
                        // loan borrows nothing.
                        | MirPass(_, Take, _, _, passed) ->
                            place [] passed
                            |> Option.iter (fun captured ->
                                let carried = carrying captured

                                let lent (issue: LoanIssue) =
                                    issue.Kind = ExclusiveLoan || issue.Kind = SharedLoan

                                for issue in carried do
                                    if lent issue then
                                        let loan = reserve (issue.Kind = ExclusiveLoan) issue.Place
                                        state.SameAuthorityLoans.Add(issue.Loan, loan)
                                    elif
                                        not (
                                            carried
                                            |> List.exists (fun other ->
                                                lent other && Relations.placeOverlaps other.Place issue.Place)
                                        )
                                    then
                                        reserve false issue.Place |> ignore)
                        | _ -> ()
                | MirBinary(scope, MirStructuredChildStart _, work) ->
                    rejectEscapingChildBorrows accessPass pointId scope work None
                | _ -> ()

        structuredWork

    // The caller access of a Take operand (D-2): a retiring Take of a named place
    // transfers it to a new owner, and a non-retiring one copies it, which reads it.
    // A Take of a computed value (an inline view, a
    // call result) transfers the value and what it carries (BA1), never the place a
    // view of it names: the reached backing is written when the value carries write
    // authority and read otherwise, by BorrowClassifier.authority. A value whose borrow
    // shape substitution decides moves the place (fail closed).
    let private callAccessRules (accessPass: AccessPass) structuredWork : CallAccessRules =
        let origins = accessPass.Origins
        let recovery = accessPass.Recovery

        { StructuredWork = structuredWork
          Pass = accessPass
          TakeClassifier =
            MirParameterPassing.borrowClassifier
                recovery.Builtins.StringView
                recovery.TypeParameters.Contains
                origins.Boundary.Calls.Definitions
                origins.Boundary.FixedArrays }

    // A callee's summary access reaches the caller through the argument's own place.
    // A path into a view-struct argument is not resolved to the backing its
    // initializer borrows: the argument's loans already cover that backing, and
    // an access resolved there would conflict with the very loan the call uses.
    // An argument with no place (a computed value) keeps the relation boundary.
    let private argumentAccessPlace
        (accessPass: AccessPass)
        (signature: BoundarySignature)
        (arguments: MirValue list)
        (target: BoundaryPlace)
        =
        let origins = accessPass.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let boundaryPlace = boundaryPlace origins
        let argumentPlace = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let namesArgumentPlace = namesArgumentPlace origins.Blocks

        let passed =
            BoundarySignature.item signature.HasReceiver target arguments
            |> Option.map (fun argument ->
                match argument.Kind with
                | MirPass(_, _, _, _, nested) -> nested
                | _ -> argument)

        match passed with
        | Some passed when namesArgumentPlace passed ->
            argumentPlace [] passed
            |> Option.bind (fun argumentPlace ->
                appendProjections typeDefinitions passed.Type target.Path argumentPlace.Projections
                |> Option.map (fun projections ->
                    { argumentPlace with
                        Projections = projections }))
            |> Option.orElseWith (fun () -> boundaryPlace signature arguments target)
        | _ -> boundaryPlace signature arguments target

    // A write token lent by Look (to a callee or a closure) lends its referent
    // exclusively (OD2b): a write access of the passed place. Whether the token has
    // that authority at all (the shared downgrade) is BorrowTokenReach's.
    let private addLentTokenWrite (accessPass: AccessPass) pointId (source: Place) =
        accessPass.Accesses.Add
            { Point = pointId
              Place = source
              Kind = WriteAccess }

    let private takeAccess (rules: CallAccessRules) retires (passed: MirValue) =
        let namesArgumentPlace = namesArgumentPlace rules.Pass.Origins.Blocks
        let takeClassifier = rules.TakeClassifier

        if namesArgumentPlace passed then
            if retires then Some MoveAccess else Some ReadAccess
        else
            match BorrowClassifier.authority takeClassifier Take passed.Type with
            | Some(Some(TransferSource true)) -> Some WriteAccess
            | Some(Some(TransferSource false)) -> Some ReadAccess
            | Some None -> None
            | Some(Some(SharedSource | ExclusiveSource | WriteTokenSource))
            | None -> Some MoveAccess

    // A receiver call whose result shares and is backed by a path under its receiver,
    // and which the receiver's next change does not invalidate.
    let private stableReceiver call =
        call
        |> Option.exists (fun ((signature: BoundarySignature), _, relations, _, _) ->
            if not signature.HasReceiver then
                false
            else
                let relations = RelationDescriptor.relations relations

                // The shared half of a mixed-authority pair (FN3 stage 2, obligation 8) is
                // never stable: its exclusive partner on the same place writes through the
                // value, so the call keeps the Change receiver's access.
                let paired target =
                    relations
                    |> List.exists (function
                        | ExclusiveBorrow(partner, _) -> partner = target
                        | _ -> false)

                (relations
                 |> List.exists (function
                     | SharedBorrow({ Root = ResultRoot } as target, sources) ->
                         not (paired target)
                         && sources
                            |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                     | _ -> false))
                && (relations
                    |> List.exists (function
                        | BackedBy({ Root = ResultRoot }, sources) ->
                            sources
                            |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                        | _ -> false))
                && (relations
                    |> List.exists (function
                        | InvalidatedBy({ Root = ResultRoot }, NextChange { Root = ReceiverRoot }) -> true
                        | _ -> false)
                    |> not))

    let private addArgumentAccesses (rules: CallAccessRules) pointId call (arguments: MirValue list) =
        let origins = rules.Pass.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let namesArgumentPlace = namesArgumentPlace origins.Blocks
        let accesses = rules.Pass.Accesses
        let argumentPlace = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let argumentAccessPlace = argumentAccessPlace rules.Pass
        let addLentTokenWrite = addLentTokenWrite rules.Pass
        let takeAccess = takeAccess rules

        // A resolved call lists its arguments in parameter order (BorrowCalls); the
        // summary and the modes below index them by parameter.
        let arguments =
            match call with
            | Some(_, _, _, _, ordered) -> ordered
            | None -> arguments

        let stableReceiver = stableReceiver call

        // A named place passed by a retiring Take leaves this body: the callee holds
        // what the value owns and what it carries as unrelated parts, so a loan of the
        // value's own storage conflicts even when only the value itself carries it.
        // The value walk (addTransferAccess) records the transfer every Take makes.
        for argument in arguments do
            match BorrowForms.passing argument with
            | ValuePassing.PassedArgument(_, Take, true, _, passed) when namesArgumentPlace passed ->
                argumentPlace [] passed
                |> Option.iter (fun place ->
                    accesses.Add
                        { Point = pointId
                          Place = place
                          Kind = MoveAccess })
            | ValuePassing.PassedArgument _
            | ValuePassing.NoPassingForm -> ()

        match
            call
            |> Option.bind (fun ((signature: BoundarySignature), _, _, summary, _) ->
                summary |> Option.map (fun value -> signature, value))
        with
        | Some(signature, summary) ->
            for access in AccessSummary.accesses summary do
                let argument =
                    BoundarySignature.item signature.HasReceiver { access.Target with Path = [] } arguments

                match argumentAccessPlace signature arguments access.Target with
                | Some place ->
                    let kind =
                        match access.AccessKind, argument with
                        | (AccessLook | AccessRetain), _ -> Some ReadAccess
                        | AccessChange, _ -> Some WriteAccess
                        // A named Take argument's accesses are recorded above and by the
                        // value walk, whether or not the callee has a summary.
                        | AccessTake, Some { Kind = MirPass(_, _, _, _, passed) } when namesArgumentPlace passed -> None
                        | AccessTake, Some { Kind = MirPass(_, _, retires, _, passed) } -> takeAccess retires passed
                        | AccessTake, _ -> Some MoveAccess
                        | AccessInvalidate, _ -> Some InvalidateAccess

                    // A Change of a write token the callee holds by Look is a write
                    // through the lent token.
                    let lentToken =
                        match argument with
                        | Some { Kind = MirPass(_, Look, _, _, passed) } ->
                            MirParameterPassing.writeToken typeDefinitions passed.Type
                        | _ -> false

                    match kind with
                    | Some WriteAccess when lentToken -> addLentTokenWrite pointId place
                    | Some kind ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = kind }
                    | None -> ()
                | None -> ()
        | None ->
            for argument in arguments do
                match argument.Kind with
                | MirPass(0, Change, _, _, _) when stableReceiver -> ()
                | MirPass(_, Change, _, _, passed) ->
                    argumentPlace [] passed
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = WriteAccess })
                // A directly held write token passed by Look lends exclusive authority
                // over its referent (OD2b): without a summary, the callee may write it.
                | MirPass(_, Look, _, _, passed) when MirParameterPassing.writeToken typeDefinitions passed.Type ->
                    argumentPlace [] passed |> Option.iter (addLentTokenWrite pointId)
                // Take operands are recorded above and by the value walk.
                | _ -> ()

    let private addBoundaryEventAccesses
        (accessPass: AccessPass)
        pointId
        ((signature: BoundarySignature), _, relations, _, arguments)
        =
        let boundaryPlace = boundaryPlace accessPass.Origins
        let accesses = accessPass.Accesses

        RelationDescriptor.relations relations
        |> List.iter (function
            | InvalidatedBy(target, event) when target = eventPlace event ->
                boundaryPlace signature arguments target
                |> Option.iter (fun place ->
                    accesses.Add
                        { Point = pointId
                          Place = place
                          Kind = eventAccessKind event })
            | _ -> ())

    let private addBoundaryCrossingDemands
        (accessPass: AccessPass)
        pointId
        ((signature: BoundarySignature), _, relations, _, arguments)
        =
        let boundaryPlace = boundaryPlace accessPass.Origins
        let crossingDemands = accessPass.CrossingDemands

        RelationDescriptor.relations relations
        |> List.iter (function
            | CrossingRequirement(target, fact) ->
                boundaryPlace signature arguments target
                |> Option.iter (fun place ->
                    crossingDemands.Add
                        { Point = pointId
                          Place = place
                          Fact = fact })
            | _ -> ())

    // One call's accesses: its argument accesses (the applied summary, or the
    // parameter modes) and its boundary events and crossing demands. `arguments`
    // are the call's own; a callable call passes its callable value first.
    let private addCallBoundaryAccesses (rules: CallAccessRules) pointId call =
        let addBoundaryEventAccesses = addBoundaryEventAccesses rules.Pass
        let addBoundaryCrossingDemands = addBoundaryCrossingDemands rules.Pass

        call
        |> Option.iter (fun call ->
            addBoundaryEventAccesses pointId call
            addBoundaryCrossingDemands pointId call)

    let private addCallAccesses rules pointId call arguments =
        addArgumentAccesses rules pointId call arguments
        addCallBoundaryAccesses rules pointId call

    let private addCallableAccesses rules pointId call arguments =
        addCallAccesses rules pointId call arguments

    let private addThreadCaptureDemands
        (accessPass: AccessPass)
        pointId
        factForMode
        (captures: (FieldId * MirValue) list)
        =
        let place = place accessPass.Origins.Boundary.Calls.Definitions
        let crossingDemands = accessPass.CrossingDemands

        captures
        |> List.iter (fun (_, (capture: MirValue)) ->
            match capture.Kind with
            | MirPass(_, mode, _, _, passed) ->
                factForMode mode
                |> Option.iter (fun fact ->
                    place [] passed
                    |> Option.iter (fun place ->
                        crossingDemands.Add
                            { Point = pointId
                              Place = place
                              Fact = fact }))
            | _ -> ())

    // The arguments a call's evaluation reads. An argument the callee receives by
    // address (a Change place, or a Look place the passing rule lends by address)
    // is reached by the callee's summary through its own place (argumentAccessPlace),
    // so evaluating it reads nothing more (BR-54). Every other argument is read where
    // the caller evaluates it: a Look argument passed by value is copied at the call,
    // whatever the summary says. Without a summary every argument is read.
    let private readArguments
        (accessPass: AccessPass)
        ((signature: BoundarySignature), _, relations, summary: AccessSummary option, arguments: MirValue list)
        =
        let origins = accessPass.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let argumentPlace = argumentPlace typeDefinitions origins.Blocks origins.Affine
        let namesArgumentPlace = namesArgumentPlace origins.Blocks

        let borrowCapable =
            MirParameterPassing.borrowCapable typeDefinitions origins.Boundary.FixedArrays

        match summary with
        | None -> arguments
        | Some _ ->
            let modes =
                arguments
                |> List.map (fun argument ->
                    match argument.Kind with
                    | MirPass(_, mode, _, _, _) -> mode
                    | _ -> Look)

            let passing =
                MirParameterPassing.ofSignature
                    borrowCapable
                    signature.HasReceiver
                    modes
                    (arguments |> List.map _.Type)
                    relations

            List.zip arguments passing
            |> List.filter (fun (argument, passing) ->
                match argument.Kind with
                | MirPass(_, (Change | Look), _, _, passed) when passing = PassByAddress && namesArgumentPlace passed ->
                    (argumentPlace [] passed).IsNone
                | _ -> true)
            |> List.map fst

    // The locals a closure of the body captures, in any mode: calling the closure can
    // replace or release them where the body shows no access of them, so an owner stored
    // in one is not followed (stableBackingMoves, WC-13). Every place a capture value
    // names counts, nested ones included (an over-approximation, fail-closed).
    let private closureCapturedLocals typeDefinitions (values: MirValue list) =
        let place = place typeDefinitions

        let rec roots (value: MirValue) =
            (place [] value |> Option.map _.Root |> Option.toList)
            @ (MirValue.children value |> List.collect roots)

        let rec captured (value: MirValue) =
            let nested = MirValue.children value |> List.collect captured

            match value.Kind with
            | MirClosedThunk(_, captures, _, _, _) -> (captures |> List.collect (snd >> roots)) @ nested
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
            | MirInvokeSuccess _
            | MirInvokeFailure _
            | MirScratchAllocator _ -> nested
            | MirAwait _ -> MirAsync.unstrippedAwait value

        values |> List.collect captured |> Set.ofList

    // Moving an owned array moves its descriptor; its heap elements stay where the
    // loans into them point, so the move neither reads nor moves them, when the owner it
    // moves into is a stored local or field whose later move, release or replacement
    // resolves back to the array (addStableOwnerAccesses, WC-13): the array is the value
    // of a local or field store, or a component of a product or case value stored there,
    // and the store's root is a local no closure captures, written directly (not through
    // a MutView, whose referent's owner storesReaching does not see). These transfers,
    // each with the array it moves, are the instruction's stable backing moves. Every
    // other move of an array (a call argument, a result, a fixed-array element, a
    // temporary, a captured or viewed owner) moves its backing where it happens. Each
    // move is (the transfer, the array, (the store's root, whether the move came through
    // a consuming iterator)).
    let private stableBackingMoves
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (captured: Set<LocalId>)
        (instruction: MirInstruction option)
        =
        let hasKind isKind (typeId: TypeId) =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> isKind definition.Kind)

        let ownedArray (operand: MirValue) =
            operand.Type
            |> hasKind (fun kind ->
                match kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        // A List's elements live behind its descriptor too; it moves stably only into
        // a consuming iterator, whose release this pass follows (a SmallList's inline
        // elements move with it).
        let heapList (operand: MirValue) =
            operand.Type
            |> hasKind (fun kind ->
                match kind with
                | MirList _ -> true
                | _ -> false)

        let viewed (path: (TypeId * FieldId) list) =
            path
            |> List.exists (fun (owner, _) ->
                owner
                |> hasKind (fun kind ->
                    match kind with
                    | MirMutView _ -> true
                    | _ -> false))

        let rec moves (root: LocalId) throughIterator (value: MirValue) =
            let continued = moves root throughIterator

            match value.Kind with
            | MirTransfer(true, _, operand) when ownedArray operand || (throughIterator && heapList operand) ->
                [ value, operand, (root, throughIterator) ]
            | MirProduct(_, fields) -> fields |> List.collect (snd >> continued)
            | MirSumCase(_, _, payload) -> payload |> List.collect continued
            | MirOpaquePack(_, nested) -> continued nested
            // A consuming iterator keeps the array's descriptor (`for x in take a`,
            // `a.IntoIter()`): the iterator owns the backing until it is released. Its
            // stored value is opaque to stableOwnerSources, so the move is marked: an
            // access that moves, replaces or ends the store's root reaches the array
            // (iteratorBackingAccesses, WC-13). A List moved into one is followed too.
            | MirUnary((MirListIntoIter | MirSmallListIntoIter), nested) -> moves root true nested
            // Not followed: the array moves where the value is evaluated.
            | MirTransfer _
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
            | MirPass _
            | MirCall _
            | MirCallableCall _
            | MirClosedThunk _
            | MirInterfaceCall _
            | MirErasedPack _
            | MirUnary _
            | MirBinary _
            | MirAtomicOperation _
            | MirFloatOperation _
            | MirIntegerNamed _
            | MirStructuredCallbackScope _
            | MirFixedArrayValue _
            | MirFixedArrayRepeat _
            | MirField _
            | MirCaseTest _
            | MirCasePayload _
            | MirInvokeSuccess _
            | MirInvokeFailure _
            | MirScratchAllocator _ -> []
            | MirAwait _ -> MirAsync.unstrippedAwait value

        match instruction with
        | Some((MirInitializeLocal(root, value) | MirStoreLocal(root, value))) when not (Set.contains root captured) ->
            moves root false value
        | Some(MirStoreField(root, path, value)) when not (Set.contains root captured) && not (viewed path) ->
            moves root false value
        | Some((MirInitializeLocal _ | MirStoreLocal _))
        | Some(MirStoreField _)
        | Some(MirDeclareLocal _)
        | Some(MirSnapshotLocal _)
        | Some(MirEvaluate _)
        | Some(MirRegisterCleanup _)
        | Some(MirRunCleanups _)
        | Some(MirRetireLocal _)
        | Some(MirStorageDead _)
        | Some(MirStorageReclaim _)
        | Some(MirCancellationSnapshot _)
        | Some(MirSuspendPoint _)
        | Some(MirReserveArgument _)
        | Some(MirReleaseArgument _)
        | None -> []

    // Metadata extraction does not read a container's borrowed elements. Reads
    // needed to obtain a descriptor (calls or view dereferences) still count.
    let private readValuePlaces (accessPass: AccessPass) (stableMoves: (MirValue * MirValue) list) =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        // The success value of a checked element access is a copy: the element was
        // read where the check ran (fixedArrayReadAccess), so a later use of that
        // value names no place here.
        let place = place typeDefinitions

        let argumentPlace =
            argumentPlace typeDefinitions accessPass.Origins.Blocks accessPass.Origins.Affine

        let directCall = directCall accessPass.Origins.Boundary
        let readArguments = readArguments accessPass

        let rec readValuePlaces (value: MirValue) =
            match value.Kind with
            | MirTransfer(true, _, operand) when stableMoves |> List.exists (fst >> (=) value) ->
                descriptorReads operand
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       operand) -> descriptorReads operand
            | MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), index) when
                argumentPlace [] value |> Option.isSome
                ->
                // A nested element read has the same selected place as a root
                // element read; evaluating its index still reads that value.
                argumentPlace [] value
                |> Option.toList
                |> fun selected -> selected @ readValuePlaces index
            | _ ->
                match place [] value, directCall value with
                | Some source, _ -> [ source ]
                | None, Some call -> readArguments call |> List.collect readValuePlaces
                | None, None -> MirValue.children value |> List.collect readValuePlaces

        and descriptorReads (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ -> []
            | MirPass(_, Look, _, _, nested)
            | MirOpaquePack(_, nested) -> descriptorReads nested
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> readValuePlaces value
                | _ -> descriptorReads receiver
            | _ -> readValuePlaces value

        readValuePlaces

    // The suspensions of a body whose awaits are not lowered yet: its AwaitPlan, from
    // SemanticGeneric on (T3.4). After Primitive lowering the suspend markers carry them.
    let private plannedSuspensions (accessPass: AccessPass) =
        let function' = accessPass.Recovery.Function
        let pointIds = accessPass.Recovery.PointIds
        let point block index = pointIds[(block, index)]

        (if
             function'.Blocks
             |> List.exists (fun block ->
                 block.Instructions |> List.exists (MirInstruction.suspension >> Option.isSome))
         then
             []
         else
             function'.AwaitPlan)
        |> List.map (fun planned ->
            point planned.BlockId planned.InstructionIndex, planned.LiveLocals @ planned.PendingLiveLocals)
        |> Map.ofList

    let private addSuspensionDemands
        (accessPass: AccessPass)
        (plannedSuspensions: Map<PointId, LocalId list>)
        pointId
        (instruction: MirInstruction option)
        =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        let localTypes = accessPass.State.LocalTypes
        let crossingFacts = queryCrossingFacts accessPass.AccessFacts.Crossing
        let suspensionDemands = accessPass.SuspensionDemands

        let retainedBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition -> MirFacts.isViewDescriptor definition.Kind)

        let suspensionLocals =
            match instruction |> Option.bind MirInstruction.suspension with
            | Some(liveLocals, pendingLiveLocals) -> liveLocals @ pendingLiveLocals
            | None -> Map.tryFind pointId plannedSuspensions |> Option.defaultValue []

        suspensionLocals
        |> List.distinct
        |> List.iter (fun local ->
            Map.tryFind local localTypes
            |> Option.iter (fun typeId ->
                let place = { Root = local; Projections = [] }
                let contextFacts = crossingFacts typeId

                if contextFacts.Contains NoSuspendRequired then
                    suspensionDemands.Add
                        { Point = pointId
                          Place = place
                          Requirement = NoSuspendRequirement }

                if retainedBackingType typeId then
                    suspensionDemands.Add
                        { Point = pointId
                          Place = place
                          Requirement = RetainedSharedBackingRequirement }

                if contextFacts.Contains NoSendRequired then
                    suspensionDemands.Add
                        { Point = pointId
                          Place = place
                          Requirement = ContextRequirement NoSendRequired }))

    let private entryTerminator (accessPass: AccessPass) pointId (instruction: MirInstruction option) =
        if instruction.IsNone then
            DenseMap.tryFind pointId accessPass.TerminatorsByPoint |> Option.flatten
        else
            None

    let internal fixedArrayReadAccess
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        blocks
        affineScope
        pointId
        (value: MirValue)
        =
        match value.Kind with
        | MirBinary(_, (MirFixedArrayGetChecked | MirFixedArrayGetMutChecked | MirFixedArrayIndex), _) ->
            argumentPlace typeDefinitions blocks affineScope [] value
            |> Option.map (fun place ->
                { Point = pointId
                  Place = place
                  Kind = ReadAccess })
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
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> None
        | MirAwait _ -> MirAsync.unstrippedAwait value

    let internal addReadAccesses (accessPass: AccessPass) stableMoves pointId terminatorCall roots =
        let readArguments = readArguments accessPass
        let readValuePlaces = readValuePlaces accessPass stableMoves
        let accesses = accessPass.Accesses

        // A terminator call's roots are its arguments.
        let readValues =
            terminatorCall |> Option.map readArguments |> Option.defaultValue roots

        for value in readValues do
            match
                fixedArrayReadAccess
                    accessPass.Origins.Boundary.Calls.Definitions
                    accessPass.Origins.Blocks
                    accessPass.Origins.Affine
                    pointId
                    value
            with
            | Some access -> accesses.Add access
            | None ->
                for place in readValuePlaces value do
                    accesses.Add
                        { Point = pointId
                          Place = place
                          Kind = ReadAccess }

    let private addOperatorAccesses (rules: CallAccessRules) pointId (value: MirValue) =
        let origins = rules.Pass.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let affineValue = affineValueFor origins.Blocks origins.Affine
        let accesses = rules.Pass.Accesses

        let write narrowed operand =
            place [] operand
            |> Option.iter (fun source ->
                accesses.Add
                    { Point = pointId
                      Place = narrowed source
                      Kind = WriteAccess })

        // Creating an exclusive view writes its source where it is evaluated,
        // whether or not a carrier stores it; a partition and an in-place
        // mutation write their whole receiver.
        match MirOperation.valueClassification typeDefinitions value with
        | Some use' ->
            match use'.Classification.ExclusiveUse with
            | ExclusiveLoanUse -> write (compilerKnownLoanSource affineValue value) use'.Operand
            | ExclusivePartitionUse
            | ReceiverMutationUse -> write id use'.Operand
            | NoExclusiveUse -> ()
        | None -> ()

    // A retiring transfer moves its place (D-3): `let n = m`, a struct, tuple
    // or case field, an assignment or a return take the value away as `take m`.
    let private addTransferAccess (rules: CallAccessRules) stableMoves pointId (value: MirValue) =
        let typeDefinitions = rules.Pass.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let accesses = rules.Pass.Accesses

        match value.Kind with
        | MirUnary(MirSharedRelease, operand) ->
            place [] operand
            |> Option.iter (fun source ->
                accesses.Add
                    { Point = pointId
                      Place = source
                      Kind = MoveAccess })
        | MirTransfer(true, _, operand) when not (stableMoves |> List.exists (fst >> (=) value)) ->
            place [] operand
            |> Option.iter (fun source ->
                accesses.Add
                    { Point = pointId
                      Place = source
                      Kind = MoveAccess })
        | MirPass(_, Take, retires, _, passed) ->
            match place [] passed, takeAccess rules retires passed with
            | Some source, Some kind ->
                let access =
                    { Point = pointId
                      Place = source
                      Kind = kind }

                if not (accesses.Contains access) then
                    accesses.Add access
            | _ -> ()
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
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> ()
        | MirAwait _ -> MirAsync.unstrippedAwait value

    // A closure literal's captures access their places where the literal is evaluated
    // (BA2), whatever then holds the closure: an argument, a Runtime Scope child
    // (MirScopeSpawn) or a wrapper call. A Look capture reads its place, a Change
    // capture writes it and a retiring Take capture moves it, so a loan of the place live
    // across that point meets the capture. Two other owners hold Look and Change
    // captures instead: a structured child's reservation, from its start until the
    // join (addStructuredChildReservations), and the capture loans of a closure stored
    // into a carrier (BorrowIssue.issueCaptureDependencies), issued at the store.
    let private addCallAndCaptureAccesses (rules: CallAccessRules) pointId (value: MirValue) =
        let origins = rules.Pass.Origins
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let place = place typeDefinitions
        let directCall = directCall origins.Boundary
        let addThreadCaptureDemands = addThreadCaptureDemands rules.Pass
        let addCallAccesses = addCallAccesses rules
        let addCallableAccesses = addCallableAccesses rules
        let addLentTokenWrite = addLentTokenWrite rules.Pass

        let addAccess kind passed =
            place [] passed
            |> Option.iter (fun source ->
                rules.Pass.Accesses.Add
                    { Point = pointId
                      Place = source
                      Kind = kind })

        let structuredWork = rules.StructuredWork.Contains value

        let captureAccess kind passed =
            if not structuredWork && not (rules.Pass.State.LoanedClosures.Contains value) then
                addAccess kind passed

        match value.Kind with
        | MirBinary(_, MirRetainedCallbackStart _, { Kind = MirClosedThunk(_, captures, _, _, _) }) ->
            addThreadCaptureDemands pointId (fun _ -> Some SendRequired) captures
        | MirClosedThunk(_, captures, _, _, _) ->
            for _, capture in captures do
                match capture.Kind with
                // A directly held write token captured by Look lends its referent
                // exclusively (OD2b): the capture writes the token's place where the
                // closure is built, stored or not, beside a stored closure's exclusive
                // capture loan (BR-80).
                | MirPass(_, Look, _, _, passed) ->
                    match captureAuthority typeDefinitions Look passed with
                    | Change when not structuredWork -> place [] passed |> Option.iter (addLentTokenWrite pointId)
                    | Change -> ()
                    | Look
                    | Take -> captureAccess ReadAccess passed
                | MirPass(_, Change, _, _, passed) -> captureAccess WriteAccess passed
                // A Take capture hands the value to the closure body as a call hands an
                // argument to its callee (addArgumentAccesses).
                | MirPass(_, Take, true, _, passed) when namesArgumentPlace origins.Blocks passed ->
                    addAccess MoveAccess passed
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
                | MirInvokeSuccess _
                | MirInvokeFailure _
                | MirScratchAllocator _ -> ()
                | MirAwait _ -> MirAsync.unstrippedAwait capture
        | MirCall(_, arguments)
        | MirInterfaceCall(_, _, _, arguments, _) -> addCallAccesses pointId (directCall value) arguments
        | MirCallableCall(callable, arguments) -> addCallableAccesses pointId (directCall value) (callable :: arguments)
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
        | MirInvokeSuccess _
        | MirInvokeFailure _
        | MirScratchAllocator _ -> ()
        | MirAwait _ -> MirAsync.unstrippedAwait value

    // The accesses one evaluated value makes where it is evaluated.
    let private addValueAccesses (rules: CallAccessRules) stableMoves pointId (value: MirValue) =
        addOperatorAccesses rules pointId value
        addTransferAccess rules stableMoves pointId value
        addCallAndCaptureAccesses rules pointId value

    let private addTerminatorAccesses (rules: CallAccessRules) pointId terminator terminatorCall =
        let place = place rules.Pass.Origins.Boundary.Calls.Definitions
        let accesses = rules.Pass.Accesses
        let addCallAccesses = addCallAccesses rules
        let addCallableAccesses = addCallableAccesses rules

        let receiverWrite receiver =
            place [] receiver
            |> Option.iter (fun source ->
                accesses.Add
                    { Point = pointId
                      Place = source
                      Kind = WriteAccess })

        match terminator with
        | Some(MirInvoke(_, arguments, _, _))
        | Some(MirInvokeNoPanic(_, arguments, _))
        | Some(MirInvokePanic(_, arguments, _, _))
        | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
        | Some(MirInterfaceInvoke(_, _, _, arguments, _, _, _))
        | Some(MirInterfaceInvokeNoPanic(_, _, _, arguments, _, _))
        | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _, _))
        | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _, _)) ->
            addCallAccesses pointId terminatorCall arguments
        | Some(MirCallableInvoke(callable, arguments, _, _, _)) ->
            addCallableAccesses pointId terminatorCall (callable :: arguments)
        | Some(MirSmallListAdd(receiver, _, _, _))
        | Some(MirCheckedBinary(receiver, MirListAddReserved, _, _, _, _))
        | Some(MirListReserve(receiver, _, _, _))
        | Some(MirSystemListReserve(receiver, _, _, _))
        | Some(MirSmallListSet(receiver, _, _, _, _)) -> receiverWrite receiver
        // An owner creation's payload keeps its stable backing (addStableOwnerAccesses); its
        // move comes from addValueAccesses like every other operand's.
        | Some(MirBoxCreate(_, _, arguments, _, _, _))
        | Some(MirSystemBoxAllocate(_, _, arguments, _, _, _)) ->
            for argument in arguments do
                match BorrowForms.passing argument with
                | ValuePassing.PassedArgument(_, Take, true, _, passed) ->
                    place [] passed
                    |> Option.iter (fun source -> rules.Pass.OwnerCreationPayloads.Add((pointId, source)) |> ignore)
                | ValuePassing.PassedArgument _
                | ValuePassing.NoPassingForm -> ()
        // The other terminators pass no argument under a call contract and write no receiver:
        // their operands' reads and moves come from addReadAccesses and addValueAccesses over
        // the entry's values (MirTerminator.values).
        | Some(MirCheckedBinary _)
        | Some(MirCheckedBinaryFailure _)
        | Some(MirCheckedRefCount _)
        | Some(MirTryResult _)
        | Some(MirReturn _)
        | Some(MirFail _)
        | Some MirPanic
        | Some MirTrap
        | Some(MirGoto _)
        | Some(MirBranch _)
        | Some MirUnreachable
        | None -> ()

    // Whether every loan rooted at a view local formed in place of another place
    // (viewedPlace) is a reborrow through the view: a shared, exclusive or backing loan,
    // never a closure's capture of the local itself or a retention of its slot. Such a
    // local's scope end ends only the view; a captured or retained slot keeps it (F1).
    let private reborrowedViewOnly (accessPass: AccessPass) local =
        let state = accessPass.State

        (viewedPlace accessPass.Origins { Root = local; Projections = [] }).Root
        <> local
        && (state.Issues
            |> Seq.forall (fun (issue, _) ->
                issue.Place.Root <> local
                || (not (state.CaptureLoans.Contains issue.Loan)
                    && (issue.Kind = SharedLoan
                        || issue.Kind = ExclusiveLoan
                        || issue.Kind = BackingLoan))))

    let private addInstructionAccesses
        (accessPass: AccessPass)
        (loanUses: (LoanId * PointId) list)
        pointId
        (instruction: MirInstruction option)
        =
        let accesses = accessPass.Accesses

        match instruction with
        // An exclusive view local formed in place of another place (a BA10 field alias, a
        // checked element view: viewedPlace) whose own slot nothing borrows: its scope end
        // ends the view, and reborrows through it keep the viewed place's loan.
        | Some(MirStorageDead local) when reborrowedViewOnly accessPass local -> ()
        | Some(MirStorageDead local) ->
            accesses.Add
                { Point = pointId
                  Place = { Root = local; Projections = [] }
                  Kind = ScopeEndAccess }
        | Some(MirStorageReclaim place) ->
            accesses.Add
                { Point = pointId
                  Place =
                    { Root = place.Root
                      Projections = place.FieldPath |> List.map (snd >> FieldProjection) }
                  Kind = MoveAccess }
        | Some(MirRetireLocal(local, _)) ->
            // Complete decomposition removes the remaining shell. Payload transfers
            // own their moves; this access independently forbids a live shell capture.
            accesses.Add
                { Point = pointId
                  Place = { Root = local; Projections = [] }
                  Kind = MoveAccess }
        | Some(MirStoreField(local, path, _)) ->
            let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
            let localType = Map.tryFind local accessPass.State.LocalTypes

            let throughMutView =
                localType
                |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirMutView _ -> true
                    | _ -> false)

            let carrier = { Root = local; Projections = [] }
            let fieldPath = path |> List.map (snd >> FieldProjection)

            // A field store through a MutView writes its referent. Its exact
            // exclusive carrier authenticates the backing place; the solver
            // still checks every other overlapping loan at that place.
            let backingPlaces =
                if throughMutView then
                    accessPass.State.Issues
                    |> Seq.choose (fun (issue, carriers) ->
                        if
                            issue.Kind = ExclusiveLoan
                            && carriers |> Seq.contains carrier
                            && List.contains (issue.Loan, pointId) loanUses
                        then
                            Some
                                { issue.Place with
                                    Projections = issue.Place.Projections @ fieldPath }
                        else
                            None)
                    |> Seq.distinct
                    |> Seq.toList
                else
                    []

            // The store also changes what the carrier itself names: a view derived
            // through the carrier (`p.X.AsSpan()`) is a loan of the carrier's place.
            accesses.Add
                { Point = pointId
                  Place =
                    { Root = local
                      Projections = fieldPath }
                  Kind = WriteAccess }

            for backingPlace in backingPlaces do
                accesses.Add
                    { Point = pointId
                      Place = backingPlace
                      Kind = WriteThroughAccess carrier }
        | Some(MirStoreLocal(local, _)) ->
            accesses.Add
                { Point = pointId
                  Place = { Root = local; Projections = [] }
                  Kind = WriteAccess }
        // A lowering-owned initializer or immutable snapshot begins fresh storage
        // (independently checked by flow): no write of an earlier value. Declarations, evaluations (their values' accesses come from
        // addValueAccesses), cleanup registration and runs, cancellation snapshots and
        // suspension points (demands come from addSuspensionDemands) access no place
        // themselves. An argument window's markers access nothing: its loan comes from
        // addArgumentWindows. Retirement above checks loans without moving payloads again.
        | Some(MirSnapshotLocal _)
        | Some((MirInitializeLocal _ | MirStoreLocal _))
        | Some(MirDeclareLocal _)
        | Some(MirEvaluate _)
        | Some(MirRegisterCleanup _)
        | Some(MirRunCleanups _)
        | Some(MirReserveArgument _)
        | Some(MirReleaseArgument _)
        | Some(MirCancellationSnapshot _)
        | Some(MirSuspendPoint _)
        | None -> ()

    // The stable backing moves of one instruction of the body, against the locals the
    // body's closures capture.
    let private bodyStableBackingMoves (accessPass: AccessPass) =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions

        let captured =
            accessPass.Entries
            |> List.collect (fun (_, _, _, roots) -> roots |> List.collect values)
            |> closureCapturedLocals typeDefinitions

        stableBackingMoves typeDefinitions captured

    // Every array that a stable backing move of the body put into an owner: what an owner
    // access or an argument window that does not resolve to its sources may reach.
    let private movedStableBackings (accessPass: AccessPass) =
        let place = place accessPass.Origins.Boundary.Calls.Definitions
        let stableBackingMoves = bodyStableBackingMoves accessPass

        accessPass.Entries
        |> List.collect (fun (_, _, instruction, _) -> stableBackingMoves instruction)
        |> List.choose (fun (_, array, _) -> place [] array)
        |> List.distinct

    // BR-60 with FR-08: an argument window holds the place its argument names shared from
    // the argument's evaluation (the reserve) until the later sequenced arguments are
    // evaluated (each release of the same window). The loan has no carrier: it is used at
    // its releases and ends on every edge that leaves the window, so a later argument may
    // read the place, while a write, a move or a live exclusive loan of it inside the
    // window conflicts. A failing later argument leaves the window; a window whose later
    // arguments all diverge has no release and holds nothing. Returns the loan uses.
    let private addArgumentWindows (accessPass: AccessPass) =
        let origins = accessPass.Origins
        let state = accessPass.State
        let recoveryProblem = accessPass.Recovery.Problem

        let argumentPlace =
            argumentPlace origins.Boundary.Calls.Definitions origins.Blocks origins.Affine

        let reachable = reachableIn accessPass "argument window recovery"
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let stableOwnerPaths =
            stableOwnerPaths
                typeDefinitions
                accessPass.AccessFacts.StableOwners
                recoveryProblem
                accessPass.AccessFacts.OwnerPaths

        let stableOwnerSources =
            stableOwnerSources accessPass.Recovery accessPass.AccessFacts.RepeatedAllocations

        let movedBackings = lazy (movedStableBackings accessPass)

        // The callee may read through a held owner, so the window also holds the stable
        // sources it owns (an owned array's elements), as an access of it reaches them. A
        // path that does not resolve to its sources (a holder changed by a call, an inexact
        // store, a definition cycle) holds every array a stable backing move put into an
        // owner, as an unresolved owner access does (fail-closed).
        let ownedSources at (place: Place) =
            match Map.tryFind place.Root state.LocalTypes with
            | Some typeId ->
                typeAtPlace typeId place.Projections
                |> Option.map stableOwnerPaths
                |> Option.defaultValue []
                |> List.collect (fun path ->
                    stableOwnerSources
                        at
                        { Kind = MirLoadLocal place.Root
                          Type = typeId }
                        (place.Projections @ path)
                    |> Option.defaultWith (fun () -> movedBackings.Value))
            | None -> []

        let events =
            accessPass.Entries
            |> List.choose (fun (at, _, instruction, _) ->
                instruction
                |> Option.bind MirInstruction.argumentWindow
                |> Option.map (fun (window, reserved) -> at, window, reserved))

        let releases =
            events
            |> List.choose (fun (at, window, reserved) ->
                match reserved with
                | None -> Some(window, at)
                | Some _ -> None)
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        [ for at, window, reserved in events do
              match reserved, Map.tryFind window releases with
              | Some value, ends when recoveryProblem.Problem.IsNone ->
                  match argumentPlace [] value, ends with
                  | None, _ ->
                      RecoveryProblem.set recoveryProblem
                      <| Some "MIR061 an argument window reserves a value that names no place"
                  | Some place, Some ends ->
                      let backwards =
                          ends
                          |> Set.toList
                          |> List.map (reachable accessPass.PredecessorsByPoint ((=) at))
                          |> Set.unionMany

                      let forwards = reachable accessPass.SuccessorsByPoint ends.Contains at
                      let region = Set.intersect backwards forwards

                      for held in place :: ownedSources at place |> List.distinct do
                          let loan = LoanId.create state.NextLoan
                          state.NextLoan <- state.NextLoan + 1

                          state.Issues.Add(
                              { Loan = loan
                                Place = held
                                Kind = SharedLoan
                                Point = at },
                              ResizeArray()
                          )

                          for source, target in accessPass.AccessFacts.Edges do
                              if region.Contains source && (ends.Contains source || not (region.Contains target)) then
                                  state.LoanKills.Add(loan, target)

                          for release in ends do
                              if region.Contains release then
                                  yield loan, release
                  | Some _, None -> ()
              // A release, or any window once recovery has failed closed.
              | Some _, _
              | None, _ -> () ]

    // Every entry's suspension demands, reads, value, terminator and instruction
    // accesses, in entry order.
    let private addEntryAccesses (rules: CallAccessRules) (loanUses: (LoanId * PointId) list) =
        let accessPass = rules.Pass
        let terminatorCall = terminatorCall accessPass.Origins.Boundary
        let plannedSuspensions = plannedSuspensions accessPass

        let stableBackingMoves = bodyStableBackingMoves accessPass

        for pointId, _, instruction, roots in accessPass.Entries do
            addSuspensionDemands accessPass plannedSuspensions pointId instruction

            let terminator = entryTerminator accessPass pointId instruction
            let terminatorCall = terminatorCall terminator

            let stableMoves =
                stableBackingMoves instruction
                |> List.map (fun (transfer, array, _) -> transfer, array)

            addReadAccesses accessPass stableMoves pointId terminatorCall roots

            let evaluated = roots |> List.collect values

            // An exclusive view formed inline only to be read (`a[0]` on the right of
            // `a[0] += 4`, a constant index BA13 keeps inline; a span formed only for its
            // Count) reads its source: it forms no exclusive view that outlives the read.
            let readAddresses =
                let exclusiveView (value: MirValue) =
                    match MirOperation.valueClassification accessPass.Origins.Boundary.Calls.Definitions value with
                    | Some use' -> use'.Classification.ExclusiveUse = ExclusiveLoanUse
                    | None -> false

                HashSet<MirValue>(
                    evaluated
                    |> List.choose (fun value ->
                        match value.Kind with
                        | MirUnary(MirViewRead, ({ Kind = MirBinary(_, MirFixedArrayIndex, _) } as address))
                        | MirUnary((MirMutableSpanCount | MirSpanCount), address) when exclusiveView address ->
                            Some address
                        | _ -> None),
                    HashIdentity.Reference
                )

            for value in evaluated do
                if readAddresses.Contains value then
                    addTransferAccess rules stableMoves pointId value
                    addCallAndCaptureAccesses rules pointId value
                else
                    addValueAccesses rules stableMoves pointId value

            addTerminatorAccesses rules pointId terminator terminatorCall
            addInstructionAccesses accessPass loanUses pointId instruction

    // The arrays each iterator root owns (WC-13): the arrays the stores of the root
    // moved through a consuming iterator (stableBackingMoves), with their points, closed
    // over the roots they name. The array an iterator was made from may be an iterator
    // local itself (`it.IntoIter()`, `for x in take it`) or an owner a stable move
    // filled (a temporary the array was moved into); it owns what that root's stores
    // moved in (every store counts, fail-closed). A backing reached through a hop keeps
    // the point of the iterator root's own store, where moving the inner owner is no
    // release.
    let private iteratorBackings (accessPass: AccessPass) stableBackingMoves =
        let place = place accessPass.Origins.Boundary.Calls.Definitions

        let stores =
            accessPass.Entries
            |> List.collect (fun (pointId, _, instruction, _) ->
                stableBackingMoves instruction
                |> List.choose (fun (_, array, (root, throughIterator)) ->
                    place [] array
                    |> Option.map (fun array -> root, (pointId, array, throughIterator))))
            |> List.groupBy fst
            |> List.map (fun (root, moves) -> root, List.map snd moves)
            |> Map.ofList

        let rec close (seen: (PointId * Place) list) pending =
            match pending with
            | [] -> List.rev seen
            | backing :: rest when List.contains backing seen -> close seen rest
            | (storedAt, array: Place) :: rest ->
                let further =
                    Map.tryFind array.Root stores
                    |> Option.defaultValue []
                    |> List.map (fun (_, inner, _) -> storedAt, inner)

                close ((storedAt, array) :: seen) (rest @ further)

        stores
        |> Map.toList
        |> List.choose (fun (root, moves) ->
            match moves |> List.filter (fun (_, _, throughIterator) -> throughIterator) with
            | [] -> None
            | iterated -> Some(root, close [] (iterated |> List.map (fun (pointId, array, _) -> pointId, array))))
        |> Map.ofList

    // The compiler-known steps (Next) of the body: the point and stepped root, and
    // whether the step copies its element out.
    let private iteratorSteps (accessPass: AccessPass) =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        let place = place typeDefinitions

        let elementCopy = accessPass.Recovery.Copy.Bound

        // A step that copies its element out leaves the backing as it was; a step that
        // moves a non-Copy element out (a MustDrop element, an owner) changes it, so
        // a view of the array must not be read after it (WC-13).
        let copyingStep (operand: MirValue) =
            Map.tryFind operand.Type typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray element
                | MirList element -> elementCopy element
                | _ -> false)

        let rec steppedLocals (value: MirValue) =
            let nested = MirValue.children value |> List.collect steppedLocals

            match value.Kind with
            | MirUnary(MirListNext, operand) ->
                (place [] operand
                 |> Option.map (fun stepped -> stepped.Root, copyingStep operand)
                 |> Option.toList)
                @ nested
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
            | MirInvokeSuccess _
            | MirInvokeFailure _
            | MirScratchAllocator _ -> nested
            | MirAwait _ -> MirAsync.unstrippedAwait value

        accessPass.Entries
        |> List.collect (fun (pointId, _, _, roots) ->
            roots
            |> List.collect values
            |> List.collect steppedLocals
            |> List.map (fun (local, copying) -> (pointId, local), copying))

    // A consuming iterator owns the backing of the array a store moved into it
    // (stableBackingMoves), but its stored value is opaque, so no owner resolution
    // reaches the array (WC-13). Every access of the batch other than a read of an
    // iterator root (a move, an overwrite, a Change pass to a callee, a write, the
    // storage reclaim of a `for` loop's hidden iterator at the loop exit, its scope
    // end) is also that access of each array the root owns (every store counts,
    // fail-closed), except at the store that moved that array and at a copying step.
    let private iteratorBackingAccesses
        (backings: Map<LocalId, (PointId * Place) list>)
        (steps: ((PointId * LocalId) * bool) list)
        (batch: Access list)
        =
        let copyingSteps = steps |> List.filter snd |> List.map fst |> Set.ofList

        // A compiler-known step of the iterator (Next) that copies its element advances
        // it without releasing the backing: its write of the root reaches no array.
        let releasesBacking (access: Access) =
            match access.Kind with
            | ReadAccess -> false
            | WriteAccess
            | WriteThroughAccess _ -> not (copyingSteps.Contains((access.Point, access.Place.Root)))
            | MoveAccess
            | InvalidateAccess
            | ScopeEndAccess
            | ResetAccess
            | RewindAccess
            | ReleaseAccess -> true

        batch
        |> List.collect (fun access ->
            match Map.tryFind access.Place.Root backings with
            | Some owned when releasesBacking access ->
                owned
                |> List.filter (fun (storedAt, _) -> storedAt <> access.Point)
                |> List.map (fun (_, array) -> { access with Place = array })
            | Some _
            | None -> [])

    // A step that moves its element out (a MustDrop element, an owner) moves out of
    // the backing: no loan of the array's elements may be live across it (WC-13).
    let private movingStepAccesses
        (backings: Map<LocalId, (PointId * Place) list>)
        (steps: ((PointId * LocalId) * bool) list)
        =
        steps
        |> List.filter (snd >> not)
        |> List.collect (fun ((pointId, local), _) ->
            Map.tryFind local backings
            |> Option.defaultValue []
            |> List.filter (fun (storedAt, _) -> storedAt <> pointId)
            |> List.map (fun (_, array) ->
                { Point = pointId
                  Place = array
                  Kind = MoveAccess }))

    // An access of a stable owner also accesses the owned sources it reaches; a move
    // of a claim's only source releases that claim's shared backing. The payload an
    // owner creation takes (Box.Create, Shared.Create) reaches none: a later release,
    // replacement or write through the new owner resolves to the same source
    // (stableOwnerSources) and meets the loan there. Every other move (a binding, an
    // aggregate or case field, a collection element, a call) still reaches the sources:
    // their owners are not all resolved. An owned array moved as a call argument, an
    // owner creation's included, moves its backing there (stableBackingMoves).
    let private addStableOwnerAccesses (accessPass: AccessPass) =
        let origins = accessPass.Origins
        let recovery = accessPass.Recovery
        let accessFacts = accessPass.AccessFacts
        let state = accessPass.State
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let localTypes = state.LocalTypes
        let sharedStrongClaims = state.SharedStrongClaims
        let accesses = accessPass.Accesses
        let typeAtPlace = typeAtPlace typeDefinitions origins.Boundary.FixedArrays

        let isArrayPlace (source: Place) =
            Map.tryFind source.Root state.LocalTypes
            |> Option.bind (fun typeId -> typeAtPlace typeId source.Projections)
            |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirOwnedArray _ -> true
                | _ -> false)

        let stableOwnerPaths =
            stableOwnerPaths typeDefinitions accessFacts.StableOwners recovery.Problem accessFacts.OwnerPaths

        let stableOwnerSources = stableOwnerSources recovery accessFacts.RepeatedAllocations
        let stableBackingMoves = bodyStableBackingMoves accessPass

        // An owner access that does not resolve to its sources (the holder was changed
        // by a call or a callback, or reached from an unresolved store) may reach any
        // array a stable backing move put into an owner: it accesses them all (fail-closed).
        let movedBackings = movedStableBackings accessPass

        let originalAccesses = accesses |> Seq.toList
        let ownerCreationPayloads = accessPass.OwnerCreationPayloads

        let retiredShells =
            accessPass.Entries
            |> List.choose (fun (point, _, instruction, _) ->
                instruction
                |> Option.bind MirInstruction.retiredLocal
                |> Option.map (fun local -> point, { Root = local; Projections = [] }))
            |> Set.ofList

        let isRetiredShellAccess (access: Access) =
            access.Kind = MoveAccess && retiredShells.Contains((access.Point, access.Place))

        let sharedBackingReleases = ResizeArray<PointId * Place * Place * BackingId>()

        for access in originalAccesses do
            match Map.tryFind access.Place.Root localTypes with
            | Some typeId ->
                let paths =
                    if access.Kind = ReadAccess then
                        if isArrayPlace access.Place then
                            [ access.Place.Projections ]
                        else
                            []
                    elif
                        access.Kind = MoveAccess
                        && (ownerCreationPayloads.Contains((access.Point, access.Place))
                            // Retirement removes only the decomposed shell. Its authenticated
                            // payload transfers already account for their backing accesses.
                            || isRetiredShellAccess access)
                    then
                        []
                    else
                        typeAtPlace typeId access.Place.Projections
                        |> Option.map stableOwnerPaths
                        |> Option.defaultValue []
                        |> List.map (fun path -> access.Place.Projections @ path)

                for path in paths do
                    match
                        stableOwnerSources
                            access.Point
                            { Kind = MirLoadLocal access.Place.Root
                              Type = typeId }
                            path
                    with
                    | Some sources ->
                        match sources with
                        | [ source ] when access.Kind = MoveAccess ->
                            sharedStrongClaims
                            |> Seq.filter (fun claim ->
                                claim.Place = access.Place && claim.DischargedAt = Some access.Point)
                            |> Seq.iter (fun claim ->
                                sharedBackingReleases.Add(access.Point, source, access.Place, claim.Backing))
                        | _ -> ()

                        for source in sources do
                            if source <> access.Place then
                                accesses.Add { access with Place = source }
                    | None ->
                        for source in movedBackings do
                            if source <> access.Place then
                                accesses.Add { access with Place = source }
            | None -> ()

        // An iterator root's accesses, those derived above included (a holder's release
        // resolved to the iterator local), reach the arrays it owns (WC-13).
        let backings = iteratorBackings accessPass stableBackingMoves

        if not backings.IsEmpty then
            let steps = iteratorSteps accessPass
            accesses.AddRange(movingStepAccesses backings steps)

            accesses.AddRange(
                iteratorBackingAccesses
                    backings
                    steps
                    (accesses |> Seq.filter (isRetiredShellAccess >> not) |> Seq.toList)
            )

        sharedBackingReleases

    let private crossingEvidence (accessPass: AccessPass) =
        let typeDefinitions = accessPass.Origins.Boundary.Calls.Definitions
        let localTypes = accessPass.State.LocalTypes

        let typeAtPlace =
            typeAtPlace typeDefinitions accessPass.Origins.Boundary.FixedArrays

        let crossingFacts = queryCrossingFacts accessPass.AccessFacts.Crossing

        accessPass.CrossingDemands
        |> Seq.choose (fun demand ->
            Map.tryFind demand.Place.Root localTypes
            |> Option.bind (fun root -> typeAtPlace root demand.Place.Projections)
            |> Option.map (fun typeId ->
                crossingFacts typeId
                |> Set.toList
                |> List.map (fun fact -> { Place = demand.Place; Fact = fact })))
        |> Seq.collect id
        |> Seq.distinct
        |> Seq.toList

    // A child holds its shared loan until Scope joins it, after the scope body returns,
    // as it holds an exclusive reservation that no completion ends. The loan is
    // therefore used by every later event of the body that could meet it, not only by
    // the later uses of the captured place: each later access of an overlapping place
    // and each later loan or reservation of one (a checked element write, a view,
    // another child's capture). Never by those before the child starts.
    let internal structuredSharedLoanUses (accessPass: AccessPass) =
        let state = accessPass.State
        let structuredSharedLoans = state.StructuredSharedLoans
        let successorsByPoint = accessPass.SuccessorsByPoint
        let reachableIn = reachableIn accessPass

        [ for issue, _ in state.Issues do
              if structuredSharedLoans.Contains issue.Loan then
                  let after =
                      reachableIn "structured shared loan uses" successorsByPoint (fun _ -> false) issue.Point

                  let meets (place: Place) at =
                      Relations.placeOverlaps issue.Place place && after.Contains at

                  for access in accessPass.Accesses do
                      if meets access.Place access.Point then
                          yield issue.Loan, access.Point

                  for other, _ in state.Issues do
                      if other.Loan <> issue.Loan && meets other.Place other.Point then
                          yield issue.Loan, other.Point

                  for reservation in state.StructuredReservations do
                      for at in reservation.ReservedAt :: Option.toList reservation.ActivatedAt do
                          if meets reservation.Place at then
                              yield issue.Loan, at ]
        |> List.distinct

    // Access construction consumes completed loan/export facts once, in the original
    // pass order: reservations and kills, loan uses, structured children, then the
    // accesses and demands of every entry and their stable owners.
    // PERF-VERIFY-001 T3.2, T3.3 (rulings R29, R31, R32, R39): a body before Primitive still
    // registers its cleanups and has no storage reclaims, so every borrow stage sees each
    // execution MirDeferPlan plans, in the form Primitive MIR evaluates it (MirDeferPlan.callForm,
    // with the action's contract), and each reclaim MirReclaimPlan plans, at its own point
    // (MirFacts.withPlannedPoints), in Primitive's order: executions in plan order before the
    // `MirRunCleanups` instruction they replace or before the fail or panic terminator that
    // unwinds (Primitive evaluates them before the terminator's own values); reclaims before
    // their instruction, after the unwinding at a block's end, or on their branch edge. The
    // boundary facts returned give this body that graph; the map locates each planned point at
    // its site. A body whose defer plan has a problem gets no executions: defer expansion
    // rejects it in every mode.
    let internal withPlannedPoints
        (program: BoundaryLoanProgram)
        (boundary: BorrowBoundaryFacts)
        (function': MirFunction)
        =
        match program.PlannedEvents with
        | Some facts ->
            let executions, reclaims = MirReclaimPlan.plannedEvents facts function'

            if executions.IsEmpty && reclaims.IsEmpty then
                boundary, Map.empty
            else
                let structure = boundary.StructureFor function'

                let planned, edges =
                    MirReclaimPlan.plannedInstructions executions reclaims function'

                let graph, locations =
                    MirFacts.withPlannedPoints structure.Cfg.Graph.Value planned edges

                let plannedStructure =
                    { structure with
                        Cfg =
                            { structure.Cfg with
                                Graph = Lazy<MirFunctionGraph>.CreateFromValue graph } }

                { boundary with
                    StructureFor =
                        fun body ->
                            if body.FunctionId = function'.FunctionId then
                                plannedStructure
                            else
                                boundary.StructureFor body },
                locations
        | None -> boundary, Map.empty

    /// Witnesses located at a planned point are reported at its site (withPlannedPoints).
    /// A planned execution never replaces the user statement's access (ruling R59): a
    /// conflict at a planned point is dropped when the statement at its site conflicts on the
    /// same borrowed place, so the user's access is the one reported there. A scope's end is
    /// no statement access: a planned reclaim before it stays its own witness (R51).
    let internal relocatePlanned
        (locations: Map<BlockId * int, BlockId * int>)
        (problem: string option, witnesses: BoundaryWitnesses)
        =
        if locations.IsEmpty then
            problem, witnesses
        else
            let at location =
                Map.tryFind location locations |> Option.defaultValue location

            let userConflicts =
                witnesses.Borrows
                |> List.filter (fun conflict ->
                    not (locations.ContainsKey conflict.ConflictLocation)
                    && (match conflict.Error with
                        | ConflictingAccess(_, _, ScopeEndAccess) -> false
                        | _ -> true))
                |> List.map (fun conflict -> conflict.ConflictLocation, conflict.Source.Root)
                |> Set.ofList

            let sharesUserConflict (conflict: BorrowConflict) =
                Map.tryFind conflict.ConflictLocation locations
                |> Option.exists (fun site -> userConflicts.Contains(site, conflict.Source.Root))

            problem,
            { witnesses with
                Borrows =
                    witnesses.Borrows
                    |> List.filter (sharesUserConflict >> not)
                    |> List.map (fun conflict ->
                        { conflict with
                            IssuedLocation = at conflict.IssuedLocation
                            ActivatedLocation = Option.map at conflict.ActivatedLocation
                            WitnessUseLocation = Option.map at conflict.WitnessUseLocation
                            ConflictLocation = at conflict.ConflictLocation })
                Suspensions =
                    witnesses.Suspensions
                    |> List.map (fun conflict ->
                        { conflict with
                            Location = at conflict.Location })
                Rules =
                    witnesses.Rules
                    |> List.map (fun rule ->
                        { rule with
                            Location = Option.map at rule.Location }) }

    let internal generateAccesses
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        entries
        : GeneratedAccesses =
        let accessPass = accessPass origins recovery state accessFacts entries
        addIndexedReservations accessPass (indexedConsumers accessPass)
        addStoreKills accessPass |> ignore
        addScopeKills accessPass
        let tokenKills = tokenOverwriteKills accessPass

        let killsBy (kills: (LoanId * PointId) seq) =
            kills
            |> Seq.groupBy fst
            |> Seq.map (fun (loan, kills) -> loan, kills |> Seq.map snd |> Set.ofSeq)
            |> Map.ofSeq

        // The kills without the token overwrites': the uses a retired loan would have past
        // its overwrite (overwrittenTokenUses).
        let otherKills = killsBy state.LoanKills
        state.LoanKills.AddRange tokenKills
        let lifetimeKills = killsBy state.LoanKills

        let pointLoanUses =
            loanUses accessPass (fun _ -> true) lifetimeKills
            @ overwrittenTokenUses accessPass otherKills lifetimeKills tokenKills

        let structuredWork = addStructuredChildReservations accessPass
        let argumentWindows = addArgumentWindows accessPass

        let loanUses =
            (pointLoanUses |> List.map (fun (loan, point, _, _) -> loan, point))
            @ argumentWindows

        // The solver reads a use at the loan's own kill point as one before the kill, so it
        // receives only those uses there (usesBeforeKill); the others stay the accesses' own.
        let liveUses =
            (pointLoanUses
             |> List.choose (fun (loan, point, beforeKill, _) -> if beforeKill then Some(loan, point) else None))
            @ argumentWindows

        // Forced only when a conflict is reported.
        let witnessCarriers =
            lazy
                (let carriers = Dictionary<LoanId * PointId, Place>()

                 for loan, point, _, carrier in pointLoanUses do
                     carriers.TryAdd((loan, point), carrier) |> ignore

                 carriers :> IReadOnlyDictionary<_, _>)

        addEntryAccesses (callAccessRules accessPass structuredWork) loanUses
        let sharedBackingReleases = addStableOwnerAccesses accessPass

        freshenAffineIndices
            (reachableIn accessPass "affine index staleness")
            accessPass.SuccessorsByPoint
            origins.Affine
            state
            loanUses

        { Pass = accessPass
          LoanUses = liveUses
          UseCarriers = witnessCarriers
          SharedBackingReleases = sharedBackingReleases
          CrossingEvidence = crossingEvidence accessPass }
