// What this file is:
// BorrowSolve owns the relation solve of the boundary loans and the shared-claim facts it consumes.
// What it does:
// Builds one RelationInput from the collected loans and the generated accesses and demands, runs the Relations solver on it, maps its failures to rule violations, and collects the Shared claims of a function.
// Why and how:
// The solver engine lives in Relations; this module adapts the borrow facts to it (D3 module 11). It compiles after BorrowAccesses, whose generated accesses solveAccesses solves.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

module internal BorrowSolve =
    open MirFacts
    open BorrowModel
    open BorrowPlaces
    open BorrowAccesses

    // A structured child's loan or reservation lasts until the join, so it meets every
    // later conflicting event of the body: it is reported once, at its first witnessed
    // conflict (the least point in the function's point order, decision DS1), as one
    // conflict of the program. Only an error with a
    // witness that becomes a conflict counts (`witnessed`: a collected issue or a child's
    // reservation). Errors without a structured loan are always reported. Returns the report
    // filter.
    let private structuredReports
        (pointKey: PointId -> MirPointKey)
        (witnessed: LoanId -> bool)
        (structuredLoans: Set<LoanId>)
        (solution: RelationSolution)
        =
        let errorLoans error =
            match error with
            | ConflictingLoans(point, left, right) -> Some(point, [ left; right ])
            | ConflictingAccess(point, loan, _)
            | InvalidatedLiveBacking(point, loan, _) -> Some(point, [ loan ])
            | _ -> None

        let firstStructuredConflict =
            solution.ConflictWitnesses
            |> List.filter (fun (_, loan, _) -> witnessed loan)
            |> List.map (fun (error, _, _) -> error)
            |> List.distinct
            |> List.choose errorLoans
            |> List.collect (fun (point, loans) ->
                loans
                |> List.filter structuredLoans.Contains
                |> List.map (fun loan -> loan, point))
            |> List.groupBy fst
            |> List.map (fun (loan, points) -> loan, points |> List.map snd |> List.minBy pointKey)
            |> Map.ofList

        fun error ->
            errorLoans error
            |> Option.forall (fun (point, loans) ->
                loans
                |> List.forall (fun loan -> Map.tryFind loan firstStructuredConflict |> Option.forall ((=) point)))

    // The points of the conflict errors no witness accounts for (BORROW-WITNESS-001 T3.1,
    // DIAG-003 item 8): each such error is the program's own conflict, reported at its point
    // beside every witnessed one. An error is accounted for when its witness became a conflict
    // or when the structured-child rule folded it into that child's first conflict.
    let internal unwitnessedConflictPoints (errors: RelationError list) (accounted: RelationError -> bool) =
        errors
        |> List.choose (fun error ->
            match error with
            | ConflictingLoans(point, _, _)
            | ConflictingAccess(point, _, _)
            | InvalidatedLiveBacking(point, _, _) when not (accounted error) -> Some point
            | _ -> None)
        |> List.distinct

    // The solver's errors and witnesses in the function's point order (decision DS1; the
    // solver's own order breaks ties), and the point key that orders them.
    let private inPointOrder
        (order: MirPointOrder)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (solved: RelationSolution)
        =
        let locations =
            lazy
                (let locations = Dictionary<PointId, BlockId * int>()

                 for KeyValue(location, point) in pointIds do
                     locations[point] <- location

                 locations)

        let pointKey point =
            match locations.Value.TryGetValue point with
            | true, location -> MirDiagnosticOrder.pointKey order location
            | _ -> MirDiagnosticOrder.unlocated

        let errorKey error =
            RelationError.point error
            |> Option.map pointKey
            |> Option.defaultWith (fun () -> MirDiagnosticOrder.unlocated)

        let solution =
            if solved.Errors.IsEmpty then
                solved
            else
                { solved with
                    Errors =
                        solved.Errors
                        |> List.sortWith (fun left right -> compare (errorKey left) (errorKey right))
                    ConflictWitnesses =
                        solved.ConflictWitnesses
                        |> List.sortWith (fun (left, _, _) (right, _, _) -> compare (errorKey left) (errorKey right)) }

        pointKey, solution

    // A conflict's witness: a collected issue with its carriers, or the reservation of a
    // structured child (BorrowAccesses.reserveStructuredChild), which is no collected issue:
    // its witness is the reserved place, its reservation and its activation (BP-R98).
    let private conflictWitness
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (reservations: Map<LoanId, ChangeReservation>)
        loan
        =
        issues
        |> Seq.tryFind (fun (issue, _) -> issue.Loan = loan)
        |> Option.map (fun (issue, carriers) ->
            issue, carriers, Map.tryFind loan reservations |> Option.bind _.ActivatedAt)
        |> Option.orElseWith (fun () ->
            Map.tryFind loan reservations
            |> Option.map (fun reservation ->
                // A reservation has no origin of its own; the loan id stands in for it. No
                // consumer of the witness reads Origin (it names the conflict by its place).
                ({ Loan = loan
                   Origin = OriginId.create (LoanId.value loan)
                   Place = reservation.Place
                   Kind = ExclusiveLoan
                   Point = reservation.ReservedAt }
                : LoanIssue),
                ResizeArray(),
                reservation.ActivatedAt))

    // The witness names the carrier that holds the loan at its use, not the first carrier
    // collected (census diagnostic/scope-end-first-carrier-name).
    let private witnessItem
        (useCarriers: Lazy<IReadOnlyDictionary<LoanId * PointId, Place>>)
        loan
        (lastUse: PointId option)
        (carriers: ResizeArray<Place>)
        (issue: LoanIssue)
        =
        lastUse
        |> Option.bind (fun used ->
            match useCarriers.Value.TryGetValue((loan, used)) with
            | true, carrier -> Some carrier
            | _ -> None)
        |> Option.orElseWith (fun () -> Seq.tryHead carriers)
        |> Option.defaultValue issue.Place

    // A conflicting loan, access or invalidated backing and an unproven crossing are the
    // program's errors even when the solver pairs no witness with them; they are reported at
    // their point. Structural relation errors remain invariants.
    let private ruleViolations
        (function': MirFunction)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (errors: RelationError list)
        (accounted: RelationError -> bool)
        =
        (errors
         |> List.choose (function
             | UnsatisfiedCrossingDemand(point, _, _) -> Some(UnprovenCrossingRequirement, point)
             | _ -> None))
        @ (unwitnessedConflictPoints errors accounted
           |> List.map (fun point -> UnwitnessedBorrowConflict, point))
        |> List.distinct
        |> List.map (fun (rule, point) ->
            { Rule = rule
              FunctionId = function'.FunctionId
              Location = pointIds |> Seq.tryFind (fun pair -> pair.Value = point) |> Option.map _.Key
              SourceLocal = None })

    // Run the one relation solver and translate its ordered errors/witnesses into MIR
    // diagnostics. Errors and witnesses are taken in the function's point order (decision
    // DS1; the solver's own order breaks ties); loan/carrier order remains the collection
    // order; no second solve or witness search is introduced by this boundary.
    let internal solveBoundaryLoans
        (order: MirPointOrder)
        (function': MirFunction)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (unprovenIndexSources: ResizeArray<Place>)
        (structuredLoans: Set<LoanId>)
        (useCarriers: Lazy<IReadOnlyDictionary<LoanId * PointId, Place>>)
        (input: RelationInput)
        =
        let mutable problem = None
        let conflicts = ResizeArray<BorrowConflict>()
        let accounted = HashSet<RelationError>()
        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let pointKey, solution = Relations.solve input |> inPointOrder order pointIds

        if not solution.Errors.IsEmpty then
            let missingIndexProof =
                unprovenIndexSources |> Seq.countBy id |> Seq.exists (snd >> (<) 1)

            problem <-
                Some(
                    if
                        solution.Errors
                        |> List.exists (function
                            | NoSuspendAcrossSuspension _
                            | MissingRetainedSuspensionBacking _ -> true
                            | _ -> false)
                    then
                        let demand =
                            solution.Errors
                            |> List.pick (function
                                | NoSuspendAcrossSuspension(_, place)
                                | MissingRetainedSuspensionBacking(_, place) -> Some place
                                | _ -> None)

                        $"MIR052 local #{LocalId.value demand.Root} cannot cross suspension without an await-valid backing"
                    elif
                        solution.Errors
                        |> List.exists (function
                            | UnsatisfiedCrossingDemand _
                            | ContradictoryCrossingEvidence _
                            | InvalidCrossingPoint _ -> true
                            | _ -> false)
                    then
                        "MIR080 crossing requirement is not proven"
                    elif missingIndexProof then
                        "MIR061 cannot prove dynamic fixed-array indices are disjoint; missing: distinct bounded indices"
                    else
                        "MIR061 conflicting imported boundary relation"
                )

            let location point =
                pointIds |> Seq.find (fun pair -> pair.Value = point) |> (fun pair -> pair.Key)

            for error in solution.Errors do
                let conflict =
                    match error with
                    | NoSuspendAcrossSuspension(point, place) -> Some(point, place, NoSuspendRequirement)
                    | MissingRetainedSuspensionBacking(point, place) ->
                        Some(point, place, RetainedSharedBackingRequirement)
                    | UnsatisfiedSuspensionContext(point, place, fact) -> Some(point, place, ContextRequirement fact)
                    | _ -> None

                conflict
                |> Option.iter (fun (point, place, requirement) ->
                    suspensionConflicts.Add
                        { FunctionId = function'.FunctionId
                          Place = place
                          Location = location point
                          Requirement = requirement })

            let reservations =
                input.ChangeReservations
                |> List.map (fun reservation -> reservation.Loan, reservation)
                |> Map.ofList

            let witnessOf = conflictWitness issues reservations

            let addConflict error point loan lastUse =
                witnessOf loan
                |> Option.iter (fun (issue, carriers, activatedAt) ->
                    let item = witnessItem useCarriers loan lastUse carriers issue

                    let backings =
                        issues
                        |> Seq.choose (fun (candidate, candidateCarriers) ->
                            if
                                candidate.Kind = BackingLoan
                                && candidate.Point = issue.Point
                                && candidateCarriers.Contains item
                            then
                                let place = candidate.Place

                                Some(
                                    place,
                                    (function'.Parameters
                                     |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root))
                                )
                            else
                                None)
                        |> Seq.distinct
                        |> Seq.toList

                    conflicts.Add
                        { FunctionId = function'.FunctionId
                          Error = error
                          ConflictLoan = loan
                          Source = issue.Place
                          SourceParameterIndex =
                            function'.Parameters
                            |> List.tryFindIndex (fun parameter -> parameter.LocalId = issue.Place.Root)
                          Backings = backings
                          Carriers = List.ofSeq carriers
                          Item = item
                          LoanKind = issue.Kind
                          IssuedAt = issue.Point
                          IssuedLocation = location issue.Point
                          ActivatedLocation = activatedAt |> Option.map location
                          WitnessUse = lastUse
                          WitnessUseLocation = lastUse |> Option.map location
                          ConflictAt = point
                          ConflictLocation = location point }

                    accounted.Add error |> ignore)

            let reported =
                structuredReports pointKey (fun loan -> (witnessOf loan).IsSome) structuredLoans solution

            for error, loan, lastUse in solution.ConflictWitnesses do
                if not (reported error) then
                    accounted.Add error |> ignore

                match error with
                | ConflictingLoans(point, left, right) ->
                    if (loan = left || loan = right) && reported error then
                        addConflict error point loan lastUse
                | ConflictingAccess(point, candidate, _)
                | InvalidatedLiveBacking(point, candidate, _) when candidate = loan && reported error ->
                    addConflict error point loan lastUse
                | _ -> ()

        problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = ruleViolations function' pointIds solution.Errors accounted.Contains }

    let internal collectSharedClaims
        (origins: BorrowOriginFacts)
        (function': MirFunction)
        (pointIds: IReadOnlyDictionary<BlockId * int, PointId>)
        (sharedStrongClaims: ResizeArray<SharedStrongClaim>)
        entries
        =
        let typeDefinitions = origins.Boundary.Calls.Definitions
        let blocks = origins.Blocks
        let point block index = pointIds[(block, index)]
        let place = place typeDefinitions
        let values = values
        let backingClaimByLocal = Dictionary<LocalId, SharedClaimId * BackingId * PointId>()
        let mutable nextSharedClaim = 0
        let mutable nextSharedBacking = 0

        let addSharedClaim local backing createdAt =
            let claim = SharedClaimId.create nextSharedClaim
            nextSharedClaim <- nextSharedClaim + 1
            backingClaimByLocal[local] <- claim, backing, createdAt

        let newSharedBacking () =
            let backing = BackingId.create nextSharedBacking
            nextSharedBacking <- nextSharedBacking + 1
            backing

        let isStableBackingType typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                match definition.Kind with
                | MirShared _
                | MirBox _
                | MirList _
                | MirOwnedArray _ -> true
                | _ -> false)

        let entryPoint = point function'.Blocks.Head.Id 0

        for parameter in function'.Parameters do
            if isStableBackingType parameter.Type then
                addSharedClaim parameter.LocalId (newSharedBacking ()) entryPoint

        let retainedSource (value: MirValue) =
            match value.Kind with
            | MirUnary(MirSharedRetain, operand) -> place [] operand
            | MirInvokeSuccess predecessor ->
                Map.tryFind predecessor blocks
                |> Option.bind (fun block ->
                    match block.Terminator with
                    | Some(MirCheckedRefCount(MirSharedRetain, operand, _, _, _)) -> place [] operand
                    | _ -> None)
            | _ -> None

        for _, afterPoint, instruction, _ in entries do
            match instruction, afterPoint with
            | Some(MirSnapshotLocal(local, value)), Some createdAt
            | Some((MirInitializeLocal(local, value) | MirStoreLocal(local, value))), Some createdAt when
                isStableBackingType value.Type
                ->
                match retainedSource value with
                | Some source when backingClaimByLocal.ContainsKey source.Root ->
                    let _, backing, _ = backingClaimByLocal[source.Root]
                    addSharedClaim local backing createdAt
                | _ -> addSharedClaim local (newSharedBacking ()) createdAt
            | _ -> ()

        let sharedReleasePoints = Dictionary<LocalId, PointId>()

        for pointId, _, _, roots in entries do
            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirSharedRelease, operand) ->
                    place [] operand
                    |> Option.iter (fun released -> sharedReleasePoints[released.Root] <- pointId)
                | _ -> ()

        for KeyValue(local, (claim, backing, createdAt)) in backingClaimByLocal do
            sharedStrongClaims.Add
                { Claim = claim
                  Backing = backing
                  Place = { Root = local; Projections = [] }
                  CreatedAt = createdAt
                  DischargedAt =
                    match sharedReleasePoints.TryGetValue local with
                    | true, point -> Some point
                    | _ -> None }

        backingClaimByLocal

    /// The sole production RelationInput construction, after forwarding, export checks
    /// and access generation. Raw evidence reads this owner without recreating its facts.
    let internal relationInput
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        (generated: GeneratedAccesses)
        : RelationInput =
        let reserved = state.StructuredReservations |> Seq.map _.Loan |> Set.ofSeq

        { Points = recovery.PointIds.Values |> Seq.toList
          Edges = accessFacts.Edges
          Loans =
            state.Issues
            |> Seq.map fst
            |> Seq.filter (fun issue -> not (reserved.Contains issue.Loan))
            |> Seq.toList
          LoanUses = generated.LoanUses @ structuredSharedLoanUses generated.Pass
          LoanKills = state.LoanKills |> Seq.toList
          ChangeReservations = state.StructuredReservations |> Seq.toList
          Accesses = generated.Pass.Accesses |> Seq.toList
          DisjointPlaces = []
          AffineFacts = accessFacts.AffineFacts
          DisjointLoans = state.DisjointLoans |> Seq.distinct |> Seq.toList
          SameAuthorityLoans = state.SameAuthorityLoans |> Seq.distinct |> Seq.toList
          SharedStrongClaims = state.SharedStrongClaims |> Seq.toList
          SharedLoanBackings = state.SharedLoanBackings |> Seq.distinct |> Seq.toList
          SharedBackingReleases = generated.SharedBackingReleases |> Seq.distinct |> Seq.toList
          LoanCarriers =
            state.Issues
            |> Seq.collect (fun (issue, carriers) -> carriers |> Seq.map (fun carrier -> issue.Loan, carrier))
            |> Seq.distinct
            |> Seq.toList
          CrossingEvidence = generated.CrossingEvidence
          CrossingDemands = generated.Pass.CrossingDemands |> Seq.toList
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = generated.Pass.SuspensionDemands |> Seq.toList
          Backings = []
          PlaceBackings = []
          Invalidations = []
          RegionChildren = []
          Marks = []
          BackingsAfterMarks = []
          Rewinds = []
          SyntheticPoints =
            recovery.PointIds
            |> Seq.choose (fun pair ->
                if MirFacts.isPlannedPoint pair.Key then
                    Some pair.Value
                else
                    None)
            |> Set.ofSeq }

    // Access construction consumes completed loan/export facts once, then freezes one
    // RelationInput. The original conditional solve and witness ordering are retained.
    // `observeSolve` sees the recovery problem, whether production schedules the solve and the
    // one input it would solve (lazy: production passes an observer that never forces it), so
    // evidence reads this owner instead of re-deriving its prefix.
    let internal solveAccesses
        (observeSolve: BorrowRecoveryProblem -> bool -> Lazy<RelationInput> -> unit)
        (origins: BorrowOriginFacts)
        (recovery: BorrowRecoveryFacts)
        (state: BorrowCollectedLoans)
        (accessFacts: BorrowAccessFacts)
        entries
        =
        let generated = generateAccesses origins recovery state accessFacts entries
        let accessPass = generated.Pass
        let function' = recovery.Function
        let pointIds = recovery.PointIds
        let recoveryProblem = recovery.Problem
        let issues = state.Issues
        let unprovenIndexSources = state.UnprovenIndexSources
        let structuredReservations = state.StructuredReservations
        let crossingDemands = accessPass.CrossingDemands
        let suspensionDemands = accessPass.SuspensionDemands
        let conflicts = ResizeArray<BorrowConflict>()
        let suspensionConflicts = ResizeArray<SuspensionConflict>()
        let solverRules = ResizeArray<MirRuleViolation>()

        let scheduled =
            recoveryProblem.Problem.IsNone
            && (issues.Count > 0
                || structuredReservations.Count > 0
                || crossingDemands.Count > 0
                || suspensionDemands.Count > 0)

        let input = lazy (relationInput recovery state accessFacts generated)
        observeSolve recoveryProblem scheduled input

        if scheduled then
            let solvedProblem, solved =
                solveBoundaryLoans
                    recoveryProblem.Order
                    function'
                    pointIds
                    issues
                    unprovenIndexSources
                    (structuredReservations
                     |> Seq.map _.Loan
                     |> Seq.append state.StructuredSharedLoans
                     |> Set.ofSeq)
                    generated.UseCarriers
                    input.Value

            RecoveryProblem.set recoveryProblem <| solvedProblem
            conflicts.AddRange solved.Borrows
            suspensionConflicts.AddRange solved.Suspensions
            solverRules.AddRange solved.Rules

        recoveryProblem.Problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = Seq.toList solverRules @ Option.toList recoveryProblem.Rule }
