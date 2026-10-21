// What this file is:
// Relations owns loan, shared-claim backing, reservation and crossing constraints over MIR points.
// What it does:
// Solves liveness and conflicts and returns ordered witnesses plus work telemetry.
// Why and how:
// One solve call owns graph indexes and mutable claim/work state. Forward/backward
// reachability and must-live shared claims keep access conflicts distinct from shared
// backing releases; typed point/loan/claim wrappers do not allocate semantic identities.
// Region, arena-mark, rewind and place-disjointness inputs had no production producer and
// were deleted (BORROW-CORE-001 T2.5, decision FN4).
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base

type PointId = private PointId of int
type LoanId = private LoanId of int
type BackingId = private BackingId of int
type SharedClaimId = private SharedClaimId of int

// PointId wraps the caller-supplied CFG point identity for this relation input.
// The distinct type prevents mixing identity domains; it owns no allocation counter.
[<RequireQualifiedAccess>]
module PointId =
    let create value = PointId value
    let value (PointId value) = value

// LoanId wraps the caller-supplied loan identity for this relation input.
// The distinct type prevents mixing identity domains; it owns no allocation counter.
[<RequireQualifiedAccess>]
module LoanId =
    let create value = LoanId value
    let value (LoanId value) = value

// BackingId wraps the caller-supplied backing identity for this relation input.
// The distinct type prevents mixing identity domains; it owns no allocation counter.
[<RequireQualifiedAccess>]
module BackingId =
    let create value = BackingId value

// SharedClaimId wraps the caller-supplied strong shared claim identity for this relation input.
// The distinct type prevents mixing identity domains; it owns no allocation counter.
[<RequireQualifiedAccess>]
module SharedClaimId =
    let create value = SharedClaimId value

type PlaceProjection =
    | FieldProjection of FieldId
    | CaseFieldProjection of CaseId * FieldId
    | IndexProjection of int
    | RangeProjection of uint64 * uint64
    | AffineIndexProjection of AffineValue
    | AffineRangeProjection of AffineRange

type Place =
    { Root: LocalId
      Projections: PlaceProjection list }

type LoanKind =
    | SharedLoan
    | ExclusiveLoan
    | BackingLoan
    | InvalidationLoan
    | NextChangeRetentionLoan
    | ResetInvalidationLoan
    | ResetRetentionLoan
    | GenerationBoundLoan
    | RewindInvalidationLoan
    | RewindRetentionLoan
    | ReleaseInvalidationLoan
    | ReleaseRetentionLoan

type AccessKind =
    | ReadAccess
    | WriteAccess
    /// A physical write through this carrier; only its authenticated exclusive
    /// authority (or an established alias of that authority) may pass it.
    | WriteThroughAccess of Place
    | MoveAccess
    | InvalidateAccess
    /// The place's scope ends; every live loan of it conflicts.
    | ScopeEndAccess
    | ResetAccess
    | RewindAccess
    | ReleaseAccess

type LoanIssue =
    { Loan: LoanId
      Place: Place
      Kind: LoanKind
      Point: PointId }

type ChangeReservation =
    { Loan: LoanId
      Place: Place
      ReservedAt: PointId
      ActivatedAt: PointId option
      CompletedAt: PointId option }

type Access =
    { Point: PointId
      Place: Place
      Kind: AccessKind }

type SharedStrongClaim =
    { Claim: SharedClaimId
      Backing: BackingId
      Place: Place
      CreatedAt: PointId
      DischargedAt: PointId option }

type CrossingEvidence = { Place: Place; Fact: CrossingFact }

type CrossingDemand =
    { Point: PointId
      Place: Place
      Fact: CrossingFact }

type SuspensionRequirement =
    | NoSuspendRequirement
    | RetainedSharedBackingRequirement
    // A closure environment held across a suspension whose site runs again while an earlier
    // environment from it is still held: one frame slot cannot hold both (MirClosureEnvironments).
    | ClosureEnvironmentRequirement
    // A callable invocation still Selectable after specialization: runtime-erased Selectable
    // dispatch, which the language rejects (MirAsync.prepareSpecialization, SEM421).
    | ErasedSelectableDispatchRequirement
    | ContextRequirement of CrossingFact

type SuspensionResumePolicy =
    | SameExecutionContextSameNativeThread
    | SameExecutionContextMayChangeNativeThread
    | MayRelocateExecutionContext

type SuspensionDemand =
    { Point: PointId
      Place: Place
      Requirement: SuspensionRequirement }

type RelationInput =
    { Points: PointId list
      Edges: (PointId * PointId) list
      Loans: LoanIssue list
      LoanUses: (LoanId * PointId) list
      LoanKills: (LoanId * PointId) list
      ChangeReservations: ChangeReservation list
      Accesses: Access list
      AffineFacts: (PointId * AffineFact) list
      DisjointLoans: (LoanId * LoanId) list
      // Two static loans of one evaluated borrow: a loan re-issued for the carrier a
      // store forwards it into, and its source. They never conflict with each other;
      // each still conflicts with accesses and with every other loan.
      SameAuthorityLoans: (LoanId * LoanId) list
      SharedStrongClaims: SharedStrongClaim list
      SharedLoanBackings: (LoanId * BackingId) list
      SharedBackingReleases: (PointId * Place * Place * BackingId) list
      LoanCarriers: (LoanId * Place) list
      CrossingEvidence: CrossingEvidence list
      CrossingDemands: CrossingDemand list
      SuspensionResumePolicy: SuspensionResumePolicy
      SuspensionDemands: SuspensionDemand list
      // Points that exist only in the solve and stand for no source position of their own
      // (the planned cleanup executions and storage reclaims of a body before Primitive,
      // PERF-VERIFY-001 R58). A planned point can be a conflict, but a conflict's "used later"
      // witness is the nearest use at a point outside this set; a planned use is the witness
      // only when no other use of the loan is reachable.
      SyntheticPoints: Set<PointId> }

type RelationError =
    | InvalidPoint of PointId
    | DuplicateLoan of LoanId
    | UnknownLoan of LoanId
    | DeadLoanUse of LoanId * PointId
    | ActivationWithoutReservation of LoanId
    | CompletionWithoutActivation of LoanId
    | InvalidBacking of BackingId
    | ConflictingLoans of PointId * LoanId * LoanId
    | ConflictingAccess of PointId * LoanId * AccessKind
    | ContradictoryDisjointLoan of LoanId * LoanId
    | DuplicateSharedClaim of SharedClaimId
    | InvalidSharedClaimLoan of LoanId
    | ContradictorySharedLoanBacking of LoanId
    | InvalidSharedClaimPoint of SharedClaimId * PointId
    | InvalidCrossingPoint of PointId
    | ContradictoryCrossingEvidence of Place
    | UnsatisfiedCrossingDemand of PointId * Place * CrossingFact
    | NoSuspendAcrossSuspension of PointId * Place
    | MissingRetainedSuspensionBacking of PointId * Place
    | UnsatisfiedSuspensionContext of PointId * Place * CrossingFact

// The (loan, point) pairs where each loan is live, and where each change reservation
// is reserved or active, sorted by loan and point. No verdict reads them; they are an
// inspection of the solve, flattened only when forced.
type RelationLoanStates =
    { LiveLoans: (LoanId * PointId) list
      ReservedChanges: (LoanId * PointId) list
      ActiveChanges: (LoanId * PointId) list }

type RelationSolution =
    {
        LoanStates: Lazy<RelationLoanStates>
        ConflictWitnesses: (RelationError * LoanId * PointId option) list
        Errors: RelationError list
        Telemetry: RelationTelemetry
        /// The solve's metered work (BORROW-CORE-001 T2.7, C09/C10): its charged worklist
        /// operations plus the 64-bit words its dense point sets read and write, so the charge
        /// tracks the pair loop's traffic. The admission budget stays the worklist count alone.
        Work: int64
    }

/// The solve's counters. Production reads only WorklistOperations (inside Work); the others
/// are a test-observable surface kept because the pinned historical DenseParity preimages hash
/// this record's `%A` text, so adding or removing a field would break them (T2.7c).
and RelationTelemetry =
    { RelationCount: int
      EdgeSensitiveFallbackCount: int
      DisjointnessQueries: int
      AffineProofQueries: int
      ProofDepth: int
      WorklistOperations: int
      CutoffCount: int }

/// A relation solve refused at one of its admission limits (BORROW-CORE-001 T2.6, C08): the
/// limit's name, its maximum and the observed value. A value, never an exception: the caller
/// that knows the function maps it to the request's capacity outcome.
type RelationCapacity =
    { Limit: string
      Maximum: int64
      Observed: int64 }

[<RequireQualifiedAccess>]
module RelationCapacity =
    /// The refusal's BND001 text: the work limit, or the input/fact admission limits. Test-only:
    /// production maps the refusal to QueryCapacity; the raw relation tests and the pinned
    /// DenseParity preimages keep this historical text (T2.6c).
    let message (capacity: RelationCapacity) =
        if capacity.Limit = "relation-work" then
            "BND001 relation solving exceeds the admitted work budget"
        else
            "BND001 relation solving exceeds the admitted input/fact budget"

exception private RelationWorkExceeded of RelationCapacity

// Relations interprets the input graph and loan facts into conflicts and witnesses.
// Its per-call indexes share one budget; no state is retained between analyses.
/// The explicit sort key of a relation error (decision DS1, NR1): its point (none sorts
/// first), then the error itself in its structural order (case in declaration order, then its
/// numeric identities), so `PointId 9` precedes `PointId 10`.
type RelationErrorKey = { Point: int; Error: RelationError }

[<RequireQualifiedAccess>]
module RelationError =
    /// The point an error is reported at, when it has one.
    let point =
        function
        | InvalidPoint point
        | DeadLoanUse(_, point)
        | ConflictingLoans(point, _, _)
        | ConflictingAccess(point, _, _)
        | InvalidSharedClaimPoint(_, point)
        | InvalidCrossingPoint point
        | UnsatisfiedCrossingDemand(point, _, _)
        | NoSuspendAcrossSuspension(point, _)
        | MissingRetainedSuspensionBacking(point, _)
        | UnsatisfiedSuspensionContext(point, _, _) -> Some point
        | DuplicateLoan _
        | UnknownLoan _
        | ActivationWithoutReservation _
        | CompletionWithoutActivation _
        | InvalidBacking _
        | ContradictoryDisjointLoan _
        | DuplicateSharedClaim _
        | InvalidSharedClaimLoan _
        | ContradictorySharedLoanBacking _
        | ContradictoryCrossingEvidence _ -> None

    let key error =
        { Point = point error |> Option.map PointId.value |> Option.defaultValue -1
          Error = error }

    /// The solver's error order.
    let compare (left: RelationError) (right: RelationError) =
        Operators.compare (key left) (key right)

[<RequireQualifiedAccess>]
module Relations =
    // Unknown or exhausted affine proofs remain possible overlap. Only a proven
    // disjoint projection stops the comparison; a prefix still overlaps its children.
    let private placeOverlapsWith facts (left: Place) (right: Place) =
        let mutable affineQueries = 0
        let mutable proofDepth = 0
        let mutable worklistOperations = 0
        let mutable cutoffCount = 0

        let proved (result, telemetry: DisjointnessTelemetry) =
            affineQueries <- affineQueries + telemetry.AffineQueries
            proofDepth <- max proofDepth telemetry.ProofDepth
            worklistOperations <- worklistOperations + telemetry.WorklistOperations
            cutoffCount <- cutoffCount + telemetry.CutoffCount
            result

        if left.Root <> right.Root then
            false,
            { AffineQueries = 0
              ProofDepth = 0
              WorklistOperations = 0
              CutoffCount = 0 }
        else
            let rec overlaps left right =
                match left, right with
                | [], _
                | _, [] -> true
                | FieldProjection leftField :: _, FieldProjection rightField :: _ when leftField <> rightField -> false
                | CaseFieldProjection(leftCase, leftField) :: _, CaseFieldProjection(rightCase, rightField) :: _ when
                    leftCase <> rightCase || leftField <> rightField
                    ->
                    false
                | IndexProjection leftIndex :: _, IndexProjection rightIndex :: _ when leftIndex <> rightIndex -> false
                | RangeProjection(leftStart, leftEnd) :: _, RangeProjection(rightStart, rightEnd) :: _ when
                    leftStart < leftEnd
                    && rightStart < rightEnd
                    && (leftEnd <= rightStart || rightEnd <= leftStart)
                    ->
                    false
                | IndexProjection index :: _, RangeProjection(start, finish) :: _
                | RangeProjection(start, finish) :: _, IndexProjection index :: _ when
                    start < finish && (uint64 index < start || uint64 index >= finish)
                    ->
                    false
                | AffineIndexProjection leftIndex :: _, AffineIndexProjection rightIndex :: _ ->
                    MirDisjointness.proveDistinct facts leftIndex rightIndex |> proved |> not
                | AffineRangeProjection leftRange :: _, AffineRangeProjection rightRange :: _ ->
                    MirDisjointness.proveRanges facts leftRange rightRange |> proved |> not
                | AffineIndexProjection index :: _, AffineRangeProjection range :: _
                | AffineRangeProjection range :: _, AffineIndexProjection index :: _ ->
                    let endExclusive =
                        match index with
                        | AffineConstant value when value < System.UInt64.MaxValue -> AffineConstant(value + 1UL)
                        | AffineLocal local -> AffineLocalPlusConstant(local, 1L)
                        | AffineLocalPlusConstant(local, offset) when offset < System.Int64.MaxValue ->
                            AffineLocalPlusConstant(local, offset + 1L)
                        | _ -> index

                    MirDisjointness.proveRanges
                        facts
                        { Start = index
                          EndExclusive = endExclusive }
                        range
                    |> proved
                    |> not
                | IndexProjection index :: _, AffineIndexProjection affine :: _
                | AffineIndexProjection affine :: _, IndexProjection index :: _ ->
                    MirDisjointness.proveDistinct facts (AffineConstant(uint64 index)) affine
                    |> proved
                    |> not
                | RangeProjection(start, finish) :: _, AffineRangeProjection range :: _
                | AffineRangeProjection range :: _, RangeProjection(start, finish) :: _ when start <= finish ->
                    MirDisjointness.proveRanges
                        facts
                        { Start = AffineConstant start
                          EndExclusive = AffineConstant finish }
                        range
                    |> proved
                    |> not
                | leftHead :: leftTail, rightHead :: rightTail when leftHead = rightHead -> overlaps leftTail rightTail
                | _ -> true

            let result = overlaps left.Projections right.Projections

            result,
            { AffineQueries = affineQueries
              ProofDepth = proofDepth
              WorklistOperations = worklistOperations
              CutoffCount = cutoffCount }

    let placeOverlaps left right = placeOverlapsWith [] left right |> fst

    let private maxPoints = 32768
    let private maxEdges = 131072
    let private maxFacts = 2097152L
    let private maxWork = 8388608

    let private solveAdmitted (input: RelationInput) relationCount =
        let mutable worklistOperations = 0
        let mutable disjointnessQueries = 0
        let mutable affineProofQueries = 0
        let mutable proofDepth = 0
        let mutable cutoffCount = 0
        let mutable edgeSensitiveFallbackCount = 0

        // Words of the dense point sets read or written (T2.7); metered, never budgeted.
        let mutable wordOperations = 0L

        let charge amount =
            worklistOperations <- worklistOperations + amount

            if worklistOperations > maxWork then
                raise (
                    RelationWorkExceeded
                        { Limit = "relation-work"
                          Maximum = int64 maxWork
                          Observed = int64 worklistOperations }
                )

        let factsByPoint =
            input.AffineFacts
            |> List.groupBy fst
            |> List.map (fun (point, facts) -> point, facts |> List.map snd)
            |> Map.ofList

        let factsAt point =
            Map.tryFind point factsByPoint |> Option.defaultValue []

        let placeOverlapsAt point left right =
            disjointnessQueries <- disjointnessQueries + 1
            let facts = factsAt point

            let overlaps, telemetry = placeOverlapsWith facts left right
            affineProofQueries <- affineProofQueries + telemetry.AffineQueries
            proofDepth <- max proofDepth telemetry.ProofDepth
            charge telemetry.WorklistOperations
            cutoffCount <- cutoffCount + telemetry.CutoffCount

            if telemetry.AffineQueries > 0 then
                edgeSensitiveFallbackCount <- edgeSensitiveFallbackCount + 1

            overlaps

        let points = input.Points |> Set.ofList
        let successors = Dictionary<PointId, ResizeArray<PointId>>()
        let predecessors = Dictionary<PointId, ResizeArray<PointId>>()

        let add (table: Dictionary<PointId, ResizeArray<PointId>>) key value =
            match table.TryGetValue key with
            | true, values -> values.Add value
            | _ -> table.Add(key, ResizeArray [ value ])

        input.Edges
        |> List.iter (fun (source, target) ->
            add successors source target
            add predecessors target source)

        // Point sets are bitsets over the points in ascending order (DenseAnalysis), so
        // their iteration is the ascending order the F# sets they replace had.
        let pointIndex = DenseIndex(Set.toArray points)
        let setWords = int64 ((pointIndex.Count + 63) / 64)

        // One unit per word of each of `sets` dense point-set operations.
        let chargeWords sets =
            wordOperations <- wordOperations + int64 sets * setWords

        let reachable (table: Dictionary<PointId, ResizeArray<PointId>>) starts blocked =
            let reached = DenseSet pointIndex
            chargeWords 1
            let pending = Queue<PointId>()
            starts |> Seq.iter pending.Enqueue

            while pending.Count > 0 do
                charge 1
                let point = pending.Dequeue()

                if reached.Add point && not (blocked point) then
                    match table.TryGetValue point with
                    | true, next -> next |> Seq.iter pending.Enqueue
                    | _ -> ()

            reached

        let loanIds = input.Loans |> List.map _.Loan
        let reservationIds = input.ChangeReservations |> List.map _.Loan
        let reservationLoans = Set.ofList reservationIds
        let allLoanIds = Set.ofList (loanIds @ reservationIds)
        let errors = ResizeArray<RelationError>()

        let contains broader narrower =
            broader.Root = narrower.Root
            && broader.Projections.Length <= narrower.Projections.Length
            && List.take broader.Projections.Length narrower.Projections = broader.Projections

        let disjointLoans =
            input.DisjointLoans
            |> List.choose (fun (left, right) ->
                if
                    left = right
                    || not (allLoanIds.Contains left)
                    || not (allLoanIds.Contains right)
                then
                    errors.Add(ContradictoryDisjointLoan(left, right))
                    None
                else
                    Some(left, right))

        let loanPair left right =
            if LoanId.value left <= LoanId.value right then
                left, right
            else
                right, left

        let disjointLoanPairs =
            disjointLoans |> Seq.map (fun (left, right) -> loanPair left right) |> HashSet

        let provenDisjointLoans left right =
            disjointLoanPairs.Contains(loanPair left right)

        let sameAuthorityPairs =
            input.SameAuthorityLoans
            |> List.choose (fun (left, right) ->
                match List.filter (allLoanIds.Contains >> not) [ left; right ] with
                | [] -> Some(loanPair left right)
                | unknown ->
                    unknown |> List.iter (UnknownLoan >> errors.Add)
                    None)
            |> HashSet

        let sameAuthority left right =
            sameAuthorityPairs.Contains(loanPair left right)

        input.Edges
        |> List.collect (fun (source, target) -> [ source; target ])
        |> List.append input.Points
        |> List.filter (points.Contains >> not)
        |> List.iter (InvalidPoint >> errors.Add)

        let duplicateLoans =
            (loanIds @ reservationIds)
            |> List.countBy id
            |> List.choose (fun (loan, count) -> if count > 1 then Some loan else None)
            |> Set.ofList

        duplicateLoans |> Set.iter (DuplicateLoan >> errors.Add)

        let validLoans =
            input.Loans |> List.filter (_.Loan >> duplicateLoans.Contains >> not)

        let validReservations =
            input.ChangeReservations
            |> List.filter (_.Loan >> duplicateLoans.Contains >> not)

        input.LoanUses @ input.LoanKills
        |> List.iter (fun (loan, point) ->
            if not (allLoanIds.Contains loan) then
                errors.Add(UnknownLoan loan)

            if not (points.Contains point) then
                errors.Add(InvalidPoint point))

        let killsByLoan =
            input.LoanKills
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let usesByLoan =
            input.LoanUses
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ -> List.map snd >> Set.ofList)

        let live = Dictionary<LoanId, DenseSet<PointId>>()
        let kinds = Dictionary<LoanId, LoanKind * Place>()

        // A loan is live where issue-reachability meets use-reachability backwards.
        // One point is one instruction: its uses are evaluated first, then its kill, then
        // its own accesses (COINCIDENT-USE-LIVENESS-001). A kill stops the forward walk and
        // is removed from the live set; it stops the backward walk only where it is not also
        // a use of the loan, so a loan used at its own kill point is live on every point from
        // its issue up to that point. Unreachable uses produce their own diagnostic rather
        // than extending the loan.
        validLoans
        |> List.iter (fun issue ->
            if not (points.Contains issue.Point) then
                errors.Add(InvalidPoint issue.Point)

            let kills = Map.tryFind issue.Loan killsByLoan |> Option.defaultValue Set.empty
            let uses = Map.tryFind issue.Loan usesByLoan |> Option.defaultValue Set.empty
            let killsAfterUses = Set.difference kills uses
            let forward = reachable successors [ issue.Point ] kills.Contains
            let backward = reachable predecessors uses killsAfterUses.Contains
            let livePoints = (forward.Intersect backward).ExceptKeys kills
            charge livePoints.Count
            chargeWords 4
            live[issue.Loan] <- livePoints
            kinds[issue.Loan] <- issue.Kind, issue.Place

            uses
            |> Set.filter (forward.Contains >> not)
            |> Set.iter (fun point -> errors.Add(DeadLoanUse(issue.Loan, point))))

        let reserved = Dictionary<LoanId, DenseSet<PointId>>()
        let active = Dictionary<LoanId, DenseSet<PointId>>()

        // Reservation permits a pre-activation interval distinct from exclusive use.
        // Completion cuts both intervals; reachability checks reject an activation or
        // completion that cannot follow its required predecessor event.
        validReservations
        |> List.iter (fun reservation ->
            if not (points.Contains reservation.ReservedAt) then
                errors.Add(InvalidPoint reservation.ReservedAt)

            if reservation.ActivatedAt.IsNone && reservation.CompletedAt.IsSome then
                errors.Add(CompletionWithoutActivation reservation.Loan)

            reservation.ActivatedAt
            |> Option.filter (points.Contains >> not)
            |> Option.iter (InvalidPoint >> errors.Add)

            reservation.CompletedAt
            |> Option.filter (points.Contains >> not)
            |> Option.iter (InvalidPoint >> errors.Add)

            let completion = reservation.CompletedAt |> Option.toList |> Set.ofList
            // A reservation can end without activation on a failed argument edge.
            // Existing per-loan kills also express multiple invocation exits; they
            // never authorize an activation or use after that edge has ended it.
            let kills =
                Map.tryFind reservation.Loan killsByLoan |> Option.defaultValue Set.empty

            let stops = Set.union completion kills

            let reservationReach =
                reachable successors [ reservation.ReservedAt ] stops.Contains

            let activationReach =
                reservation.ActivatedAt
                |> Option.map (fun point -> reachable successors [ point ] stops.Contains)
                |> Option.defaultValue (DenseSet pointIndex)

            match reservation.ActivatedAt with
            | Some activation when not (reservationReach.Contains activation) || kills.Contains activation ->
                errors.Add(ActivationWithoutReservation reservation.Loan)
            | _ -> ()

            match reservation.ActivatedAt, reservation.CompletedAt with
            | Some _, Some completion when not (activationReach.Contains completion) ->
                errors.Add(CompletionWithoutActivation reservation.Loan)
            | _ -> ()

            let reservedPoints = (reservationReach.Except activationReach).ExceptKeys stops
            let activePoints = activationReach.ExceptKeys stops
            let livePoints = reservationReach.ExceptKeys stops

            Map.tryFind reservation.Loan usesByLoan
            |> Option.defaultValue Set.empty
            |> Set.filter (livePoints.Contains >> not)
            |> Set.iter (fun point -> errors.Add(DeadLoanUse(reservation.Loan, point)))

            charge (reservedPoints.Count + activePoints.Count + livePoints.Count)
            chargeWords 10
            reserved[reservation.Loan] <- reservedPoints
            active[reservation.Loan] <- activePoints
            live[reservation.Loan] <- livePoints
            kinds[reservation.Loan] <- ExclusiveLoan, reservation.Place)

        let state loan point =
            let reserved' =
                reserved.TryGetValue loan
                |> function
                    | true, values -> values.Contains point
                    | _ -> false

            let active' =
                active.TryGetValue loan
                |> function
                    | true, values -> values.Contains point
                    | _ -> false

            reserved', active'

        // Only admitted loans enter the loan loops: a duplicate id (across Loans and
        // ChangeReservations too) is a DuplicateLoan and has no kind or live set, so no loop
        // ever reads an identity outside `kinds` (BORROW-CORE-001 T2.1, C04).
        let orderedLoans = kinds.Keys |> Seq.toArray |> Array.sortBy LoanId.value

        let issuePoints =
            (validLoans |> List.map (fun loan -> loan.Loan, loan.Point))
            @ (validReservations |> List.map (fun loan -> loan.Loan, loan.ReservedAt))
            |> Map.ofList

        let reachableFrom = Dictionary<PointId, DenseSet<PointId>>()

        let reaches source target =
            let reached =
                match reachableFrom.TryGetValue source with
                | true, reached -> reached
                | _ ->
                    let reached = reachable successors [ source ] (fun _ -> false)
                    charge reached.Count
                    chargeWords 1
                    reachableFrom[source] <- reached
                    reached

            reached.Contains target

        // Issue points on mutually exclusive branches must not conflict solely
        // because both loans reach a later join. Require an ordering path between
        // their issues before testing the overlap of their live-point sets.
        let canCoexist left right =
            match Map.tryFind left issuePoints, Map.tryFind right issuePoints with
            | Some leftPoint, Some rightPoint -> reaches leftPoint rightPoint || reaches rightPoint leftPoint
            | _ -> true

        let crossingByPlace =
            input.CrossingEvidence
            |> List.groupBy _.Place
            |> List.map (fun (place, evidence) -> place, (evidence |> List.map _.Fact |> Set.ofList))
            |> Map.ofList

        crossingByPlace
        |> Map.iter (fun place facts ->
            if
                (facts.Contains SendRequired && facts.Contains NoSendRequired)
                || (facts.Contains ThreadLocalRequired && not (facts.Contains NoSendRequired))
                || (facts.Contains SyncRequired && not (facts.Contains ShareRequired))
            then
                errors.Add(ContradictoryCrossingEvidence place))

        input.CrossingDemands
        |> List.iter (fun demand ->
            if not (points.Contains demand.Point) then
                errors.Add(InvalidCrossingPoint demand.Point)
            else
                let facts =
                    Map.tryFind demand.Place crossingByPlace |> Option.defaultValue Set.empty

                let satisfied =
                    facts.Contains demand.Fact
                    || (demand.Fact = ShareRequired && facts.Contains SyncRequired)

                if not satisfied then
                    errors.Add(UnsatisfiedCrossingDemand(demand.Point, demand.Place, demand.Fact)))

        let duplicateClaims =
            input.SharedStrongClaims
            |> List.countBy _.Claim
            |> List.choose (fun (claim, count) -> if count > 1 then Some claim else None)
            |> Set.ofList

        duplicateClaims |> Set.iter (DuplicateSharedClaim >> errors.Add)

        let sharedClaims =
            input.SharedStrongClaims
            |> List.filter (fun claim ->
                if duplicateClaims.Contains claim.Claim then
                    false
                elif not (points.Contains claim.CreatedAt) then
                    errors.Add(InvalidSharedClaimPoint(claim.Claim, claim.CreatedAt))
                    false
                elif claim.DischargedAt |> Option.exists (points.Contains >> not) then
                    errors.Add(InvalidSharedClaimPoint(claim.Claim, claim.DischargedAt.Value))
                    false
                else
                    true)

        let sharedLoanBackings =
            input.SharedLoanBackings
            |> List.groupBy fst
            |> List.choose (fun (loan, values) ->
                let backings = values |> List.map snd |> List.distinct

                if not (allLoanIds.Contains loan) then
                    errors.Add(InvalidSharedClaimLoan loan)
                    None
                elif backings.Length <> 1 then
                    errors.Add(ContradictorySharedLoanBacking loan)
                    None
                else
                    Some(loan, backings.Head))
            |> Map.ofList

        let claimsCreatedAt = sharedClaims |> List.groupBy _.CreatedAt |> Map.ofList

        let claimsDischargedAt =
            sharedClaims
            |> List.choose (fun claim -> claim.DischargedAt |> Option.map (fun point -> point, claim))
            |> List.groupBy fst
            |> List.map (fun (point, claims) -> point, claims |> List.map snd)
            |> Map.ofList

        let entryPoints =
            points
            |> Set.filter (fun point ->
                match predecessors.TryGetValue point with
                | true, values -> values.Count = 0
                | _ -> true)

        let reachablePoints = reachable successors entryPoints (fun _ -> false)
        let allClaims = sharedClaims |> List.map _.Claim |> Set.ofList
        let claimState = Dictionary<PointId, Set<SharedClaimId>>()
        let claimOut = Dictionary<PointId, Set<SharedClaimId>>()

        let reachableOrder = reachablePoints.Keys

        reachableOrder
        |> Seq.iter (fun point ->
            claimState[point] <- if entryPoints.Contains point then Set.empty else allClaims
            claimOut[point] <- if entryPoints.Contains point then Set.empty else allClaims)

        // Shared retention is a must fact: a claim must survive every reachable
        // predecessor. Seed non-entry points at the full claim set, intersect at
        // joins, then apply creation before discharge so at-point and after-point
        // states remain distinct for releases on the same point.
        let mutable claimsChanged = true

        while claimsChanged do
            claimsChanged <- false

            for point in reachableOrder do
                charge 1

                let incomingClaims =
                    if entryPoints.Contains point then
                        Set.empty
                    else
                        match predecessors.TryGetValue point with
                        | true, values ->
                            values
                            |> Seq.filter reachablePoints.Contains
                            |> Seq.map (fun predecessor -> claimOut[predecessor])
                            |> Seq.reduce Set.intersect
                        | _ -> Set.empty

                let atPoint =
                    Map.tryFind point claimsCreatedAt
                    |> Option.defaultValue []
                    |> List.fold (fun state claim -> Set.add claim.Claim state) incomingClaims

                let afterPoint =
                    Map.tryFind point claimsDischargedAt
                    |> Option.defaultValue []
                    |> List.fold (fun state claim -> Set.remove claim.Claim state) atPoint

                charge (incomingClaims.Count + atPoint.Count + afterPoint.Count)

                if claimState[point] <> atPoint || claimOut[point] <> afterPoint then
                    claimState[point] <- atPoint
                    claimOut[point] <- afterPoint
                    claimsChanged <- true

        let carriersByLoan =
            input.LoanCarriers
            |> List.groupBy fst
            |> List.map (fun (loan, carriers) -> loan, carriers |> List.map snd |> List.distinct)
            |> Map.ofList

        input.LoanCarriers
        |> List.iter (fun (loan, _) ->
            if not (allLoanIds.Contains loan) then
                errors.Add(UnknownLoan loan))

        let claimsByBacking = Dictionary<BackingId, ResizeArray<SharedClaimId>>()

        for claim in sharedClaims do
            match claimsByBacking.TryGetValue claim.Backing with
            | true, claims -> claims.Add claim.Claim
            | _ -> claimsByBacking[claim.Backing] <- ResizeArray([ claim.Claim ])

        let liveClaimsByBacking = Dictionary<PointId * BackingId, int>()
        let dischargedLiveClaims = Dictionary<PointId * BackingId * Place, int>()
        let dischargedClaimsByBacking = Dictionary<PointId * BackingId, int>()

        for KeyValue(point, liveClaims) in claimState do
            for KeyValue(backing, claims) in claimsByBacking do
                charge claims.Count
                let count = claims |> Seq.filter liveClaims.Contains |> Seq.length

                if count > 0 then
                    liveClaimsByBacking[(point, backing)] <- count

            for claim in Map.tryFind point claimsDischargedAt |> Option.defaultValue [] do
                if liveClaims.Contains claim.Claim then
                    let key = point, claim.Backing, claim.Place

                    let count =
                        match dischargedLiveClaims.TryGetValue key with
                        | true, value -> value
                        | _ -> 0

                    dischargedLiveClaims[key] <- count + 1

                    let backingKey = point, claim.Backing

                    let total =
                        match dischargedClaimsByBacking.TryGetValue backingKey with
                        | true, value -> value
                        | _ -> 0

                    dischargedClaimsByBacking[backingKey] <- total + 1

        let liveStrongClaim backing point =
            liveClaimsByBacking.ContainsKey(point, backing)

        input.SuspensionDemands
        |> List.iter (fun demand ->
            if not (points.Contains demand.Point) then
                errors.Add(InvalidCrossingPoint demand.Point)
            else
                match demand.Requirement with
                | NoSuspendRequirement -> errors.Add(NoSuspendAcrossSuspension(demand.Point, demand.Place))
                // The async frame planner owns closure environment crossings; no borrow fact
                // demands one, so a demand of it is invalid input.
                | ClosureEnvironmentRequirement
                | ErasedSelectableDispatchRequirement -> errors.Add(InvalidCrossingPoint demand.Point)
                | ContextRequirement fact ->
                    let satisfied =
                        match input.SuspensionResumePolicy, fact with
                        | SameExecutionContextSameNativeThread, (NoSendRequired | ThreadLocalRequired) -> true
                        | SameExecutionContextMayChangeNativeThread, NoSendRequired -> true
                        | MayRelocateExecutionContext, SendRequired -> true
                        | _, (ShareRequired | SyncRequired | StableAddressRequired) -> true
                        | _ -> false

                    if not satisfied then
                        errors.Add(UnsatisfiedSuspensionContext(demand.Point, demand.Place, fact))
                | RetainedSharedBackingRequirement ->
                    let retained =
                        orderedLoans
                        |> Array.exists (fun loan ->
                            match kinds.TryGetValue loan, live.TryGetValue loan with
                            | (true, (BackingLoan, _)), (true, livePoints) when livePoints.Contains demand.Point ->
                                let carriesDemand =
                                    Map.tryFind loan carriersByLoan
                                    |> Option.defaultValue []
                                    |> List.exists (placeOverlaps demand.Place)

                                carriesDemand
                                && (Map.tryFind loan sharedLoanBackings
                                    |> Option.exists (fun backing -> liveStrongClaim backing demand.Point))
                            | _ -> false)

                    if not retained then
                        errors.Add(MissingRetainedSuspensionBacking(demand.Point, demand.Place)))

        let backingReleases =
            input.SharedBackingReleases
            |> List.distinct
            |> List.filter (fun (point, _, logical, backing) ->
                charge sharedClaims.Length

                let valid =
                    sharedClaims
                    |> List.exists (fun claim ->
                        claim.Place = logical
                        && claim.Backing = backing
                        && claim.DischargedAt = Some point)

                if not valid then
                    errors.Add(InvalidBacking backing)

                valid)
            |> List.groupBy (fun (point, physical, _, _) -> point, physical)
            |> Map.ofList

        // A move can release one logical shared owner without invalidating backing
        // only if a live claim remains after all discharges at this point. Count
        // physical and logical release evidence separately; one retained alias is
        // not proof that the owner being released was itself live.
        let releaseHasSurvivingClaim loan (access: Access) =
            let survives logical backing =
                let released =
                    match dischargedLiveClaims.TryGetValue((access.Point, backing, logical)) with
                    | true, count -> count
                    | _ -> 0

                let live =
                    match liveClaimsByBacking.TryGetValue((access.Point, backing)) with
                    | true, count -> count
                    | _ -> 0

                let discharged =
                    match dischargedClaimsByBacking.TryGetValue((access.Point, backing)) with
                    | true, count -> count
                    | _ -> 0

                released > 0 && live > discharged

            (Map.tryFind loan sharedLoanBackings |> Option.exists (survives access.Place))
            || (let _, physical = kinds[loan]

                physical = access.Place
                && (Map.tryFind (access.Point, physical) backingReleases
                    |> Option.defaultValue []
                    |> List.exists (fun (_, _, logical, backing) ->
                        charge 1
                        survives logical backing)))

        for index = 0 to orderedLoans.Length - 1 do
            let left = orderedLoans[index]

            for rightIndex = index + 1 to orderedLoans.Length - 1 do
                charge 1
                let right = orderedLoans[rightIndex]

                if live.ContainsKey left && live.ContainsKey right then
                    let leftKind, leftPlace = kinds[left]
                    let rightKind, rightPlace = kinds[right]

                    if
                        not (provenDisjointLoans left right)
                        && not (sameAuthority left right)
                        && canCoexist left right
                    then
                        let coexistence = live[left].Intersect live[right]
                        charge coexistence.Count
                        chargeWords 3

                        coexistence.Keys
                        |> Seq.iter (fun point ->
                            if placeOverlapsAt point leftPlace rightPlace then
                                let leftReserved, leftActive = state left point
                                let rightReserved, rightActive = state right point

                                let leftIssuedExclusive = leftKind = ExclusiveLoan && not leftReserved
                                let rightIssuedExclusive = rightKind = ExclusiveLoan && not rightReserved

                                let passive kind =
                                    kind = BackingLoan
                                    || kind = InvalidationLoan
                                    || kind = NextChangeRetentionLoan
                                    || kind = ResetInvalidationLoan
                                    || kind = ResetRetentionLoan
                                    || kind = GenerationBoundLoan
                                    || kind = RewindInvalidationLoan
                                    || kind = RewindRetentionLoan
                                    || kind = ReleaseInvalidationLoan
                                    || kind = ReleaseRetentionLoan

                                if
                                    (leftActive && not (passive rightKind))
                                    || (rightActive && not (passive leftKind))
                                    || (leftReserved && rightReserved)
                                    || (leftReserved && rightIssuedExclusive)
                                    || (rightReserved && leftIssuedExclusive)
                                    || (not leftReserved
                                        && not rightReserved
                                        && ((leftKind = ExclusiveLoan && not (passive rightKind))
                                            || (rightKind = ExclusiveLoan && not (passive leftKind))))
                                then
                                    errors.Add(ConflictingLoans(point, left, right)))

        input.Accesses
        |> List.iter (fun access ->
            if not (points.Contains access.Point) then
                errors.Add(InvalidPoint access.Point)

            orderedLoans
            |> Array.iter (fun loan ->
                charge 1

                let kind, place = kinds[loan]
                let isLive = live.ContainsKey loan && live[loan].Contains access.Point

                if isLive then
                    let reserved', active' = state loan access.Point

                    let conflict =
                        placeOverlapsAt access.Point place access.Place
                        && (match access.Kind with
                            | ReadAccess -> active' || (kind = ExclusiveLoan && not reserved')
                            | WriteAccess ->
                                reserved'
                                || active'
                                || kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = InvalidationLoan
                                || kind = NextChangeRetentionLoan
                            | WriteThroughAccess carrier ->
                                // The carrier's exclusive authority (the loan itself or an
                                // established alias of it) authorizes the write only while it
                                // holds at the write (BORROW-CORE-001 T2.2, C05): a reservation
                                // only while active, never while merely reserved or at its kill
                                // (C07); an ordinary loan while live, or used at the write's own
                                // point, whose uses precede its kill (C06).
                                let authorityHolds authority =
                                    if reservationLoans.Contains authority then
                                        snd (state authority access.Point)
                                    else
                                        (live.ContainsKey authority && live[authority].Contains access.Point)
                                        || (Map.tryFind authority usesByLoan
                                            |> Option.exists (fun uses -> uses.Contains access.Point))

                                let authorizedByCarrier =
                                    kind = ExclusiveLoan
                                    && contains place access.Place
                                    && (carriersByLoan
                                        |> Map.exists (fun authority carriers ->
                                            List.contains carrier carriers
                                            && (authority = loan || sameAuthority authority loan)
                                            && authorityHolds authority
                                            && (match kinds.TryGetValue authority with
                                                | true, (ExclusiveLoan, authorityPlace) ->
                                                    contains authorityPlace access.Place
                                                | _ -> false)))

                                // A partition sibling (DisjointLoans: a Next item and the
                                // cursor's unvisited remainder, split halves) covers a part the
                                // live loan does not: a write through a carrier holding such an
                                // exclusive sibling, live at the write (a reservation: active
                                // there) and containing the written place, cannot reach the
                                // live loan's part (COINCIDENT-USE-LIVENESS-001: the cursor's
                                // remainder is live up to the next Next that reads it).
                                // Deliberately stricter than authorityHolds: an ordinary sibling
                                // must be live at the write, with no use-at-the-write grace (C06),
                                // because no rule proves that a sibling used and killed at the
                                // write still separates the parts. Sharing authorityHolds would
                                // loosen this, so it stays a separate check (review F5).
                                let disjointByCarrier =
                                    carriersByLoan
                                    |> Map.exists (fun authority carriers ->
                                        List.contains carrier carriers
                                        && provenDisjointLoans authority loan
                                        && (if reservationLoans.Contains authority then
                                                // A reservation authorizes only while active
                                                // (BORROW-CORE-001 T2.2), never while only reserved.
                                                snd (state authority access.Point)
                                            else
                                                live.ContainsKey authority && live[authority].Contains access.Point)
                                        && (match kinds.TryGetValue authority with
                                            | true, (ExclusiveLoan, authorityPlace) ->
                                                contains authorityPlace access.Place
                                            | _ -> false))

                                not authorizedByCarrier
                                && not disjointByCarrier
                                && (reserved'
                                    || active'
                                    || kind = SharedLoan
                                    || kind = ExclusiveLoan
                                    || kind = InvalidationLoan
                                    || kind = NextChangeRetentionLoan)
                            | InvalidateAccess -> true
                            | MoveAccess -> not (releaseHasSurvivingClaim loan access)
                            | ScopeEndAccess -> true
                            | ResetAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = ResetInvalidationLoan
                                || kind = ResetRetentionLoan
                                || kind = GenerationBoundLoan
                            | RewindAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = RewindInvalidationLoan
                                || kind = RewindRetentionLoan
                            | ReleaseAccess ->
                                kind = SharedLoan
                                || kind = ExclusiveLoan
                                || kind = BackingLoan
                                || kind = ReleaseInvalidationLoan
                                || kind = ReleaseRetentionLoan)

                    if conflict then
                        errors.Add(ConflictingAccess(access.Point, loan, access.Kind))))

        let pairs (table: Dictionary<LoanId, DenseSet<PointId>>) =
            table
            |> Seq.collect (fun pair -> pair.Value.Keys |> Seq.map (fun point -> pair.Key, point))
            |> Seq.sortBy (fun (loan, point) -> LoanId.value loan, PointId.value point)
            |> Seq.toList

        // Breadth-first search chooses a nearest surviving use for a conflict.
        // Sorted successor IDs make equal-distance witness selection reproducible;
        // kills remain barriers and this diagnostic search also consumes work.
        // The witness is a use at a source point when one is reachable; a synthetic
        // point's use is the witness only otherwise (RelationInput.SyntheticPoints).
        let nearestUseAmong (admits: PointId -> bool) loan start =
            let targets = Map.tryFind loan usesByLoan |> Option.defaultValue Set.empty
            let kills = Map.tryFind loan killsByLoan |> Option.defaultValue Set.empty
            let reached = HashSet<PointId>()
            let pending = Queue<PointId>()
            pending.Enqueue start
            let mutable found = None

            // An ordinary loan's use at its own kill point precedes that kill, so it is a
            // witness; a reservation used at its kill point is dead (C07), so it is not.
            let usesBeforeKill = not (reservationLoans.Contains loan)

            while pending.Count > 0 && found.IsNone do
                charge 1
                let point = pending.Dequeue()

                if points.Contains point && reached.Add point then
                    let killed = kills.Contains point

                    if targets.Contains point && admits point && (usesBeforeKill || not killed) then
                        found <- Some point
                    elif not killed then
                        match successors.TryGetValue point with
                        | true, next -> next |> Seq.sortBy PointId.value |> Seq.iter pending.Enqueue
                        | _ -> ()

            found

        let nearestUse loan start =
            if input.SyntheticPoints.IsEmpty then
                nearestUseAmong (fun _ -> true) loan start
            else
                nearestUseAmong (input.SyntheticPoints.Contains >> not) loan start
                |> Option.orElseWith (fun () -> nearestUseAmong (fun _ -> true) loan start)

        let finalErrors =
            errors |> Seq.distinct |> Seq.sortWith RelationError.compare |> Seq.toList

        let conflictWitnesses =
            finalErrors
            |> List.collect (fun error ->
                match error with
                | ConflictingLoans(point, left, right) ->
                    [ error, left, nearestUse left point; error, right, nearestUse right point ]
                | ConflictingAccess(point, loan, _) -> [ error, loan, nearestUse loan point ]
                | _ -> [])

        { LoanStates =
            lazy
                { LiveLoans = pairs live
                  ReservedChanges = pairs reserved
                  ActiveChanges = pairs active }
          ConflictWitnesses = conflictWitnesses
          Errors = finalErrors
          Telemetry =
            { RelationCount = relationCount
              EdgeSensitiveFallbackCount = edgeSensitiveFallbackCount
              DisjointnessQueries = disjointnessQueries
              AffineProofQueries = affineProofQueries
              ProofDepth = proofDepth
              WorklistOperations = worklistOperations
              CutoffCount = cutoffCount }
          Work = int64 worklistOperations + wordOperations }

    // Reject oversized input/fact products before retaining per-point loan state.
    // Later traversal, pair and affine-proof work shares charge; the ceilings are
    // admission limits, not a claim that solving is linear in the input facts. A crossing
    // is a typed refusal (the first limit crossed, in the order points, edges, facts,
    // retained facts, then work during the solve); the at-cap comparisons are unchanged.
    let solve (input: RelationInput) : Result<RelationSolution, RelationCapacity> =

        let relationCount =
            input.Loans.Length
            + input.ChangeReservations.Length
            + input.Accesses.Length
            + input.DisjointLoans.Length
            + input.SameAuthorityLoans.Length

        let inputFactCount =
            [ relationCount
              input.Edges.Length
              input.LoanUses.Length
              input.LoanKills.Length
              input.AffineFacts.Length
              input.SharedStrongClaims.Length
              input.SharedLoanBackings.Length
              input.SharedBackingReleases.Length
              input.LoanCarriers.Length
              input.CrossingEvidence.Length
              input.CrossingDemands.Length
              input.SuspensionDemands.Length ]
            |> List.sumBy int64

        let retainedFactCeiling =
            int64 input.Points.Length
            * int64 (
                input.Loans.Length
                + input.ChangeReservations.Length
                + input.SharedStrongClaims.Length
            )

        let refusal =
            [ "relation-points", int64 maxPoints, int64 input.Points.Length
              "relation-edges", int64 maxEdges, int64 input.Edges.Length
              "relation-facts", maxFacts, inputFactCount
              "relation-retained-facts", maxFacts, retainedFactCeiling ]
            |> List.tryFind (fun (_, maximum, observed) -> observed > maximum)

        match refusal with
        | Some(limit, maximum, observed) ->
            Error
                { Limit = limit
                  Maximum = maximum
                  Observed = observed }
        | None ->
            try
                Ok(solveAdmitted input relationCount)
            with RelationWorkExceeded capacity ->
                Error capacity
