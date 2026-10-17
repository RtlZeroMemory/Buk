// What this file is:
// BorrowSolve owns the relation solve of the boundary loans and the shared-claim facts it consumes, the mapping of a solve's capacity refusal to the request's located capacity outcome, and the solve's mir-work metering.
// What it does:
// Builds one RelationInput from the collected loans and the generated accesses and demands, runs the Relations solver on it through solveMetered (a RelationCapacity refusal becomes QueryWork.raiseCapacity with the function's stable key and source offset, BORROW-CORE-001 T2.6; the solve's Work, divided by RelationWorkUnit, is charged on the function's checkWork, T2.7), maps its failures to rule violations, and collects the Shared claims of a function.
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
            | ConflictingAccess(point, loan, _) -> Some(point, [ loan ])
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
            | ConflictingAccess(point, _, _) when not (accounted error) -> Some point
            | _ -> None)
        |> List.distinct

    // The solver's errors and witnesses in the function's point order (decision DS1), the
    // reverse point map and the point key that orders them. The map is built once, on the
    // first error, and answers an absent point with None, never an exception (BORROW-CORE-001
    // T2.4). The order is total: equal point keys fall back to the solver's error order
    // (RelationError.compare), and a witness then to its loan and its use, so no upstream
    // order reaches a diagnostic.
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

        let location point =
            match locations.Value.TryGetValue point with
            | true, location -> Some location
            | _ -> None

        let pointKey point =
            match location point with
            | Some location -> MirDiagnosticOrder.pointKey order location
            | None -> MirDiagnosticOrder.unlocated

        let errorKey error =
            RelationError.point error
            |> Option.map pointKey
            |> Option.defaultWith (fun () -> MirDiagnosticOrder.unlocated)

        let compareErrors left right =
            match compare (errorKey left) (errorKey right) with
            | 0 -> RelationError.compare left right
            | ordered -> ordered

        let witnessKey (loan: LoanId) (witness: PointId option) =
            LoanId.value loan, witness |> Option.map PointId.value |> Option.defaultValue -1

        let solution =
            if solved.Errors.IsEmpty then
                solved
            else
                { solved with
                    Errors = solved.Errors |> List.sortWith compareErrors
                    ConflictWitnesses =
                        solved.ConflictWitnesses
                        |> List.sortWith (fun (left, leftLoan, leftUse) (right, rightLoan, rightUse) ->
                            match compareErrors left right with
                            | 0 -> compare (witnessKey leftLoan leftUse) (witnessKey rightLoan rightUse)
                            | ordered -> ordered) }

        location, pointKey, solution

    /// Relation-solve work (RelationSolution.Work: worklist operations plus dense point-set
    /// words) per unit of mir-work (T2.7, ruling BP-R109). Sixteen words, two cache lines, are
    /// about the cost of one ordinary MIR work check, so the solve's charge stays proportional to
    /// its pair-loop traffic (C09) while the solver stays a small share of a request's mir-work
    /// (numeric policy: +1,964,082 at one unit per word, about a sixteenth of that at 16) and
    /// leaves MaxMirWork headroom; no budget is raised.
    [<Literal>]
    let private RelationWorkUnit = 16L

    // The one relation solve of a function, metered and bounded: a budget refusal is the
    // request's capacity outcome located at this function, on every route that runs the solve
    // (T2.6), and the solve's work enters the function's mir-work (T2.7), one unit per
    // RelationWorkUnit of its worklist and dense-set traffic, charged on the caller's check, so
    // a worker records it in canonical order (MirWork.mapCanonical).
    let private solveMetered (checkWork: unit -> unit) (order: MirPointOrder) (function': MirFunction) input =
        let solved =
            match Relations.solve input with
            | Ok solved -> solved
            | Error refusal ->
                QueryWork.raiseCapacity
                    { Key = "borrow-relations"
                      Limit = refusal.Limit
                      Maximum = int (min refusal.Maximum (int64 System.Int32.MaxValue))
                      Observed = refusal.Observed
                      Location =
                        Some
                            { Function = FunctionKeys.text function'.StableKey
                              SourceOffset = MirDiagnosticOrder.functionStart order } }

        for _ in 1L .. solved.Work / RelationWorkUnit do
            checkWork ()

        solved

    // The function's boundary problem text for a solve with errors: a suspension crossing
    // first, then an unproven crossing, then a missing index proof, else a conflict.
    let private boundaryProblem (unprovenIndexSources: ResizeArray<Place>) (errors: RelationError list) =
        let missingIndexProof =
            unprovenIndexSources |> Seq.countBy id |> Seq.exists (snd >> (<) 1)

        if
            errors
            |> List.exists (function
                | NoSuspendAcrossSuspension _
                | MissingRetainedSuspensionBacking _ -> true
                | _ -> false)
        then
            let demand =
                errors
                |> List.pick (function
                    | NoSuspendAcrossSuspension(_, place)
                    | MissingRetainedSuspensionBacking(_, place) -> Some place
                    | _ -> None)

            $"MIR052 local #{LocalId.value demand.Root} cannot cross suspension without an await-valid backing"
        elif
            errors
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

    // The structured conflict of one witnessed loan: Some when its issue and its conflict point
    // have locations, None otherwise (the caller reports a rule without a point instead,
    // BP-R17.5). The witness is the loan's issue with its carriers and, for a structured
    // child's reservation, its activation (BP-R98); it names the carrier that holds the loan at
    // its use, not the first carrier collected (census diagnostic/scope-end-first-carrier-name).
    let private boundaryConflict
        (function': MirFunction)
        (location: PointId -> (BlockId * int) option)
        (issues: ResizeArray<LoanIssue * ResizeArray<Place>>)
        (useCarriers: Lazy<IReadOnlyDictionary<LoanId * PointId, Place>>)
        ((issue: LoanIssue), (carriers: ResizeArray<Place>), (activatedAt: PointId option))
        error
        point
        loan
        lastUse
        =
        let item =
            lastUse
            |> Option.bind (fun used ->
                match useCarriers.Value.TryGetValue((loan, used)) with
                | true, carrier -> Some carrier
                | _ -> None)
            |> Option.orElseWith (fun () -> Seq.tryHead carriers)
            |> Option.defaultValue issue.Place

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

        match location issue.Point, location point with
        | Some issuedAt, Some conflictAt ->
            Some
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
                  IssuedLocation = issuedAt
                  ActivatedLocation = activatedAt |> Option.bind location
                  WitnessUse = lastUse
                  WitnessUseLocation = lastUse |> Option.bind location
                  ConflictAt = point
                  ConflictLocation = conflictAt }
        | _ -> None

    // A conflicting loan or access and an unproven crossing are the
    // program's errors even when the solver pairs no witness with them: every conflict error no
    // witness accounts for is reported at its point (BORROW-WITNESS-001 T3.1), then the rules
    // without a point. Structural relation errors remain invariants.
    let private boundaryRules
        (function': MirFunction)
        (location: PointId -> (BlockId * int) option)
        (accounted: RelationError -> bool)
        (unlocated: ResizeArray<MirSourceRule * LocalId option>)
        (errors: RelationError list)
        =
        (errors
         |> List.choose (function
             // The crossing names the value whose type lacks the fact (DIAG-003 item 9).
             | UnsatisfiedCrossingDemand(point, place, fact) ->
                 Some(UnprovenCrossingRequirement fact, point, Some place.Root)
             | _ -> None))
        @ (unwitnessedConflictPoints errors accounted
           |> List.map (fun point -> UnwitnessedBorrowConflict, point, None))
        |> List.map (fun (rule, point, sourceLocal) -> rule, location point, sourceLocal)
        |> fun located ->
            located
            @ (unlocated
               |> Seq.map (fun (rule, sourceLocal) -> rule, None, sourceLocal)
               |> Seq.toList)
        |> List.distinct
        |> List.map (fun (rule, at, sourceLocal) ->
            { Rule = rule
              FunctionId = function'.FunctionId
              Location = at
              SourceLocal = sourceLocal })

    // The structured-child reservations of a solve input, by loan.
    let private reservationsOf (input: RelationInput) =
        input.ChangeReservations
        |> List.map (fun reservation -> reservation.Loan, reservation)
        |> Map.ofList

    // The witness of a conflicting loan: its issue, its carriers and its activation. A
    // reservation of a structured child (BorrowAccesses.reserveStructuredChild) is no collected
    // issue: its witness is the reserved place, its reservation and its activation (BP-R98).
    // Every other loan is its issue with its carriers.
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
                // A reservation is no collected issue: its issue is synthesized from the reserved
                // place and its reservation point (FN4 removed LoanIssue.Origin; the witness names
                // the conflict by its place).
                ({ Loan = loan
                   Place = reservation.Place
                   Kind = ExclusiveLoan
                   Point = reservation.ReservedAt }
                : LoanIssue),
                ResizeArray(),
                reservation.ActivatedAt))

    // Run the one relation solver and translate its ordered errors/witnesses into MIR
    // diagnostics. Errors and witnesses are taken in the function's point order (decision
    // DS1; the solver's own order breaks ties); loan/carrier order remains the collection
    // order; no second solve or witness search is introduced by this boundary.
    let internal solveBoundaryLoans
        (checkWork: unit -> unit)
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

        let location, pointKey, solution =
            solveMetered checkWork order function' input |> inPointOrder order pointIds
        // An error at a point outside the function's point map (only a forged raw input has
        // one) is no structured conflict: it is reported as a rule without a point, located at
        // the enclosing function (BP-R17.5).
        let unlocated = ResizeArray<MirSourceRule * LocalId option>()

        if not solution.Errors.IsEmpty then
            problem <- Some(boundaryProblem unprovenIndexSources solution.Errors)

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
                    match location point with
                    | Some at ->
                        suspensionConflicts.Add
                            { FunctionId = function'.FunctionId
                              Place = place
                              Location = at
                              Requirement = requirement }
                    // BP-R144: an unlocated context demand is the unproven crossing of its
                    // fact, naming the place's root; the other requirements are an unwitnessed
                    // conflict located at the function.
                    | None ->
                        match requirement with
                        | ContextRequirement fact -> unlocated.Add(UnprovenCrossingRequirement fact, Some place.Root)
                        | NoSuspendRequirement
                        | RetainedSharedBackingRequirement
                        | ClosureEnvironmentRequirement
                        | ErasedSelectableDispatchRequirement -> unlocated.Add(UnwitnessedBorrowConflict, None))

            let witnessOf = conflictWitness issues (reservationsOf input)

            let addConflict error point loan lastUse =
                witnessOf loan
                |> Option.iter (fun witness ->
                    match boundaryConflict function' location issues useCarriers witness error point loan lastUse with
                    | Some conflict -> conflicts.Add conflict
                    | None -> unlocated.Add(UnwitnessedBorrowConflict, None)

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
                | ConflictingAccess(point, candidate, _) when candidate = loan && reported error ->
                    addConflict error point loan lastUse
                | _ -> ()

        problem,
        { Borrows = conflicts |> Seq.toList
          Suspensions = suspensionConflicts |> Seq.toList
          Rules = boundaryRules function' location accounted.Contains unlocated solution.Errors }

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

    /// The one production suspension-resume policy (C21). It is sound only while the runtime
    /// runs one worker (`Std.Runtime` `MaximumSupportedWorkers` is 1): every resume then stays on
    /// the suspending native thread, so NoSend and ThreadLocal demands hold. A tripwire test reads
    /// this binding and the runtime bound together; deriving it from runtime facts belongs to the
    /// sprint that introduces multi-worker execution.
    let internal productionResumePolicy = SameExecutionContextSameNativeThread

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
          SuspensionResumePolicy = productionResumePolicy
          SuspensionDemands = generated.Pass.SuspensionDemands |> Seq.toList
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
        (checkWork: unit -> unit)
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
                    checkWork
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
